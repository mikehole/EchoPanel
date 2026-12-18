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
/// An EchoMuse satellite: the Show behaving like a Dot, in one of the two ways the controller can have
/// its wake word heard (EchoMuse <c>docs/listening.md</c>, chosen per device as <c>owwOnDevice</c>).
/// <list type="bullet">
/// <item><b>Button only</b> ("On this Echo", the default): the Show can't hear a wake word itself, so it
/// opens the microphone only for a bounded turn the controller asks for, after a press or for a
/// follow-up question. A plain <c>mic_start</c> ("listen locally") never opens it. While a turn streams,
/// the Show enforces its own limits (<see cref="SpeechEnd"/>: no speech, end of speech, longest turn), so
/// no lost message can leave the microphone open.</item>
/// <item><b>On the controller</b>: a plain <c>mic_start</c> streams the microphone all the time, every
/// 80 ms frame, and the controller listens for the word and uses the frames already arriving for the
/// turn. Nothing on the wire says a wake turn started or ended, except the controller's light ring
/// (<see cref="Ring"/>), so the Show follows that for what it shows.</item>
/// </list>
/// It never decides what a press means (the controller does: start a turn, or end one). Thread-safe:
/// messages, frames and microphone pieces arrive on different threads; events are raised on whichever
/// thread caused them.
/// </summary>
public sealed class Satellite
{
    readonly ISatelliteLink link;
    readonly ISatelliteAudio audio;
    readonly Lock gate = new();
    readonly short[] frame = new short[EchoMuseProtocol.MicFrameSamples];
    int framed;
    ushort seq;
    /// <summary>In a turn, decides when it ends; while streaming, only measures the voice for <see cref="Level"/>.</summary>
    SpeechEnd? end;
    double micGain = 1;
    Mic mic;
    bool controllerListens, conversation, flushing, receiving, muted;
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

    /// <summary>Whether the microphone is streaming to the controller for it to hear the wake word.</summary>
    public bool Streaming { get { lock (gate) return mic == Mic.Stream; } }

    /// <summary>Whether the person muted the Show: no <c>mic_start</c> opens the microphone.</summary>
    public bool Muted { get { lock (gate) return muted; } }

    /// <summary>
    /// Mutes or unmutes, as a Dot's mute button does: the device's own, which the controller can't undo.
    /// Muting closes the microphone, ends a conversation and drops the reply; unmuting streams again if the
    /// controller listens for the wake word. Reported to the controller once it has admitted the Show,
    /// and on every admission after.
    /// </summary>
    public void SetMuted(bool value)
    {
        bool reopen = false;
        lock (gate)
        {
            if (muted == value) return;
            muted = value;
            var admitted = state != SatelliteState.Offline;
            if (admitted) link.SendControl(EchoMuseProtocol.MuteState(value));
            if (value)
            {
                CloseMic();
                flushing = receiving;
                if (conversation)
                {
                    conversation = false;
                    if (admitted) Set(SatelliteState.Idle);
                }
            }
            else reopen = controllerListens;
        }
        if (value) audio.Flush();
        if (reopen) OpenStream();
    }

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
                // Under the gate (sends only queue), so a mute tapped now is either reported here or by
                // SetMuted, never lost. The mute goes first, muted or not, as a Dot says it on every connect:
                // the controller keeps the last one it heard across reconnects.
                lock (gate)
                {
                    link.SendControl(EchoMuseProtocol.MuteState(muted));
                    link.SendControl(EchoMuseProtocol.ListenState(controllerListens));
                    if (state == SatelliteState.Offline) Set(SatelliteState.Idle);
                }
                Admission?.Invoke(null);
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
                // After a turn it means the conversation is over. Then: button only, "listen locally", which is
                // nothing on a Show; with the controller listening, stream (and if already streaming, carry on).
                lock (gate)
                {
                    if (mic == Mic.Turn || !controllerListens) CloseMic();
                    conversation = false;
                    if (state != SatelliteState.Offline) Set(SatelliteState.Idle);
                }
                OpenStream();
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
            case Config c:
                OnConfig(c);
                break;
            case Ring { Shows: var shows }:
                OnRing(shows);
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

    void OnConfig(Config c)
    {
        bool report, streaming;
        lock (gate)
        {
            if (c.MicGainDb is { } db) micGain = Math.Pow(10, Math.Clamp(db, -20, 40) / 20);
            streaming = c.OwwOnDevice is { } who ? EchoMuseProtocol.ControllerListens(who) : controllerListens;
            report = streaming != controllerListens && state != SatelliteState.Offline;   // once admitted; the ack says it otherwise
            controllerListens = streaming;
            if (!streaming && mic == Mic.Stream)
            {
                CloseMic();
                conversation = false;
                if (state != SatelliteState.Offline) Set(SatelliteState.Idle);
            }
        }
        // Going to the controller, it sends the mic_start once it has the word's model ready.
        if (report) link.SendControl(EchoMuseProtocol.ListenState(streaming));
    }

