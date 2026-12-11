using System.Collections.Concurrent;
using Android.Media;
using EchoPanel.Core.EchoMuse;

namespace EchoPanel.Panel;

/// <summary>
/// The Show's microphone and speaker for the EchoMuse satellite. The microphone records 16 kHz mono
/// 16-bit in 20 ms pieces on a thread of its own, for as long as a turn has it open. Replies are played
/// as they arrive through an <see cref="AudioTrack"/> (48 kHz mono 16-bit, as the controller sends them,
/// with the assistant usage like the speech player before it), queued here rather than in the track,
/// since the controller sends up to 4 s ahead. The track is opened for a reply and closed when it has
/// played, so the audio system sets the Show's speaker up and down as it does for any app.
/// </summary>
public sealed class SatelliteAudio : ISatelliteAudio
{
    const int MicRate = EchoMuseProtocol.MicRate;
    const int MicPiece = MicRate / 50;
    const int Rate = EchoMuseProtocol.SpeakerRate;

    /// <summary>A queued piece of reply, or the end of one (a <see cref="TaskCompletionSource{T}"/>).</summary>
    readonly BlockingCollection<object> queue = new();
    readonly Lock trackGate = new();
    Thread? player;
    AudioTrack? track;
    float volume = 1;
    long written;
    int periods;
    int generation;

    Thread? recorder;
    /// <summary>Which recording may still hand on pieces: each one stops as soon as this moves on.</summary>
    int recording;

    public void StartMic(Action<short[], int> piece)
    {
        StopMic();
        // The last recording ends within a read (20 ms): let it release the microphone before the next opens it,
        // as the stream hands over to a turn and back.
        recorder?.Join(TimeSpan.FromMilliseconds(250));
        var mine = Volatile.Read(ref recording);
        var size = Math.Max(AudioRecord.GetMinBufferSize(MicRate, ChannelIn.Mono, Encoding.Pcm16bit), MicPiece * 2 * 8);
        var record = Open(AudioSource.VoiceRecognition, size) ?? Open(AudioSource.Mic, size)
            ?? throw new InvalidOperationException("The Show's microphone couldn't be opened. Is EchoPanel allowed to use it?");
        record.StartRecording();
        recorder = new Thread(() =>
        {
            var buffer = new short[MicPiece];
            try
            {
                while (Volatile.Read(ref recording) == mine)
                {
                    var read = record.Read(buffer, 0, buffer.Length);
                    if (read <= 0) break;
                    if (Volatile.Read(ref recording) == mine) piece(buffer, read);
                }
            }
            catch (Exception e) { Android.Util.Log.Warn("EchoPanel", $"echomuse mic: {e.Message}"); }
            finally
            {
                try { record.Stop(); } catch (Java.Lang.IllegalStateException) { }
                record.Release();
            }
        }) { IsBackground = true, Name = "EchoMuse mic" };
        recorder.Start();
    }

    public void StopMic() => Interlocked.Increment(ref recording);   // the thread stops and releases the recorder after its current read

    static AudioRecord? Open(AudioSource source, int size)
    {
        var record = new AudioRecord(source, MicRate, ChannelIn.Mono, Encoding.Pcm16bit, size);
        if (record.State == State.Initialized) return record;
        record.Release();
        return null;
    }

    public void Play(ReadOnlyMemory<byte> pcm)
    {
        EnsurePlayer();
        queue.Add(pcm.ToArray());
    }

    public Task<PlaybackReport> Finish()
    {
        EnsurePlayer();
        var done = new TaskCompletionSource<PlaybackReport>(TaskCreationOptions.RunContinuationsAsynchronously);
        queue.Add(done);
        return done.Task;
    }

    public void Flush()
    {
        Interlocked.Increment(ref generation);
        // What was queued is dropped; an end waiting behind it is answered at once, with what did play.
        while (queue.TryTake(out var item))
            if (item is TaskCompletionSource<PlaybackReport> done) done.TrySetResult(Report());
        lock (trackGate)
        {
            if (track is null) return;
            try { track.Pause(); track.Flush(); } catch (Java.Lang.IllegalStateException) { }
            Close();
        }
    }

