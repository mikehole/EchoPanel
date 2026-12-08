using EchoPanel.Core;
using EchoPanel.Core.HomeAssistant;
using EchoPanel.Core.Zoom;
using EchoPanel.UI;

namespace EchoPanel.Companion;

/// <summary>
/// Where tiles are defined: widgets, which show one entity or one part of a Zoom meeting and can do
/// something when tapped, and actions, which call one service or join or leave a Zoom meeting. Each is used by any number of tiles in any layout, and every
/// change is saved at once (a name, after a pause in typing) and sent to the Shows it changes.
/// </summary>
public partial class ActionsPage : ContentPage
{
    /// <summary>The widget or action to open when the page next appears, set by the layout designer.</summary>
    public static string? Requested { get; set; }

    /// <summary>The services an action is likeliest to want, first match wins.</summary>
    static readonly string[] PreferredServices = ["turn_on", "toggle", "press", "trigger", "open_cover", "lock"];

    static readonly string[] WidgetDomains =
        ["light", "switch", "fan", "climate", "cover", "lock", "media_player", "sensor", "binary_sensor", "input_boolean", "vacuum"];
    static readonly string[] ActionDomains = ["scene", "script", "button", "input_button", "automation"];

    readonly CompanionHost host = CompanionHost.Instance;
    readonly IDispatcherTimer saveTimer;
    readonly IDispatcherTimer zoomTimer;
    TileCatalog? draft;   // typing not saved yet
    string? selectedId;
    bool populating;

    public ActionsPage()
    {
        InitializeComponent();
        saveTimer = Dispatcher.CreateTimer();
        saveTimer.Interval = TimeSpan.FromMilliseconds(500);
        saveTimer.IsRepeating = false;
        saveTimer.Tick += (_, _) => Flush();
        // What Zoom is doing, kept current on screen while a Zoom widget or action is open.
        zoomTimer = Dispatcher.CreateTimer();
        zoomTimer.Interval = TimeSpan.FromSeconds(1);
        zoomTimer.Tick += (_, _) => { if (IsZoom) { ShowZoomNow(); RefreshPreview(); } };

        host.HomeAssistant.Changed += (_, _) => { RefreshList(); RefreshEditor(); };
        host.LayoutSaved += (_, _) => RefreshList();
        selectedId = host.Catalog.Widgets.FirstOrDefault()?.Id ?? host.Catalog.Actions.FirstOrDefault()?.Id;
        RefreshList();
        RefreshEditor();
        ShowIcons("");
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (Requested is { } id && Catalog.Contains(id)) selectedId = id;
        Requested = null;
        RefreshList();
        RefreshEditor();
        zoomTimer.Start();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        zoomTimer.Stop();
        Flush();
    }

    TileCatalog Catalog => draft ?? host.Catalog;
    WidgetDefinition? Widget => Catalog.FindWidget(selectedId);
    ActionDefinition? Action => Catalog.FindAction(selectedId);
    HomeAssistantLink Ha => host.HomeAssistant;

    /// <summary>The widget or action open is one of Zoom's.</summary>
    bool IsZoom => Widget is { Source: WidgetSource.Zoom } || Action is { Does: not ActionKind.HomeAssistant };

    // ---- Saving

    /// <summary>Takes a change; <paramref name="soon"/> waits for a pause, as typing does.</summary>
    void Change(TileCatalog next, bool soon = false)
    {
        draft = next;
        if (soon) { saveTimer.Stop(); saveTimer.Start(); }
        else Flush();
    }

    void Flush()
    {
        saveTimer.Stop();
        if (draft is not { } next) return;
        draft = null;
        Status.Text = host.SaveCatalog(next);
        RefreshList();
        RefreshPreview();
    }

    // ---- The list

    void RefreshList()
    {
        var catalog = Catalog;
        List.Children.Clear();
        if (catalog.Widgets.Count > 0) List.Children.Add(Heading("Widgets"));
        foreach (var w in catalog.Widgets)
            List.Children.Add(Row(w.Id, w.Name, w.Source == WidgetSource.Zoom ? $"Zoom · {PartName(w.Zoom)}" : w.EntityId ?? "Not linked yet"));
        if (catalog.Actions.Count > 0) List.Children.Add(Heading("Actions"));
        foreach (var a in catalog.Actions)
            List.Children.Add(Row(a.Id, a.Name, a.Does switch
            {
                ActionKind.ZoomJoin => ZoomMeeting.Parse(a.MeetingLink, out _) is { } m ? $"Joins Zoom {m.DisplayId}" : "Joins Zoom · no link yet",
                ActionKind.ZoomLeave => "Leaves the Zoom meeting",
                _ => a.Service is { } s && a.EntityId is { } e ? $"{s} · {e}" : "Not linked yet",
            }));
        Nothing.IsVisible = catalog.IsEmpty;
    }

