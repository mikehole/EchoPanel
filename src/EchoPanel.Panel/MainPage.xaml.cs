using EchoPanel.Core;
using EchoPanel.Core.Link;
using EchoPanel.Core.Prompts;
using EchoPanel.UI;

namespace EchoPanel.Panel;

public partial class MainPage : ContentPage
{
    // The last layout the companion sent, so the Show draws it at start-up even with the PC off.
    readonly LayoutStore cache = new(Path.Combine(FileSystem.AppDataDirectory, "layout.json"));
    readonly CompanionLink link = new();
    readonly HomeAssistantConnection homeAssistant = new(CompanionLink.PanelId);
    readonly PromptJobs jobs = new();
    readonly WeatherFeed weather = new();
    readonly EchoMuseClient echoMuse = new();
    readonly VoiceAssistant voice;

    public MainPage()
    {
        InitializeComponent();
        voice = new VoiceAssistant(link, homeAssistant, Voice, echoMuse);
        Apply(CompanionLink.Settings);
        Draw(LoadCached());
        weather.Start(Dispatcher);
        // Night dimming starts and ends on the clock, not on a message.
        // So do prompt tiles that have waited too long for an answer.
        Dispatcher.StartTimer(TimeSpan.FromSeconds(30), () =>
        {
            ApplyBrightness();
            foreach (var id in jobs.Expire(DateTime.UtcNow)) ShowJob(id);
            return true;
        });

        link.LayoutReceived += layout =>
        {
            Draw(layout);
            try { cache.Save(layout); }
            catch (IOException) { /* drawn anyway; cached next time */ }
        };
        link.SettingsReceived += Apply;
        link.HomeAssistantReceived += access => _ = homeAssistant.Use(access);
        link.EchoMuseReceived += access => _ = echoMuse.Use(access);
        link.PcReceived += _ => ShowStates();
        link.Changed += RefreshPairing;
        link.Start();
        PanelName.Instance.Tapped += OnStatusTapped;
        PairRequests.Requested += () => MainThread.BeginInvokeOnMainThread(TakePairRequest);
        TakePairRequest(); // one that arrived before the page did

        homeAssistant.Reloaded += ShowStates;
        homeAssistant.PromptAnswered += answer =>
        {
            var job = jobs.Answered(answer, DateTime.UtcNow);
            ShowJob(answer.TileId);
            var label = Tiles().FirstOrDefault(t => t.Id == answer.TileId)?.Label ?? "Answer";
            Answers.Show(answer.TileId, label, answer.Message, job.AnsweredAt ?? DateTime.UtcNow);
        };
        Answers.Dismissed += id =>
        {
            jobs.Seen(id);
            ShowJob(id);
        };
        homeAssistant.EntityChanged += entity =>
        {
            foreach (var tile in Tiles().Where(t => t.Definition.EntityId == entity.EntityId)) tile.Show(entity);
        };
        Panel.TileWorked += async (_, tile) =>
        {
            if (tile.Definition.RunsOnPc)
            {
                // The PC's next reading sets the state; if it couldn't be asked, put back what it last said.
                if (!await link.Run(tile.Definition.Uses)) tile.Show(link.Pc.GetValueOrDefault(tile.Definition.Uses ?? ""));
                return;
            }
            if (tile.Definition.TapService is { } service && !await homeAssistant.Run(service, tile.Definition.TapEntityId))
                tile.Show(homeAssistant.State(tile.Definition.EntityId)); // put back what Home Assistant last said
        };
        Panel.TileConfirm += (_, tile) =>
        {
            // A prompt tile whose answer is in shows it again rather than asking to send once more.
            if (tile.Definition.Prompt is not null && jobs.Of(tile.Id) is { State: PromptJobState.Done, Answer: { } answer } job)
                Answers.Show(tile.Id, tile.Label, answer, job.AnsweredAt ?? DateTime.UtcNow);
            else
                Confirm.Open(tile);
        };
        Confirm.Confirmed += async tile =>
        {
            if (tile.Definition.Prompt is { } prompt)
            {
                await SendPrompt(tile.Id, prompt);
                return;
            }
            if (!await link.Run(tile.Definition.Uses)) tile.Show(link.Pc.GetValueOrDefault(tile.Definition.Uses ?? ""));
        };
        Panel.PagesRequested += (_, tile) =>
        {
            if (Panel.Pages is { } pages) PageList.Open(pages, Panel.CurrentPage, tile?.Accent ?? Theme.Teal);
        };
        PageList.PageChosen += index => Panel.ShowPage(index, animate: true);
        Panel.TileListen += (_, tile) => _ = voice.Run(tile);
        Voice.Stopped += voice.Stop;
        Panel.TileHeld += (_, tile) => Brightness.Open(tile);
        Brightness.LevelChosen += async (tile, percent) =>
        {
            if (tile.Definition.EntityId is { } id && !await homeAssistant.SetBrightness(id, percent))
                tile.Show(homeAssistant.State(id));
        };
        // The Assistant's mute at the top of the home page: shown once the Show is an EchoMuse device.
        echoMuse.MuteChanged += () => MicMute.Instance.Set(echoMuse.Joined, echoMuse.Muted);
        MicMute.Instance.Tapped += () => echoMuse.SetMuted(!echoMuse.Muted);
        _ = homeAssistant.Start();
        _ = echoMuse.Start();
    }

