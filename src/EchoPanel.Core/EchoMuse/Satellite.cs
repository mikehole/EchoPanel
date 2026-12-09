using EchoPanel.Core.Voice;

namespace EchoPanel.Core.EchoMuse;

/// <summary>The Show's microphone and speaker, as a <see cref="Satellite"/> uses them.</summary>
public interface ISatelliteAudio
{
    /// <summary>
    /// Starts capturing mono 16-bit audio at <see cref="EchoMuseProtocol.MicRate"/>; every piece read (any
    /// length) goes to <paramref name="piece"/> on the capture thread until <see cref="StopMic"/>.
    /// </summary>
    void StartMic(Action<short[], int> piece);

    void StopMic();

    /// <summary>Queues reply audio: mono 16-bit little-endian at <see cref="EchoMuseProtocol.SpeakerRate"/>.</summary>
    void Play(ReadOnlyMemory<byte> pcm);

    /// <summary>The reply has all arrived: completes once what was queued has played, with how it went.</summary>
    Task<PlaybackReport> Finish();

    /// <summary>Drops what is queued and not yet played.</summary>
    void Flush();

    /// <summary>The gain of the Show's own playback, 0 to 1.</summary>
    void SetVolume(float gain);
}

public sealed record PlaybackReport(int Periods, int Underruns);

/// <summary>What the Show is doing, for the voice sheet.</summary>
public enum SatelliteState
{
    /// <summary>Not connected to the controller (or not admitted yet).</summary>
    Offline,
    /// <summary>Connected, nothing going on.</summary>
    Idle,
    Listening,
    Thinking,
    Speaking,
}

/// <summary>
/// A button-only EchoMuse satellite: the Show behaving like a Dot whose wake word is unavailable. It
/// never decides what a press means (the controller does: start a turn, or end one), and it opens the
/// microphone only for a bounded turn the controller asks for, after a press or for a follow-up
/// question. A plain <c>mic_start</c> ("listen locally") never opens it. While a turn streams, the Show
/// enforces its own limits (<see cref="SpeechEnd"/>: no speech, end of speech, longest turn), so no
/// lost message can leave the microphone open. Thread-safe: messages, frames and microphone pieces
/// arrive on different threads; events are raised on whichever thread caused them.
/// </summary>
public sealed class Satellite
{
    readonly ISatelliteLink link;
    readonly ISatelliteAudio audio;
    readonly Lock gate = new();
    readonly short[] frame = new short[EchoMuseProtocol.MicFrameSamples];
    int framed;
    ushort seq;
    SpeechEnd? end;
    double micGain = 1;
    bool micOpen, conversation, flushing, receiving;
    SatelliteState state = SatelliteState.Offline;

    public Satellite(ISatelliteLink link, ISatelliteAudio audio)
    {
        this.link = link;
        this.audio = audio;
    }

    /// <summary>The state changed.</summary>
    public event Action<SatelliteState>? StateChanged;

    /// <summary>The voice's loudness, 0 to 1, while listening; on the capture thread.</summary>
    public event Action<double>? Level;

    /// <summary>Why the controller won't take the Show yet (approval, or a refused token); null once admitted.</summary>
    public event Action<string?>? Admission;

    /// <summary>The microphone couldn't be opened for a turn, and why; the turn was ended as heard nothing.</summary>
    public event Action<string>? MicFailed;

    public SatelliteState State { get { lock (gate) return state; } }

    /// <summary>Whether a conversation is going on: from the first <c>mic_start</c> of a turn until the controller says it's over.</summary>
    public bool InConversation { get { lock (gate) return conversation; } }

    /// <summary>The action button, released. False if it couldn't be sent.</summary>
    public bool Press()
    {
        lock (gate) if (state == SatelliteState.Offline) return false;
        return link.SendControl(EchoMuseProtocol.Button());
    }

