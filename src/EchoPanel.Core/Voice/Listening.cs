namespace EchoPanel.Core.Voice;

/// <summary>Where a listen has got to, after each piece of sound.</summary>
public enum Heard
{
    /// <summary>Still waiting for speech to start.</summary>
    Waiting,
    /// <summary>Speech has started and hasn't stopped.</summary>
    Speaking,
    /// <summary>Speech started and has stopped long enough: done.</summary>
    Finished,
    /// <summary>Nothing that sounded like speech, for as long as it waits: give up.</summary>
    NothingHeard,
    /// <summary>Speech went on for as long as a listen may: done, with what there is.</summary>
    TooLong,
}

/// <summary>
/// Tells when someone has started and stopped talking, from the loudness of the sound, so a tap is all
/// a listen needs. The room's own level is learnt from the first moments (the tap comes before the
/// words), and speech is anything well above it. The Show's microphones give speech about 25 dB over the
/// room, so <see cref="SpeechOverRoomDb"/> leaves margin both ways.
/// </summary>
public sealed class SpeechEnd
{
    public const double SpeechOverRoomDb = 10;
    public static readonly TimeSpan Learning = TimeSpan.FromMilliseconds(250);
    public static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(1100);
    public static readonly TimeSpan WaitForSpeech = TimeSpan.FromSeconds(6);
    public static readonly TimeSpan Longest = TimeSpan.FromSeconds(20);

    /// <summary>The quietest room level it assumes, so a dead-silent start doesn't make every click speech.</summary>
    const double FloorRms = 4;

    readonly int sampleRate;
    double room = -1;
    readonly List<double> learnt = [];
    long samples, speechSamples, quietSamples;
    bool started;

    public SpeechEnd(int sampleRate) => this.sampleRate = sampleRate;

    public TimeSpan Elapsed => TimeSpan.FromSeconds((double)samples / sampleRate);

    /// <summary>
    /// The level meter starts this far over the room, a gate: a quiet room wobbles about ±2 dB from one 20 ms
    /// piece to the next (measured on the Show), with the odd piece further out, and 3 dB drew a flickering line.
    /// Under <see cref="SpeechOverRoomDb"/>, so the meter still moves before speech is counted…
    /// </summary>
    const double LevelFromDb = 8;
    /// <summary>…and is full this much further up: speech, about 25 dB over the room, fills two-thirds.</summary>
    const double LevelSpanDb = 25;

    /// <summary>The loudness of the last piece over the room, 0 to 1, for a level meter: 0 while it learns the room.</summary>
    public double Level { get; private set; }

    /// <summary>Takes the next piece of the recording (16-bit mono samples) and says where things stand.</summary>
    public Heard Add(ReadOnlySpan<short> piece)
    {
        if (piece.IsEmpty) return State();
        double sum = 0;
        foreach (var s in piece) sum += (double)s * s;
        var rms = Math.Sqrt(sum / piece.Length);
        samples += piece.Length;

        if (samples <= Seconds(Learning))
        {
            Level = 0;
            // Only the second half counts, so a recorder that starts slowly (silence or a ramp before the
            // microphone is really on) doesn't make the room seem quieter than it is, which would read the real
            // room as sound and lower the bar for speech. The median, so one click doesn't count either.
            if (samples - piece.Length >= Seconds(Learning) / 2) learnt.Add(rms);
            return Heard.Waiting;
        }
        if (room < 0) room = Math.Max(FloorRms, Median(learnt) ?? rms);
        // Measured from the room, not from full scale: the mic may have gain applied before it gets here
        // (the controller's 24 dB for the Assistant), which made a quiet room read three-quarters full.
        Level = Math.Clamp((20 * Math.Log10(Math.Max(rms, 1) / room) - LevelFromDb) / LevelSpanDb, 0, 1);

        var loud = rms >= room * Math.Pow(10, SpeechOverRoomDb / 20);
        if (loud)
        {
            started = true;
            speechSamples += piece.Length;
            quietSamples = 0;
        }
        else
        {
            if (started) quietSamples += piece.Length;
            // The room's level drifts; follow it down quickly and up slowly while nobody is speaking.
            if (!started) room = rms < room ? rms * 0.5 + room * 0.5 : room * 0.98 + rms * 0.02;
            room = Math.Max(room, FloorRms);
        }
        return State();
    }

    Heard State()
    {
        if (samples >= Seconds(Longest)) return started ? Heard.TooLong : Heard.NothingHeard;
        if (!started) return samples >= Seconds(WaitForSpeech) ? Heard.NothingHeard : Heard.Waiting;
        return quietSamples >= Seconds(Pause) ? Heard.Finished : Heard.Speaking;
    }

    long Seconds(TimeSpan t) => (long)(t.TotalSeconds * sampleRate);

    static double? Median(List<double> values)
    {
        if (values.Count == 0) return null;
        values.Sort();
        var mid = values.Count / 2;
        return values.Count % 2 == 1 ? values[mid] : (values[mid - 1] + values[mid]) / 2;
    }
}

/// <summary>Makes a quiet recording loud enough for a recogniser, all at once now that it's whole.</summary>
public static class Loudness
{
    /// <summary>The most it raises a recording: about what the Show's microphones fall short by.</summary>
    public const double MostGainDb = 30;

    /// <summary>Where it puts the loudest sample: high enough to hear, with room before clipping.</summary>
    public const double PeakTarget = 0.7;

    /// <summary>The gain, as a multiplier, that brings <paramref name="pcm"/>'s loudest sample to <see cref="PeakTarget"/>.</summary>
    public static double GainFor(ReadOnlySpan<short> pcm)
    {
        var peak = 0;
        foreach (var s in pcm) peak = Math.Max(peak, Math.Abs((int)s));
        if (peak == 0) return 1;
        var wanted = PeakTarget * 32767 / peak;
        return Math.Clamp(wanted, 1, Math.Pow(10, MostGainDb / 20));
    }

    /// <summary>A copy of 16-bit mono PCM, raised by <see cref="GainFor"/>, never clipping.</summary>
    public static byte[] Raise(byte[] pcm)
    {
        var samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(pcm.AsSpan(0, pcm.Length & ~1));
        var gain = GainFor(samples);
        var raised = new byte[pcm.Length & ~1];
        var into = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(raised.AsSpan());
        for (var i = 0; i < samples.Length; i++)
            into[i] = (short)Math.Clamp(Math.Round(samples[i] * gain), short.MinValue, short.MaxValue);
        return raised;
    }
}