    IEnumerable<TileState> Tiles() => Panel.Pages?.SelectMany(p => p.Tiles) ?? [];

    /// <summary>Sends a prompt tile's text to the OpenClaw agent; the tile says how it is going.</summary>
    async Task SendPrompt(string tileId, string prompt)
    {
        jobs.Sending(tileId, DateTime.UtcNow);
        ShowJob(tileId);
        jobs.Sent(tileId, await homeAssistant.Ask(prompt, tileId, settings.Name));
        ShowJob(tileId);
    }

    /// <summary>A prompt tile shows its job: working, done, no answer yet; ready when it has none.</summary>
    void ShowJob(string tileId)
    {
        var job = jobs.Of(tileId);
        foreach (var tile in Tiles().Where(t => t.Id == tileId && t.Definition.Prompt is not null))
            tile.ShowJob(job?.Text, job?.Lit == true);
    }

    /// <summary>Every tile shows its entity's state, or the PC's reading for it, as last heard; a tile with neither keeps the companion's.</summary>
    void ShowStates()
    {
        var pc = link.Pc;
        foreach (var tile in Tiles())
        {
            if (tile.Definition.EntityId is { } id) tile.Show(homeAssistant.State(id));
            else if (tile.Definition.Uses is { } uses && pc.TryGetValue(uses, out var reading)) tile.Show(reading);
            else if (tile.Definition.Prompt is not null && jobs.Of(tile.Id) is { } job) tile.ShowJob(job.Text, job.Lit);
        }
    }

    PanelSettings settings = new();

    void Apply(PanelSettings next)
    {
        settings = next;
        PanelName.Instance.Text = next.Name;
        Clock.Instance.Use24Hour = next.Clock24Hour;
        Panel.ReturnHomeAfter = next.ReturnHomeAfter;
        weather.Use(next);
        ApplyBrightness();
    }

    void ApplyBrightness()
    {
        // The activity's own brightness: no system setting is changed, and none needs a permission.
        if (Platform.CurrentActivity?.Window is not { } window || window.Attributes is not { } attributes) return;
        var level = settings.BrightnessAt(TimeOnly.FromDateTime(DateTime.Now)) / 100f;
        if (Math.Abs(attributes.ScreenBrightness - level) < 0.001f) return;
        attributes.ScreenBrightness = level;
        window.Attributes = attributes;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        ApplyBrightness(); // the activity may not have existed when the settings were first applied
    }

    PanelLayout? LoadCached()
    {
        try { return cache.Load(); }
        catch (LayoutException) { return null; }
    }