    /// <summary>
    /// The ring, which only means something while the stream is the turn's microphone: listening starts a
    /// conversation (the word was heard, or Home Assistant asked a question), the spinner is thinking,
    /// and off is the end of the turn.
    /// </summary>
    void OnRing(RingShows shows)
    {
        lock (gate)
        {
            if (!controllerListens || mic == Mic.Turn || state == SatelliteState.Offline) return;
            switch (shows)
            {
                case RingShows.Listening when mic == Mic.Stream:
                    conversation = true;
                    end = new SpeechEnd(EchoMuseProtocol.MicRate);
                    Set(SatelliteState.Listening);
                    break;
                case RingShows.Busy when conversation && state == SatelliteState.Listening:
                    end = null;
                    Set(SatelliteState.Thinking);
                    break;
                case RingShows.Off when conversation:
                    end = null;
                    conversation = false;
                    Set(SatelliteState.Idle);
                    break;
            }
        }
    }

    void OpenStream()
    {
        lock (gate)
        {
            if (state == SatelliteState.Offline || muted || !controllerListens || mic != Mic.Closed) return;
            mic = Mic.Stream;
            framed = 0;
            seq = 0;
            end = null;
        }
        try
        {
            audio.StartMic(OnPiece);
            ClosedWhileOpening();
        }
        catch (Exception e)
        {
            // The controller asks again if no frames come, so there's nothing to end here.
            lock (gate) if (mic == Mic.Stream) mic = Mic.Closed;
            MicFailed?.Invoke(e.Message);
        }
    }

    void OpenMic()
    {
        lock (gate)
        {
            // Muted, a Dot refuses the controller's mic_start; the controller knows, and runs the turn without it.
            if (state == SatelliteState.Offline || muted || mic == Mic.Turn) return;
            CloseMic();   // a press while streaming: the turn takes the microphone
            mic = Mic.Turn;
            conversation = true;
            framed = 0;
            seq = 0;
            end = new SpeechEnd(EchoMuseProtocol.MicRate);
            Set(SatelliteState.Listening);
        }
        try
        {
            audio.StartMic(OnPiece);
            ClosedWhileOpening();
        }
        catch (Exception e)
        {
            // End the turn now rather than leave the controller waiting for audio that won't come.
            lock (gate)
            {
                if (mic == Mic.Turn)
                {
                    mic = Mic.Closed;
                    end = null;
                    link.SendData(EchoMuseProtocol.Sentinel(seq++, EchoMuseProtocol.NoSpeech));
                    Set(SatelliteState.Thinking);
                }
            }
            MicFailed?.Invoke(e.Message);
        }
    }

    /// <summary>
    /// The recorder opens outside the gate, and can take a while: if the microphone was closed meanwhile (a
    /// mute, a mic_stop, the link lost), its StopMic came first, so stop the recorder that has just opened.
    /// </summary>
    void ClosedWhileOpening()
    {
        lock (gate) if (mic == Mic.Closed) audio.StopMic();
    }

    /// <summary>Holding the gate.</summary>
    void CloseMic()
    {
        if (mic == Mic.Closed) return;
        mic = Mic.Closed;
        end = null;
        audio.StopMic();
    }

    void OnPiece(short[] piece, int count)
    {
        double? level;
        lock (gate)
        {
            if (mic == Mic.Closed || (mic == Mic.Turn && end is null)) return;
            var span = piece.AsSpan(0, count);
            if (micGain != 1)
                for (var i = 0; i < span.Length; i++)
                    span[i] = (short)Math.Clamp(span[i] * micGain, short.MinValue, short.MaxValue);

            var heard = end?.Add(span);
            level = end?.Level;
            for (var i = 0; i < span.Length; i++)
            {
                frame[framed++] = span[i];
                if (framed < frame.Length) continue;
                link.SendData(EchoMuseProtocol.MicFrame(seq++, frame));
                framed = 0;
            }

            // The stream has no limits of its own: the controller decides where a wake turn ends.
            switch (mic == Mic.Turn ? heard : null)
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
        if (level is { } l) Level?.Invoke(l);
    }

    /// <summary>Holding the gate.</summary>
    void Set(SatelliteState next)
    {
        if (state == next) return;
        state = next;
        StateChanged?.Invoke(next);
    }
}

/// <summary>What the microphone is open for.</summary>
enum Mic
{
    Closed,
    /// <summary>A bounded turn, which the Show ends itself if the controller doesn't.</summary>
    Turn,
    /// <summary>The wake stream, for the controller to hear the word in: until the controller stops it.</summary>
    Stream,
}