    static Label Heading(string text) => new()
    {
        Text = text, FontFamily = "OpenSansSemibold", FontSize = 13, TextColor = Theme.TextSecondary, Margin = new Thickness(4, 10, 0, 2),
    };

    View Row(string id, string name, string detail)
    {
        var tiles = TileCatalog.TilesUsing(host.Layouts, id);
        var row = new Border
        {
            StrokeThickness = 0,
            Padding = new Thickness(10, 7),
            BackgroundColor = id == selectedId ? Color.FromArgb("#2C3540") : Colors.Transparent,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 },
            Content = new VerticalStackLayout
            {
                Children =
                {
                    new Label { Text = name, FontSize = 14, TextColor = Theme.Text, LineBreakMode = LineBreakMode.TailTruncation },
                    new Label
                    {
                        Text = $"{detail} · {(tiles == 0 ? "on no tile" : tiles == 1 ? "on 1 tile" : $"on {tiles} tiles")}",
                        FontSize = 11, TextColor = Theme.TextMuted, LineBreakMode = LineBreakMode.TailTruncation,
                    },
                },
            },
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => Select(id);
        row.GestureRecognizers.Add(tap);
        return row;
    }

    void Select(string id)
    {
        Flush();
        selectedId = id;
        Status.Text = "";
        EntitySearch.Text = "";
        RefreshList();
        RefreshEditor();
    }

    void OnAddWidget(object? sender, EventArgs e)
    {
        Flush();
        Change(Catalog.AddWidget("New widget", out var id));
        Select(id);
        NameEntry.Focus();
    }

    void OnAddAction(object? sender, EventArgs e)
    {
        Flush();
        Change(Catalog.AddAction("New action", out var id));
        Select(id);
        NameEntry.Focus();
    }

    // ---- The editor

    void RefreshEditor()
    {
        var widget = Widget;
        var action = Action;
        EditorScroll.IsVisible = widget is not null || action is not null;
        if (widget is null && action is null) return;

        populating = true;
        var name = widget?.Name ?? action!.Name;
        if (NameEntry.Text != name && !NameEntry.IsFocused) NameEntry.Text = name;
        populating = false;

        KindLine.Text = widget is not null ? "Widget: shows one thing, and can do something when tapped" : "Action: does one thing";
        RefreshSource(widget, action);
        var zoom = IsZoom;
        HaFields.IsVisible = !zoom;
        ZoomFields.IsVisible = zoom;
        if (zoom) RefreshZoom(widget, action);
        EntityCaption.Text = widget is not null ? "Shows" : "Acts on";
        var entityId = widget?.EntityId ?? action?.EntityId;
        EntityLine.Text = entityId is null
            ? "Nothing chosen yet"
            : Ha.Entity(entityId) is { } entity ? $"{entity.Name} · {entity.EntityId} · {entity.StateText}" : entityId;

        var connected = Ha.Status == HomeAssistantLink.State.Connected;
        NotConnected.IsVisible = !connected;
        EntityChooser.IsVisible = connected;
        EntitySearch.Placeholder = $"Search {Ha.States.Count} entities";
        ShowEntities(EntitySearch.Text ?? "");

        ServiceField.IsVisible = action is { Does: ActionKind.HomeAssistant };
        TapField.IsVisible = widget is not null;
        if (action is not null) RefreshServices(action);
        if (widget is not null) RefreshTap(widget);

        RefreshSwatches(widget?.Accent ?? action!.Accent);
        IconCaption.Text = $"Icon: {widget?.Icon ?? action!.Icon}";
        var tiles = TileCatalog.TilesUsing(host.Layouts, selectedId!);
        UsedOn.Text = tiles == 0 ? "Not on any tile yet: add it to a layout in Layout." : tiles == 1 ? "On 1 tile." : $"On {tiles} tiles.";
        RefreshPreview();
    }

