using EchoPanel.Core.EchoMuse;
using EchoPanel.Core.Voice;
using EchoPanel.UI;

namespace EchoPanel.Panel;

/// <summary>
/// What a voice tile does when tapped. The Assistant tile is the Show's action button as an EchoMuse
/// satellite: a tap starts a conversation, or ends the one going on, and the sheet follows what the
/// satellite is doing (the wake word and follow-up questions open it by themselves); the reply is spoken,
/// not shown.
/// Dictate listens until the speaker stops, turns it into words through Home Assistant's speech service,
/// and has the PC type them. Everything here runs on the main thread.
/// </summary>
public sealed class VoiceAssistant
{
    readonly CompanionLink link;
    readonly HomeAssistantConnection homeAssistant;
    readonly VoiceSheet sheet;
    readonly EchoMuseClient echoMuse;
    CancellationTokenSource? running;

    /// <summary>The Assistant tile last tapped, for its icon when a follow-up opens the sheet.</summary>
    TileState? assistantTile;
    /// <summary>Whether the sheet is showing the Assistant (rather than Dictate or nothing).</summary>
    bool showingAssistant;

    public VoiceAssistant(CompanionLink link, HomeAssistantConnection homeAssistant, VoiceSheet sheet, EchoMuseClient echoMuse)
    {
        this.link = link;
        this.homeAssistant = homeAssistant;
        this.sheet = sheet;
        this.echoMuse = echoMuse;
        echoMuse.StateChanged += OnAssistant;
        echoMuse.Level += level => { if (showingAssistant) sheet.Level(level); };
        echoMuse.Trouble += why => { if (showingAssistant) sheet.Problem(why); };
    }

    /// <summary>The person tapped the sheet: for the Assistant, the action button; for Dictate, stop.</summary>
    public void Stop()
    {
        if (showingAssistant)
        {
            showingAssistant = false;
            if (echoMuse.InConversation) echoMuse.Press();
            return;
        }
        running?.Cancel();
        running = null;
    }

    public async Task Run(TileState tile)
    {
        if (tile.Definition.Voice is not { } part) return;
        if (part == VoicePart.Assistant)
        {
            await Press(tile);
            return;
        }
        await Dictate(tile);
    }

    async Task Press(TileState tile)
    {
        running?.Cancel();
        running = null;
        assistantTile = tile;
        if (echoMuse.InConversation)
        {
            echoMuse.Press();   // ends it; the sheet closes when the controller says it's over
            return;
        }
        sheet.Open(tile);
        showingAssistant = true;
        if (echoMuse.Muted && echoMuse.Joined)
        {
            showingAssistant = false;
            sheet.Problem("The microphone is muted. Tap the microphone at the top of the home page to unmute.");
            return;
        }
        if (echoMuse.Unavailable is { } why)
        {
            showingAssistant = false;
            sheet.Problem(why);
            return;
        }
        if (!await Microphone.Allowed())
        {
            showingAssistant = false;
            sheet.Problem("The Show isn't allowed to use its microphone.");
            return;
        }
        sheet.Show("Just a moment…");
        sheet.CloseIn(TimeSpan.FromSeconds(10));   // the controller didn't take it up
        if (!echoMuse.Press())
        {
            showingAssistant = false;
            sheet.Problem("Couldn't reach the EchoMuse controller.");
        }
    }

    void OnAssistant(SatelliteState state)
    {
        switch (state)
        {
            case SatelliteState.Listening:
                if (!showingAssistant || !sheet.IsOpen)
                {
                    if (assistantTile is { } tile) sheet.Open(tile);
                    else sheet.Open("robot-outline", Theme.Accent("violet"));
                    showingAssistant = true;
                }
                sheet.Show("Listening…", listening: true);
                break;
            case SatelliteState.Thinking when showingAssistant:
                sheet.Show("Thinking…");
                break;
            case SatelliteState.Speaking when showingAssistant:
                sheet.Show("Speaking…");
                break;
            case SatelliteState.Idle when showingAssistant:
                // Not at once: a follow-up question ends one turn and starts the next straight away, and
                // the sheet would blink. Listening again opens it, which keeps it open.
                showingAssistant = false;
                sheet.CloseIn(TimeSpan.FromMilliseconds(700));
                break;
            case SatelliteState.Offline when showingAssistant:
                showingAssistant = false;
                sheet.Close();
                break;
        }
    }

    async Task Dictate(TileState tile)
    {
        running?.Cancel();
        if (showingAssistant)
        {
            showingAssistant = false;
            if (echoMuse.InConversation) echoMuse.Press();
        }
        var cts = running = new CancellationTokenSource();
        var ct = cts.Token;
        sheet.Open(tile);
        try
        {
            if (homeAssistant.Speech is not { } speech)
            {
                sheet.Problem("The Show hears through Home Assistant, and isn't linked to it. Link it in EchoPanel Companion.");
                return;
            }
            if (!await Microphone.Allowed())
            {
                sheet.Problem("The Show isn't allowed to use its microphone.");
                return;
            }

            sheet.Show("Listening…", listening: true);
            var utterance = await Microphone.Listen(l => MainThread.BeginInvokeOnMainThread(() => sheet.Level(l)), ct);
            if (ct.IsCancellationRequested) return;
            if (utterance is null)
            {
                sheet.Problem("Didn't hear anything.");
                return;
            }

            sheet.Show("Working it out…");
            var words = await speech.Transcribe(utterance, ct);
            if (words.Length == 0)
            {
                sheet.Problem("Couldn't make out any words.");
                return;
            }
            sheet.Heard(words);
            var answer = await sheet.Confirm("Type this on the PC?");
            if (answer == Typing.Cancel || ct.IsCancellationRequested)
            {
                if (running == cts && !showingAssistant) sheet.Close();   // unless something else has the sheet now
                return;
            }
            sheet.Show("Typing it on the PC…");
            if (await link.Type(words, enter: answer == Typing.TypeAndEnter))
            {
                sheet.Show("Typed on the PC");
                sheet.CloseIn(TimeSpan.FromSeconds(3));
            }
            else sheet.Problem("The PC couldn't type it: is it on, unlocked, and running EchoPanel Companion with Dictate on?");
        }
        catch (OperationCanceledException) { }
        catch (SpeechException e) { if (!ct.IsCancellationRequested) sheet.Problem(e.Message); }
        catch (Exception e) when (e is IOException or HttpRequestException or Java.Lang.Exception)
        {
            Android.Util.Log.Warn("EchoPanel", $"voice: {e}");
            if (!ct.IsCancellationRequested) sheet.Problem("Something went wrong: " + e.Message);
        }
        finally
        {
            if (running == cts) running = null;
            cts.Dispose();
        }
    }
}
