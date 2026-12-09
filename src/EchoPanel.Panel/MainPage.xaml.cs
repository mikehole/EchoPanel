using EchoPanel.Core;
using EchoPanel.UI;

namespace EchoPanel.Panel;

public partial class MainPage : ContentPage
{
    // The last layout the companion sent, so the Show draws it at start-up even with the PC off.
    readonly LayoutStore cache = new(Path.Combine(FileSystem.AppDataDirectory, "layout.json"));
    readonly CompanionLink link = new();
    readonly HomeAssistantConnection homeAssistant = new();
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
        Dispatcher.StartTimer(TimeSpan.FromSeconds(30), () => { ApplyBrightness(); return true; });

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

        homeAssistant.Reloaded += ShowStates;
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
        Panel.TileConfirm += (_, tile) => Confirm.Open(tile);
        Confirm.Confirmed += async tile =>
        {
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
        _ = homeAssistant.Start();
        _ = echoMuse.Start();
    }

    IEnumerable<TileState> Tiles() => Panel.Pages?.SelectMany(p => p.Tiles) ?? [];

    /// <summary>Every tile shows its entity's state, or the PC's reading for it, as last heard; a tile with neither keeps the companion's.</summary>
    void ShowStates()
    {
        var pc = link.Pc;
        foreach (var tile in Tiles())
        {
            if (tile.Definition.EntityId is { } id) tile.Show(homeAssistant.State(id));
            else if (tile.Definition.Uses is { } uses && pc.TryGetValue(uses, out var reading)) tile.Show(reading);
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
        Panel.Pages = layout is null
            ? PageState.From(SampleLayout.Create(), SampleLayout.InitiallyOn) // the sample until a companion sends one
            : PageState.From(layout);
        Brightness.Close(); // its tile may be gone
        Confirm.Close();
        PageList.Close(); // its pages may have changed
        ShowStates();
        if (at > 0) Panel.ShowPage(at, animate: false);
    }

    void RefreshPairing()
    {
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