    public void SetVolume(float gain)
    {
        lock (trackGate)
        {
            volume = Math.Clamp(gain, 0, 1);
            track?.SetVolume(volume);
        }
    }

    void EnsurePlayer()
    {
        if (player is not null) return;
        lock (trackGate)
        {
            if (player is not null) return;
            player = new Thread(PlayLoop) { IsBackground = true, Name = "EchoMuse speaker" };
            player.Start();
        }
    }

    void PlayLoop()
    {
        foreach (var item in queue.GetConsumingEnumerable())
        {
            try
            {
                switch (item)
                {
                    case byte[] pcm:
                        Write(pcm);
                        break;
                    case TaskCompletionSource<PlaybackReport> done:
                        Drain();
                        done.TrySetResult(Report());
                        lock (trackGate) Close();
                        break;
                }
            }
            catch (Exception e) when (e is Java.Lang.Exception or InvalidOperationException)
            {
                Android.Util.Log.Warn("EchoPanel", $"echomuse speaker: {e.Message}");
                if (item is TaskCompletionSource<PlaybackReport> done) done.TrySetResult(Report());
                lock (trackGate) Close();
            }
        }
    }

    void Write(byte[] pcm)
    {
        var at = Volatile.Read(ref generation);
        AudioTrack t;
        lock (trackGate) t = track ??= OpenTrack();
        var offset = 0;
        while (offset < pcm.Length)
        {
            if (Volatile.Read(ref generation) != at) return;   // flushed meanwhile
            var n = t.Write(pcm, offset, pcm.Length - offset, WriteMode.Blocking);
            if (n <= 0) return;
            offset += n;
        }
        Interlocked.Add(ref written, pcm.Length / 2);
        Interlocked.Increment(ref periods);
    }

    /// <summary>Waits until what was written has played, or stopped moving.</summary>
    void Drain()
    {
        AudioTrack? t;
        lock (trackGate)
        {
            t = track;
            if (t is null) return;
            // Stopping a streaming track plays out what it holds, which a reply shorter than its buffer needs to start at all.
            try { t.Stop(); } catch (Java.Lang.IllegalStateException) { return; }
        }
        var target = (int)Interlocked.Read(ref written);
        var last = -1;
        var still = 0;
        while (true)
        {
            int head;
            lock (trackGate)
            {
                if (track != t) return;   // flushed
                head = t.PlaybackHeadPosition;
            }
            if (head >= target) return;
            still = head == last ? still + 1 : 0;
            if (still >= 10) return;   // half a second without moving
            last = head;
            Thread.Sleep(50);
        }
    }

    /// <summary>Holding the track gate.</summary>
    AudioTrack OpenTrack()
    {
        Interlocked.Exchange(ref written, 0);
        Interlocked.Exchange(ref periods, 0);
        var size = Math.Max(AudioTrack.GetMinBufferSize(Rate, ChannelOut.Mono, Encoding.Pcm16bit), Rate / 2 * 2);   // half a second
        var t = new AudioTrack.Builder()
            .SetAudioAttributes(new AudioAttributes.Builder()!.SetUsage(AudioUsageKind.Assistant)!.SetContentType(AudioContentType.Speech)!.Build()!)!
            .SetAudioFormat(new AudioFormat.Builder()!.SetSampleRate(Rate)!.SetChannelMask(ChannelOut.Mono)!.SetEncoding(Encoding.Pcm16bit)!.Build()!)!
            .SetTransferMode(AudioTrackMode.Stream)!
            .SetBufferSizeInBytes(size)!
            .Build()!;
        t.SetVolume(volume);
        t.Play();
        return t;
    }

    /// <summary>Holding the track gate.</summary>
    void Close()
    {
        if (track is not { } t) return;
        track = null;
        try { t.Stop(); } catch (Java.Lang.IllegalStateException) { }
        t.Release();
    }

    PlaybackReport Report()
    {
        int underruns;
        lock (trackGate) underruns = track?.UnderrunCount ?? 0;
        return new PlaybackReport(Volatile.Read(ref periods), underruns);
    }
}