    public void OnMessage(ControllerMessage message)
    {
        switch (message)
        {
            case Acked:
                link.SendControl(EchoMuseProtocol.ListenState());
                Admission?.Invoke(null);
                lock (gate) if (state == SatelliteState.Offline) Set(SatelliteState.Idle);
                break;
            case Pending:
                Admission?.Invoke("Waiting to be approved in the EchoMuse dashboard.");
                break;
            case Refused:
                Admission?.Invoke("The EchoMuse controller refused this Show's credentials. Connect it again from EchoPanel Companion.");
                break;
            case MicStart { LockMic: true }:
                OpenMic();
                break;
            case MicStart { LockMic: false }:
                // "Listen locally": nothing to do on a Show, except that after a turn it means the conversation is over.
                lock (gate)
                {
                    CloseMic();
                    conversation = false;
                    if (state != SatelliteState.Offline) Set(SatelliteState.Idle);
                }
                break;
            case MicStop:
                lock (gate)
                {
                    CloseMic();
                    if (conversation && state == SatelliteState.Listening) Set(SatelliteState.Thinking);
                }
                break;
            case SpeakerFlush:
                lock (gate) flushing = receiving;
                audio.Flush();
                break;
            case VolumeSet { Level: var level }:
                audio.SetVolume(EchoMuseProtocol.GainFor(level));
                break;
            case Config { MicGainDb: { } db }:
                lock (gate) micGain = Math.Pow(10, Math.Clamp(db, -20, 40) / 20);
                break;
        }
    }

    public void OnFrame(byte type, ReadOnlyMemory<byte> payload)
    {
        switch (type)
        {
            case EchoMuseProtocol.Speaker:
                lock (gate)
                {
                    receiving = true;
                    if (flushing) return;
                    if (conversation) Set(SatelliteState.Speaking);
                }
                audio.Play(payload);
                break;
            case EchoMuseProtocol.SpeakerEnd:
                lock (gate) { receiving = false; flushing = false; }
                _ = ReportPlayback();
                break;
        }
    }

    /// <summary>The connection ended: stop listening and playing at once.</summary>
    public void OnLinkLost()
    {
        lock (gate)
        {
            CloseMic();
            conversation = flushing = receiving = false;
            Set(SatelliteState.Offline);
        }
        audio.Flush();
    }

    async Task ReportPlayback()
    {
        var report = await audio.Finish();
        // The controller holds the turn until it hears this, for twice the reply's length and more otherwise.
        link.SendControl(EchoMuseProtocol.PlaybackStats(report.Periods, report.Underruns));
    }

    void OpenMic()
    {
        lock (gate)
        {
            if (state == SatelliteState.Offline || micOpen) return;
            micOpen = true;
            conversation = true;
            framed = 0;
            seq = 0;
            end = new SpeechEnd(EchoMuseProtocol.MicRate);
            Set(SatelliteState.Listening);
        }
        try { audio.StartMic(OnPiece); }
        catch (Exception e)
        {
            // End the turn now rather than leave the controller waiting for audio that won't come.
            lock (gate)
            {
                if (micOpen)
                {
                    micOpen = false;
                    end = null;
                    link.SendData(EchoMuseProtocol.Sentinel(seq++, EchoMuseProtocol.NoSpeech));
                    Set(SatelliteState.Thinking);
                }
            }
            MicFailed?.Invoke(e.Message);
        }
    }

    /// <summary>Holding the gate.</summary>
    void CloseMic()
    {
        if (!micOpen) return;
        micOpen = false;
        end = null;
        audio.StopMic();
    }

    void OnPiece(short[] piece, int count)
    {
        double level;
        lock (gate)
        {
            if (!micOpen || end is null) return;
            var span = piece.AsSpan(0, count);
            if (micGain != 1)
                for (var i = 0; i < span.Length; i++)
                    span[i] = (short)Math.Clamp(span[i] * micGain, short.MinValue, short.MaxValue);

            var heard = end.Add(span);
            level = end.Level;
            for (var i = 0; i < span.Length; i++)
            {
                frame[framed++] = span[i];
                if (framed < frame.Length) continue;
                link.SendData(EchoMuseProtocol.MicFrame(seq++, frame));
                framed = 0;
            }

            switch (heard)
            {
                case Heard.Finished or Heard.TooLong:
                    link.SendData(EchoMuseProtocol.Sentinel(seq++, EchoMuseProtocol.SpeechEnded));
                    CloseMic();
                    Set(SatelliteState.Thinking);
                    break;
                case Heard.NothingHeard:
                    link.SendData(EchoMuseProtocol.Sentinel(seq++, EchoMuseProtocol.NoSpeech));
                    CloseMic();
                    Set(SatelliteState.Thinking);
                    break;
            }
        }
        Level?.Invoke(level);
    }

    /// <summary>Holding the gate.</summary>
    void Set(SatelliteState next)
    {
        if (state == next) return;
        state = next;
        StateChanged?.Invoke(next);
    }
}