    void Draw(PanelLayout? layout)
    {
        // Stay on the page being looked at when a change arrives, if it still exists.
        var at = Panel.Pages is null ? 0 : Panel.CurrentPage;
        Pictures.Use(layout?.Pictures); // before the tiles that draw them
        Panel.BackdropStyle = layout?.Backdrop;
        Panel.Pages = layout is null
            ? PageState.From(SampleLayout.Create(), SampleLayout.InitiallyOn) // the sample until a companion sends one
            : PageState.From(layout);
        Brightness.Close(); // its tile may be gone
        Confirm.Close();
        PageList.Close(); // its pages may have changed
        ShowStates();
        if (at > 0) Panel.ShowPage(at, animate: false);
    }

    /// <summary>The status line says it can't find its PC: offer to pair with another, for when the companion was reinstalled.</summary>
    void OnStatusTapped()
    {
        if (!link.Lost) return;
        Confirm.Ask($"Can't find {link.CompanionName ?? "your PC"}. If EchoPanel Companion was reinstalled, pair with it again.",
            "Pair with another PC", "Keep waiting", () =>
            {
                if (link.Lost) link.Forget(); // not if it came back while the question was up
            });
    }

    /// <summary>A companion's Add a Show asked this Show to pair with it (<see cref="PairOffer"/>).</summary>
    async void TakePairRequest()
    {
        if (PairRequests.Take() is not { } id ||
            PairOffer.Decide(id, link.PairedCompanionId, link.State == LinkState.Pairing) == PairOfferStep.Ignore) return;

        // It has only just started, or the Show only just came up: give mDNS time to find it.
        FoundCompanion? companion = null;
        for (var tries = 0; tries < 30 && (companion = link.Find(id)) is null; tries++)
            await Task.Delay(TimeSpan.FromSeconds(1));
        if (companion is null)
        {
            Android.Util.Log.Info("EchoPanel", $"pair offer: {id} not found");
            if (link.State == LinkState.Paired)
                Confirm.Ask($"A PC asked to pair, but this Show can't see it. Pair with another PC instead of {link.CompanionName ?? "this one"}?",
                    "Pair with another PC", "No", link.Forget);
            else
                link.Tell("Couldn't find the PC that asked to pair. Choose it here once it shows.");
            return;
        }

        switch (PairOffer.Decide(id, link.PairedCompanionId, link.State == LinkState.Pairing)) // again: things may have moved on
        {
            case PairOfferStep.PairNow:
                link.Pair(companion);
                break;
            case PairOfferStep.Ask:
                Confirm.Ask($"Pair with {companion.Name}? It replaces {link.CompanionName ?? "the PC this Show is paired with"}.",
                    "Pair", "No", () =>
                    {
                        link.Forget();
                        link.Pair(companion);
                    });
                break;
        }
    }

    void RefreshPairing()
    {
        PanelName.Instance.SetLost(link.CompanionName, link.Lost);
        PairingScreen.IsVisible = link.State != LinkState.Paired;
        PairMessage.Text = link.Message;
        PairMessage.IsVisible = !string.IsNullOrEmpty(link.Message);
        CompanionList.Children.Clear();

        if (link.State == LinkState.Pairing)
        {
            PairTitle.Text = $"Approve on {link.PairingWith}";
            PairHint.Text = link.Code is null ? "Asking…" : "EchoPanel Companion is asking whether to pair. Pair if it shows this code:";
            PairCode.Text = link.Code is { } code ? $"{code[..3]} {code[3..]}" : "";
            PairCode.IsVisible = link.Code is not null;
            CancelButton.IsVisible = true;
            return;
        }

        PairCode.IsVisible = false;
        CancelButton.IsVisible = false;
        if (link.State == LinkState.Paired) return;

        PairTitle.Text = "Pair with your PC";
        var companions = link.Companions;
        PairHint.Text = companions.Count == 0
            ? "Looking for EchoPanel Companion on this network…"
            : "Choose the PC that designs this panel's layout.";
        foreach (var companion in companions)
        {
            var button = new Button
            {
                Text = companion.Name,
                FontSize = 18,
                BackgroundColor = Theme.TileOff,
                TextColor = Theme.Text,
                CornerRadius = 14,
                Padding = new Thickness(20, 14),
            };
            button.Clicked += (_, _) => link.Pair(companion);
            CompanionList.Children.Add(button);
        }
    }

    void OnCancel(object? sender, EventArgs e) => link.CancelPairing();
}
