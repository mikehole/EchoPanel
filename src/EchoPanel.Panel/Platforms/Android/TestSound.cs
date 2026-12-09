using Android.Content;
using Android.Media;

namespace EchoPanel.Panel;

/// <summary>
/// A test sound for finding out why the speaker is silent, started from a PC and never from the screen:
/// <c>adb shell am start -n com.mikehole.echopanel/com.mikehole.echopanel.MainActivity --es echopanel.test sound</c>
/// (optional <c>--ei seconds N</c>, default 20, at most 60). Beeps at 1 kHz, 0.3 s on and 0.3 s off, at
/// −6 dBFS, 48 kHz stereo, through the media stream: long enough to change the speaker's settings while
/// someone listens. A second request while it plays is ignored.
/// </summary>
public static class TestSound
{
    const string Extra = "echopanel.test";
    static int playing;

    public static void From(Intent? intent)
    {
        if (intent?.GetStringExtra(Extra) != "sound") return;
        var seconds = Math.Clamp(intent.GetIntExtra("seconds", 20), 1, 60);
        intent.RemoveExtra(Extra); // not again when the activity is recreated
        if (Interlocked.Exchange(ref playing, 1) == 1) return;
        _ = Task.Run(() =>
        {
            try { Play(seconds); }
            catch (Exception e) { Android.Util.Log.Warn("EchoPanel", $"test sound: {e}"); }
            finally { playing = 0; }
        });
    }

    static void Play(int seconds)
    {
        const int rate = 48000;
        var frames = rate * seconds;
        var pcm = new short[frames * 2];
        var on = (int)(0.3 * rate);
        for (var i = 0; i < frames; i++)
        {
            var inBeep = i % (2 * on) < on;
            var s = inBeep ? (short)(16384 * Math.Sin(2 * Math.PI * 1000 * i / rate)) : (short)0;
            pcm[2 * i] = pcm[2 * i + 1] = s;
        }
        using var track = new AudioTrack.Builder()
            .SetAudioAttributes(new AudioAttributes.Builder()!.SetUsage(AudioUsageKind.Media)!.SetContentType(AudioContentType.Music)!.Build()!)!
            .SetAudioFormat(new AudioFormat.Builder()!.SetSampleRate(rate)!.SetChannelMask(ChannelOut.Stereo)!.SetEncoding(Encoding.Pcm16bit)!.Build()!)!
            .SetTransferMode(AudioTrackMode.Stream)!
            .SetBufferSizeInBytes(rate * 4 / 5)!
            .Build()!;
        Android.Util.Log.Info("EchoPanel", $"test sound: {seconds}s starting");
        track.Play();
        var written = 0;
        while (written < pcm.Length)
        {
            var n = track.Write(pcm, written, Math.Min(4800, pcm.Length - written));
            if (n <= 0) { Android.Util.Log.Warn("EchoPanel", $"test sound: write returned {n}"); break; }
            written += n;
        }
        Thread.Sleep(300);
        track.Stop();
        track.Release();
        Android.Util.Log.Info("EchoPanel", $"test sound: done, {written / 2} frames written");
    }
}
