using Android.Media;
using EchoPanel.Core.Voice;

namespace EchoPanel.Panel;

/// <summary>
/// The Show's microphones through Android's audio system, as an app records: 16 kHz mono 16-bit, which
/// speech recognisers want, with Android doing any resampling. Listening stops by itself when the
/// speaker has stopped (<see cref="SpeechEnd"/>), and the recording is raised before it's sent, since
/// the Show's microphones give speech about 25 dB quieter than a recogniser likes (<see cref="Loudness"/>).
/// </summary>
public static class Microphone
{
    public const int Rate = 16000;
    const int Piece = Rate / 50;   // 20 ms

    /// <summary>Whether the app may record, asking the first time (Android shows its own question).</summary>
    public static async Task<bool> Allowed()
    {
        var status = await Permissions.CheckStatusAsync<Permissions.Microphone>();
        if (status != PermissionStatus.Granted) status = await Permissions.RequestAsync<Permissions.Microphone>();
        return status == PermissionStatus.Granted;
    }

    /// <summary>
    /// Records until the speaker stops, and returns what was said, raised; null when nothing that sounded
    /// like speech came, or <paramref name="ct"/> stopped it. <paramref name="level"/> is told the loudness, 0 to 1,
    /// every piece, on the recording thread.
    /// </summary>
    /// <exception cref="SpeechException">The microphone couldn't be opened.</exception>
    public static Task<Utterance?> Listen(Action<double> level, CancellationToken ct) => Task.Run(() =>
    {
        var size = Math.Max(AudioRecord.GetMinBufferSize(Rate, ChannelIn.Mono, Encoding.Pcm16bit), Piece * 2 * 8);
        using var recorder = Open(AudioSource.VoiceRecognition, size) ?? Open(AudioSource.Mic, size)
            ?? throw new SpeechException("The Show's microphone couldn't be opened.");
        var end = new SpeechEnd(Rate);
        var recording = new MemoryStream();
        var piece = new short[Piece];
        var bytes = new byte[Piece * 2];
        recorder.StartRecording();
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var read = recorder.Read(piece, 0, piece.Length);
                if (read <= 0) throw new SpeechException("The Show's microphone stopped giving sound.");
                Buffer.BlockCopy(piece, 0, bytes, 0, read * 2);
                recording.Write(bytes, 0, read * 2);
                var heard = end.Add(piece.AsSpan(0, read));
                level(end.Level);
                switch (heard)
                {
                    case Heard.Finished or Heard.TooLong:
                        return new Utterance(Loudness.Raise(recording.ToArray()), Rate);
                    case Heard.NothingHeard:
                        return null;
                }
            }
            return null;
        }
        finally
        {
            recorder.Stop();
        }
    }, ct);

    static AudioRecord? Open(AudioSource source, int size)
    {
        var recorder = new AudioRecord(source, Rate, ChannelIn.Mono, Encoding.Pcm16bit, size);
        if (recorder.State == State.Initialized) return recorder;
        recorder.Release();
        return null;
    }
}

/// <summary>Plays speech: the file a speech service made, through the media volume.</summary>
public static class Speaker
{
    /// <summary>Plays <paramref name="audio"/> to the end, or until <paramref name="ct"/> stops it.</summary>
    public static async Task Play(SpokenAudio audio, CancellationToken ct)
    {
        var extension = audio.MimeType switch { "audio/wav" or "audio/x-wav" => ".wav", "audio/ogg" => ".ogg", "audio/flac" => ".flac", _ => ".mp3" };
        var file = Path.Combine(FileSystem.CacheDirectory, "speech" + extension);
        await File.WriteAllBytesAsync(file, audio.Bytes, ct);
        using var player = new MediaPlayer();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        player.Completion += (_, _) => done.TrySetResult();
        player.Error += (_, e) => { done.TrySetException(new SpeechException($"The Show couldn't play the speech ({e.What}).")); e.Handled = true; };
        player.SetAudioAttributes(new AudioAttributes.Builder()!.SetUsage(AudioUsageKind.Assistant)!.SetContentType(AudioContentType.Speech)!.Build()!);
        player.SetDataSource(file);
        player.Prepare();
        player.Start();
        await using (ct.Register(() => done.TrySetCanceled()))
        {
            try { await done.Task; }
            finally
            {
                try { if (player.IsPlaying) player.Stop(); } catch (Java.Lang.IllegalStateException) { }
                player.Release();
            }
        }
    }
}