    void RefreshPreview()
    {
        if (selectedId is null) return;
        var tile = Catalog.Resolve(new TileDefinition { Id = "preview", Label = "", Icon = "", Uses = selectedId }, e => Ha.Entity(e)?.StateText);
        if (tile is null) return;
        if (IsZoom)
        {
            var state = new TileState(tile);
#if WINDOWS
            state.Show(ZoomReadings.For(Catalog, host.Zoom.State).GetValueOrDefault(selectedId)); // the page's draft, not yet saved
#endif
            PreviewTile.BindingContext = state;
            PreviewNote.Text = "With what Zoom on this PC is doing now, as the Show draws it.";
            return;
        }
        var entityId = Widget?.EntityId;
        PreviewTile.BindingContext = new TileState(tile) { IsOn = Ha.Entity(entityId)?.State == "on" };
        PreviewNote.Text = Widget is { EntityId: not null }
            ? "With its state as Home Assistant has it now. The Show draws it this way once it is linked to Home Assistant."
            : "";
    }

    void OnNameChanged(object? sender, TextChangedEventArgs e)
    {
        if (populating || string.IsNullOrWhiteSpace(e.NewTextValue)) return;
        var name = e.NewTextValue;
        if (Widget is { } w) Change(Catalog.Replace(w with { Name = name }), soon: true);
        else if (Action is { } a) Change(Catalog.Replace(a with { Name = name }), soon: true);
    }

    // ---- Entities

    void OnGoToHomeAssistant(object? sender, EventArgs e) => _ = Shell.Current.GoToAsync("//homeassistant");

    void OnEntitySearchChanged(object? sender, TextChangedEventArgs e) => ShowEntities(e.NewTextValue ?? "");

    void ShowEntities(string query)
    {
        var words = query.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        IEnumerable<HaEntity> found = Ha.States;
        if (words.Length > 0)
            found = found.Where(en => words.All(w => en.Name.Contains(w, StringComparison.OrdinalIgnoreCase) || en.EntityId.Contains(w, StringComparison.OrdinalIgnoreCase)));
        else
            // Before anything is typed, what a tile most often shows or runs comes first: the
            // entity list is in name order, and starts with backups and updates otherwise.
            found = found.OrderBy(en => Array.IndexOf(Action is not null ? ActionDomains : WidgetDomains, en.Domain) is var i and >= 0 ? i : int.MaxValue);
        populating = true;
        EntityResults.SelectedItem = null;
        EntityResults.ItemsSource = found.Take(80).ToList();
        populating = false;
    }

    void OnEntityPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (populating || e.CurrentSelection.FirstOrDefault() is not HaEntity entity) return;
        var services = Ha.ServicesFor(entity.EntityId);
        // A name nobody has chosen yet ("New widget", or "New tile" from before the catalog) takes the entity's.
        var named = (string current) => current.StartsWith("New ", StringComparison.Ordinal) ? entity.Name : current;
        if (Widget is { } w)
        {
            // A first entity names the widget, and one that can be toggled is toggled by a tap.
            var tap = w.EntityId is null && w.Tap == WidgetTap.Nothing && services.Contains("toggle") ? WidgetTap.Toggle : w.Tap;
            if (tap == WidgetTap.Toggle && services.Count > 0 && !services.Contains("toggle")) tap = WidgetTap.Nothing;
            Change(Catalog.Replace(w with { EntityId = entity.EntityId, Name = named(w.Name), Tap = tap }));
        }
        else if (Action is { } a)
        {
            var service = PreferredServices.FirstOrDefault(services.Contains) ?? services.FirstOrDefault();
            Change(Catalog.Replace(a with
            {
                EntityId = entity.EntityId,
                Name = named(a.Name),
                Service = service is null ? null : $"{entity.Domain}.{service}",
            }));
        }
        populating = true;
        EntityResults.SelectedItem = null;
        populating = false;
        RefreshEditor();
    }

    // ---- An action's service

    void RefreshServices(ActionDefinition action)
    {
        var domain = action.EntityId?.Split('.')[0];
        var names = Ha.ServicesFor(action.EntityId).Select(s => $"{domain}.{s}").ToList();
        if (action.Service is { } current && !names.Contains(current)) names.Insert(0, current);
        populating = true;
        ServicePicker.ItemsSource = names;
        ServicePicker.SelectedIndex = action.Service is null ? -1 : names.IndexOf(action.Service);
        ServicePicker.IsEnabled = names.Count > 0;
        populating = false;
    }

    void OnServicePicked(object? sender, EventArgs e)
    {
        if (populating || Action is not { } a || ServicePicker.SelectedItem is not string service) return;
        Change(Catalog.Replace(a with { Service = service }));
    }

    // ---- A widget's tap

    void RefreshTap(WidgetDefinition widget)
    {
        var zoom = widget.Source == WidgetSource.Zoom;
        var services = Ha.ServicesFor(widget.EntityId);
        // Unknown until connected: then nothing is ruled out. A meeting has no toggle: leaving is an action, which asks first.
        var canToggle = zoom ? widget.Zoom != ZoomPart.Meeting
            : widget.EntityId is not null && (Ha.Services.Count == 0 || services.Contains("toggle"));
        TapToggle.Text = zoom ? ToggleName(widget.Zoom) : "Toggle it";
        TapToggle.IsEnabled = canToggle || widget.Tap == WidgetTap.Toggle;
        TapAction.IsEnabled = Catalog.Actions.Count > 0;
        foreach (var (button, tap) in new[] { (TapNothing, WidgetTap.Nothing), (TapToggle, WidgetTap.Toggle), (TapAction, WidgetTap.RunAction) })
            button.BackgroundColor = widget.Tap == tap ? Color.FromArgb("#1F4F5C") : Color.FromArgb("#262D35");

        TapNote.Text = zoom
            ? widget.Zoom == ZoomPart.Meeting ? "To leave from here, make an action that leaves the meeting, and run it." : ""
            : widget.EntityId is null ? "Choose what it shows first to toggle it."
            : !canToggle ? $"{Ha.Entity(widget.EntityId)?.Name ?? widget.EntityId} can't be toggled."
            : Catalog.Actions.Count == 0 ? "Make an action to run one from here."
            : "";
        TapNote.IsVisible = TapNote.Text.Length > 0;

        TapActionPicker.IsVisible = widget.Tap == WidgetTap.RunAction;
        populating = true;
        TapActionPicker.ItemsSource = Catalog.Actions.Select(a => a.Name).ToList();
        TapActionPicker.SelectedIndex = Catalog.Actions.ToList().FindIndex(a => a.Id == widget.ActionId);
        populating = false;
    }

    void OnTapNothing(object? sender, EventArgs e) => SetTap(WidgetTap.Nothing);
    void OnTapToggle(object? sender, EventArgs e) => SetTap(WidgetTap.Toggle);

    void OnTapAction(object? sender, EventArgs e)
    {
        if (Widget is not { } w || Catalog.Actions.Count == 0) return;
        Change(Catalog.Replace(w with { Tap = WidgetTap.RunAction, ActionId = w.ActionId ?? Catalog.Actions[0].Id }));
        RefreshEditor();
    }

    void SetTap(WidgetTap tap)
    {
        if (Widget is not { } w) return;
        Change(Catalog.Replace(w with { Tap = tap, ActionId = null }));
        RefreshEditor();
    }

    void OnTapActionPicked(object? sender, EventArgs e)
    {
        if (populating || Widget is not { } w || TapActionPicker.SelectedIndex < 0) return;
        Change(Catalog.Replace(w with { Tap = WidgetTap.RunAction, ActionId = Catalog.Actions[TapActionPicker.SelectedIndex].Id }));
    }

    // ---- Where it comes from, and Zoom

    static string PartName(ZoomPart part) => part switch
    {
        ZoomPart.Microphone => "Microphone",
        ZoomPart.Camera => "Camera",
        ZoomPart.Hand => "Hand",
        ZoomPart.Sharing => "Sharing",
        _ => "Meeting",
    };

    static string ToggleName(ZoomPart part) => part switch
    {
        ZoomPart.Microphone => "Mute or unmute",
        ZoomPart.Camera => "Camera on or off",
        ZoomPart.Hand => "Raise or lower",
        ZoomPart.Sharing => "Share or stop",
        _ => "Toggle it",
    };

    /// <summary>What a widget showing this part does, in a line.</summary>
    static string PartNote(ZoomPart part) => part switch
    {
        ZoomPart.Microphone => "Microphone: lights up while people can hear you, and reads Live or Muted. Tap to mute or unmute.",
        ZoomPart.Camera => "Camera: lights up while your video is on. Tap to turn it on or off.",
        ZoomPart.Hand => "Hand: lights up while your hand is raised. Tap to raise or lower it.",
        ZoomPart.Sharing => "Sharing: lights up while you're sharing. Tap to open Zoom's share picker on this PC, or to stop sharing.",
        _ => "Meeting: lights up while you're in a meeting, and shows its name when one of your join actions started it. " +
             "It only shows: to leave or join from the tile, set it to run that action.",
    };

    static (string Icon, string Accent) LooksOf(ZoomPart part) => part switch
    {
        // The microphone lights coral when it is live: the colour that says people can hear.
        ZoomPart.Microphone => ("microphone", Accents.Coral),
        ZoomPart.Camera => ("video", Accents.Blue),
        ZoomPart.Hand => ("hand-back-right", Accents.Amber),
        ZoomPart.Sharing => ("monitor-share", Accents.Teal),
        _ => ("account-group", Accents.Violet),
    };

    static readonly string[] ZoomIcons = ["microphone", "video", "hand-back-right", "monitor-share", "account-group", "video-account", "phone-hangup"];

    /// <summary>Whether a name or icon is still one this page chose, so choosing again may replace it.</summary>
    static bool Unchosen(string name) => name.StartsWith("New ", StringComparison.Ordinal) ||
        Enum.GetValues<ZoomPart>().Any(p => PartName(p) == name) || name is "Join meeting" or "Leave meeting";

    static bool UnchosenIcon(string icon) => icon is "gesture-tap" or "gesture-tap-button" || ZoomIcons.Contains(icon);

    void RefreshSource(WidgetDefinition? widget, ActionDefinition? action)
    {
        SourceButtons.Children.Clear();
        if (widget is not null)
        {
            SourceCaption.Text = "From";
            SourceButtons.Children.Add(Choice("Home Assistant", widget.Source == WidgetSource.HomeAssistant, () => SetSource(WidgetSource.HomeAssistant)));
            SourceButtons.Children.Add(Choice("Zoom on this PC", widget.Source == WidgetSource.Zoom, () => SetSource(WidgetSource.Zoom)));
        }
        else if (action is not null)
        {
            SourceCaption.Text = "Does";
            SourceButtons.Children.Add(Choice("Home Assistant", action.Does == ActionKind.HomeAssistant, () => SetDoes(ActionKind.HomeAssistant)));
            SourceButtons.Children.Add(Choice("Join a Zoom meeting", action.Does == ActionKind.ZoomJoin, () => SetDoes(ActionKind.ZoomJoin)));
            SourceButtons.Children.Add(Choice("Leave the Zoom meeting", action.Does == ActionKind.ZoomLeave, () => SetDoes(ActionKind.ZoomLeave)));
        }
    }

    static Button Choice(string text, bool chosen, System.Action picked)
    {
        var button = new Button { Text = text, BackgroundColor = Color.FromArgb(chosen ? "#1F4F5C" : "#262D35") };
        button.Clicked += (_, _) => picked();
        return button;
    }

    void SetSource(WidgetSource source)
    {
        if (Widget is not { } w || w.Source == source) return;
        var next = w with { Source = source, Tap = WidgetTap.Nothing, ActionId = null };
        if (source == WidgetSource.Zoom) next = WithPart(next with { Tap = WidgetTap.Toggle }, w.Zoom);
        else if (Unchosen(w.Name)) next = next with { Name = "New widget", Icon = UnchosenIcon(w.Icon) ? "gesture-tap" : w.Icon };
        Change(Catalog.Replace(next));
        TestNote.Text = "";
        RefreshEditor();
    }

    /// <summary>A Zoom widget showing <paramref name="part"/>, renamed and redrawn for it unless someone chose its name, icon or colour.</summary>
    static WidgetDefinition WithPart(WidgetDefinition w, ZoomPart part)
    {
        var (icon, accent) = LooksOf(part);
        var next = w with { Zoom = part };
        if (Unchosen(w.Name)) next = next with { Name = PartName(part) };
        if (UnchosenIcon(w.Icon))
            next = next with { Icon = icon, Accent = w.Accent == Accents.Amber || Enum.GetValues<ZoomPart>().Any(p => LooksOf(p).Accent == w.Accent) ? accent : w.Accent };
        // A meeting has no toggle.
        if (part == ZoomPart.Meeting && next.Tap == WidgetTap.Toggle) next = next with { Tap = WidgetTap.Nothing };
        if (part != ZoomPart.Meeting && w.Zoom == ZoomPart.Meeting && w.Tap == WidgetTap.Nothing) next = next with { Tap = WidgetTap.Toggle };
        return next;
    }

    void SetDoes(ActionKind does)
    {
        if (Action is not { } a || a.Does == does) return;
        var (name, icon, accent) = does switch
        {
            ActionKind.ZoomJoin => ("Join meeting", "video-account", Accents.Blue),
            ActionKind.ZoomLeave => ("Leave meeting", "phone-hangup", Accents.Coral),
            _ => ("New action", "gesture-tap-button", Accents.Violet),
        };
        var next = a with { Does = does };
        if (Unchosen(a.Name)) next = next with { Name = name };
        if (UnchosenIcon(a.Icon)) next = next with { Icon = icon, Accent = accent };
        Change(Catalog.Replace(next));
        TestNote.Text = "";
        RefreshEditor();
    }

    void RefreshZoom(WidgetDefinition? widget, ActionDefinition? action)
    {
        ZoomPartField.IsVisible = widget is not null;
        if (widget is not null)
        {
            ZoomPartNote.Text = PartNote(widget.Zoom);
            ZoomParts.Children.Clear();
            foreach (var part in Enum.GetValues<ZoomPart>())
                ZoomParts.Children.Add(Choice(PartName(part), widget.Zoom == part, () =>
                {
                    if (Widget is not { } w || w.Zoom == part) return;
                    Change(Catalog.Replace(WithPart(w, part)));
                    RefreshEditor();
                }));
        }

        MeetingField.IsVisible = action is { Does: ActionKind.ZoomJoin };
        if (action is { Does: ActionKind.ZoomJoin })
        {
            populating = true;
            if (!MeetingEntry.IsFocused && MeetingEntry.Text != (action.MeetingLink ?? "")) MeetingEntry.Text = action.MeetingLink ?? "";
            populating = false;
            ShowMeetingNote(action.MeetingLink);
        }

        TestButton.Text = widget is not null
            ? widget.Tap switch { WidgetTap.Toggle => $"Test: {ToggleName(widget.Zoom).ToLowerInvariant()}", WidgetTap.RunAction => "Test: run its action", _ => "Test" }
            : action!.Does == ActionKind.ZoomJoin ? "Test: join now" : "Test: leave now";
        ShowZoomNow();
    }

    void ShowMeetingNote(string? link)
    {
        var meeting = ZoomMeeting.Parse(link, out var problem);
        MeetingNote.Text = meeting is null
            ? string.IsNullOrWhiteSpace(link) ? "The link from the invitation, with the passcode in it. It stays on this PC: the Show only asks the PC to join." : problem
            : $"Meeting {meeting.DisplayId}{(meeting.Passcode is null ? " · no passcode in the link" : " · passcode included")}. It stays on this PC: the Show only asks the PC to join.";
        MeetingNote.TextColor = meeting is null && !string.IsNullOrWhiteSpace(link) ? Theme.Coral : Theme.TextSecondary;
    }

    void OnMeetingChanged(object? sender, TextChangedEventArgs e)
    {
        if (populating || Action is not { Does: ActionKind.ZoomJoin } a) return;
        var link = string.IsNullOrWhiteSpace(e.NewTextValue) ? null : e.NewTextValue.Trim();
        ShowMeetingNote(link);
        Change(Catalog.Replace(a with { MeetingLink = link }), soon: true);
    }

    void ShowZoomNow()
    {
#if WINDOWS
        var z = host.Zoom.State;
        static string Of(bool? value, string yes, string no) => value is { } v ? v ? yes : no : $"{no}?";
        ZoomNow.Text = !z.Running ? "Zoom now: not running."
            : !z.InMeeting ? "Zoom now: running, not in a meeting."
            : $"Zoom now: in {(z.Meeting is { } name ? $"“{name}”" : "a meeting")} · {Of(z.Muted is { } m ? !m : null, "mic live", "muted")} · " +
              $"{Of(z.VideoOn, "camera on", "camera off")} · {Of(z.HandRaised, "hand raised", "hand down")} · {Of(z.Sharing, "sharing", "not sharing")}";
#else
        ZoomNow.Text = "Zoom is worked from the companion on Windows.";
#endif
    }

    async void OnTest(object? sender, EventArgs e)
    {
        if (selectedId is not { } id) return;
        Flush();
        // Leaving asks first, as it does on the Show.
        var leaves = Action is { Does: ActionKind.ZoomLeave } ||
                     (Widget is { Tap: WidgetTap.RunAction } w && Catalog.FindAction(w.ActionId) is { Does: ActionKind.ZoomLeave });
        if (leaves)
        {
#if WINDOWS
            var meeting = host.Zoom.State.Meeting;
#else
            string? meeting = null;
#endif
            if (!await DisplayAlertAsync("Test", meeting is null ? "Leave the meeting?" : $"Leave {meeting}?", "Yes, leave", "No")) return;
        }
        TestNote.Text = host.Test(id);
    }

    void OnSaveZoomDetails(object? sender, EventArgs e)
    {
#if WINDOWS
        host.Zoom.WriteDiagnostics();
        TestNote.Text = $"Saved to {Platforms.Windows.ZoomControl.DiagnosticsPath}";
#endif
    }

    // ---- Looks

    void RefreshSwatches(string selected)
    {
        AccentSwatches.Children.Clear();
        foreach (var name in Accents.All)
        {
            var swatch = new Border
            {
                WidthRequest = 30, HeightRequest = 30,
                BackgroundColor = Theme.Accent(name),
                Stroke = name == selected ? Theme.Text : Colors.Transparent,
                StrokeThickness = 3,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.Ellipse(),
            };
            ToolTipProperties.SetText(swatch, name);
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) =>
            {
                if (Widget is { } w) Change(Catalog.Replace(w with { Accent = name }));
                else if (Action is { } a) Change(Catalog.Replace(a with { Accent = name }));
                RefreshSwatches(name);
            };
            swatch.GestureRecognizers.Add(tap);
            AccentSwatches.Children.Add(swatch);
        }
    }

    void OnIconSearchChanged(object? sender, TextChangedEventArgs e) => ShowIcons(e.NewTextValue ?? "");

    void ShowIcons(string query)
    {
        populating = true;
        IconResults.SelectedItem = null;
        IconResults.ItemsSource = IconChoices.Find(query);
        populating = false;
    }

    void OnIconPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (populating || e.CurrentSelection.FirstOrDefault() is not string icon) return;
        if (Widget is { } w) Change(Catalog.Replace(w with { Icon = icon }));
        else if (Action is { } a) Change(Catalog.Replace(a with { Icon = icon }));
        IconCaption.Text = $"Icon: {icon}";
        populating = true;
        IconResults.SelectedItem = null;
        populating = false;
    }

    // ---- Deleting

    async void OnDelete(object? sender, EventArgs e)
    {
        if (selectedId is not { } id) return;
        Flush();
        var name = Catalog.NameOf(id);
        var tiles = TileCatalog.TilesUsing(host.Layouts, id);
        var tapping = Catalog.Widgets.Where(w => w.ActionId == id).Select(w => w.Name).ToList();
        var consequences = string.Join(" ", new[]
        {
            tiles == 0 ? null : tiles == 1 ? "Its tile is taken off its layout." : $"Its {tiles} tiles are taken off their layouts.",
            tapping.Count == 0 ? null : $"{string.Join(", ", tapping)} will do nothing when tapped.",
        }.OfType<string>());
        if (!await DisplayAlertAsync("Delete", $"Delete “{name}”? {consequences} This can't be undone.".Replace("  ", " "), "Delete", "Cancel"))
            return;

        var layouts = tiles == 0 ? null : TileCatalog.WithoutTilesUsing(host.Layouts, id);
        Status.Text = host.SaveCatalog(Catalog.Delete(id), layouts);
        selectedId = host.Catalog.Widgets.FirstOrDefault()?.Id ?? host.Catalog.Actions.FirstOrDefault()?.Id;
        RefreshList();
        RefreshEditor();
    }
}
