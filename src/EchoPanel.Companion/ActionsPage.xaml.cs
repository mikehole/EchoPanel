using EchoPanel.Core;
using EchoPanel.Core.HomeAssistant;
using EchoPanel.Core.Zoom;
using EchoPanel.UI;

namespace EchoPanel.Companion;

/// <summary>
/// Where what tiles are made from is kept, as a tree: Home Assistant's widgets (one entity, and
/// something to do when tapped) and actions (one service), and Zoom's built-in parts, which are only
/// switched on or off, and meetings, a name and a link. Each is used by any number of tiles in any
/// layout, and every change is saved at once (a name, after a pause in typing) and sent to the Shows it
/// changes. Tiles are added in Layout.
/// </summary>
public partial class ActionsPage : ContentPage
{
    /// <summary>What to open when the page next appears, set by the layout designer.</summary>
    public static string? Requested { get; set; }

    /// <summary>The services an action is likeliest to want, first match wins.</summary>
    static readonly string[] PreferredServices = ["turn_on", "toggle", "press", "trigger", "open_cover", "lock"];

    static readonly string[] WidgetDomains =
        ["light", "switch", "fan", "climate", "cover", "lock", "media_player", "sensor", "binary_sensor", "input_boolean", "vacuum"];
    static readonly string[] ActionDomains = ["scene", "script", "button", "input_button", "automation"];

    static readonly Color Selected = Color.FromArgb("#2C3540");
    static readonly Color Chosen = Color.FromArgb("#1F4F5C");
    static readonly Color Unchosen = Color.FromArgb("#262D35");

    // The tree's branches, by key; those in here are folded.
    const string HaBranch = "ha", WidgetsBranch = "ha.widgets", ActionsBranch = "ha.actions", ZoomBranch = "zoom", MeetingsBranch = "zoom.meetings";
    readonly HashSet<string> folded = [];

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
        // What Zoom is doing, kept current on screen while a Zoom part or meeting is open.
        zoomTimer = Dispatcher.CreateTimer();
        zoomTimer.Interval = TimeSpan.FromSeconds(1);
        zoomTimer.Tick += (_, _) => { if (IsZoom) { ShowZoomNow(); RefreshPreview(); } };

        host.HomeAssistant.Changed += (_, _) => { RefreshTree(); RefreshEditor(); };
        host.LayoutSaved += (_, _) => { RefreshTree(); RefreshEditor(); };
        selectedId = FirstChoice(host.Catalog);
        RefreshTree();
        RefreshEditor();
        ShowIcons("");
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (Requested is { } id && Catalog.Contains(id)) Reveal(id);
        Requested = null;
        RefreshTree();
        RefreshEditor();
        zoomTimer.Start();
        host.ZoomOnScreen = IsZoom;
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        zoomTimer.Stop();
        host.ZoomOnScreen = false;
        Flush();
    }

    TileCatalog Catalog => draft ?? host.Catalog;
    WidgetDefinition? Widget => Catalog.FindWidget(selectedId);
    ActionDefinition? Action => Catalog.FindAction(selectedId);
    MeetingDefinition? Meeting => Catalog.FindMeeting(selectedId);
    ZoomPartInfo? Part => ZoomParts.Find(selectedId);
    HomeAssistantLink Ha => host.HomeAssistant;

    /// <summary>What is open works Zoom: one of its parts, or a meeting.</summary>
    bool IsZoom => Part is not null || Meeting is not null;

    static string FirstChoice(TileCatalog catalog) =>
        catalog.Widgets.FirstOrDefault()?.Id ?? catalog.Actions.FirstOrDefault()?.Id ?? ZoomParts.All[0].Id;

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
        RefreshTree();
        RefreshPreview();
    }

    // ---- The tree

    void RefreshTree()
    {
        var catalog = Catalog;
        // Rebuilt whole, so put back where it was scrolled to: a row tapped stays under the pointer.
        var scrolled = TreeScroll.ScrollY;
        Tree.Children.Clear();

        Tree.Children.Add(Branch(HaBranch, "Home Assistant", "home-assistant", 0));
        if (!folded.Contains(HaBranch))
        {
            Tree.Children.Add(Branch(WidgetsBranch, "Widgets", null, 1));
            if (!folded.Contains(WidgetsBranch))
            {
                foreach (var w in catalog.Widgets) Tree.Children.Add(Leaf(w.Id, w.Name, w.EntityId ?? "Not linked yet", 2));
                Tree.Children.Add(Adder("+ Widget", 2, AddWidget));
            }
            Tree.Children.Add(Branch(ActionsBranch, "Actions", null, 1));
            if (!folded.Contains(ActionsBranch))
            {
                foreach (var a in catalog.Actions)
                    Tree.Children.Add(Leaf(a.Id, a.Name, a.Service is { } s && a.EntityId is { } e ? $"{s} · {e}" : "Not linked yet", 2));
                Tree.Children.Add(Adder("+ Action", 2, AddAction));
            }
        }

        Tree.Children.Add(Branch(ZoomBranch, "Zoom", "video", 0));
        if (!folded.Contains(ZoomBranch))
        {
            foreach (var part in ZoomParts.All) Tree.Children.Add(ZoomLeaf(part, catalog.IsOn(part.Part)));
            Tree.Children.Add(Branch(MeetingsBranch, "Meetings", null, 1));
            if (!folded.Contains(MeetingsBranch))
            {
                foreach (var m in catalog.Meetings)
                    Tree.Children.Add(Leaf(m.Id, m.Name, ZoomMeeting.Parse(m.Link, out _) is { } link ? $"Joins {link.DisplayId}" : "No link yet", 2));
                Tree.Children.Add(Adder("+ Meeting", 2, AddMeeting));
            }
        }

        var pc = Row(0, Glyph("monitor", Theme.TextMuted), new Label
        {
            Text = "PC · later", FontSize = 14, TextColor = Theme.TextMuted, VerticalOptions = LayoutOptions.Center,
        }, null);
        pc.Margin = new Thickness(0, 10, 0, 0);
        Tree.Children.Add(pc);
        if (scrolled > 0) Dispatcher.Dispatch(() => _ = TreeScroll.ScrollToAsync(0, scrolled, false));
    }

    static Label Glyph(string icon, Color colour, double size = 18) => new()
    {
        Text = Mdi.Glyph(icon), FontFamily = Mdi.FontFamily, FontSize = size, TextColor = colour,
        VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center,
    };

    /// <summary>A row of the tree: indented, with something at the left (a fold arrow or a tick) and its text.</summary>
    static Border Row(int depth, View? lead, View body, System.Action? tapped, bool selected = false)
    {
        var grid = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(depth * 18), new ColumnDefinition(26), new ColumnDefinition(GridLength.Star) },
            ColumnSpacing = 4,
        };
        if (lead is not null) grid.Add(lead, 1);
        grid.Add(body, 2);
        var row = new Border
        {
            StrokeThickness = 0,
            Padding = new Thickness(6, 5),
            BackgroundColor = selected ? Selected : Colors.Transparent,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 },
            Content = grid,
        };
        if (tapped is not null)
        {
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => tapped();
            row.GestureRecognizers.Add(tap);
        }
        return row;
    }

    View Branch(string key, string title, string? icon, int depth)
    {
        var open = !folded.Contains(key);
        View body = new Label
        {
            Text = title, FontFamily = "OpenSansSemibold", FontSize = depth == 0 ? 15 : 13,
            TextColor = depth == 0 ? Theme.Text : Theme.TextSecondary, VerticalOptions = LayoutOptions.Center,
        };
        if (icon is not null)
            body = new HorizontalStackLayout { Spacing = 8, Children = { Glyph(icon, Theme.TextSecondary), body } };
        var row = Row(depth, Glyph(open ? "chevron-down" : "chevron-right", Theme.TextMuted), body, () =>
        {
            if (!folded.Remove(key)) folded.Add(key);
            RefreshTree();
        });
        if (depth == 0) row.Margin = new Thickness(0, 10, 0, 0);
        return row;
    }

    View Leaf(string id, string name, string detail, int depth)
    {
        var tiles = TileCatalog.TilesUsing(host.Layouts, id);
        return Row(depth, null, new VerticalStackLayout
        {
            Children =
            {
                new Label { Text = name, FontSize = 14, TextColor = Theme.Text, LineBreakMode = LineBreakMode.TailTruncation },
                new Label
                {
                    Text = $"{detail} · {TilesText(tiles)}",
                    FontSize = 11, TextColor = Theme.TextMuted, LineBreakMode = LineBreakMode.TailTruncation,
                },
            },
        }, () => Select(id), selected: id == selectedId);
    }

    /// <summary>One of Zoom's parts: its tick switches it on or off; the rest of the row opens it.</summary>
    View ZoomLeaf(ZoomPartInfo part, bool on)
    {
        var tick = Glyph(on ? "checkbox-marked" : "checkbox-blank-outline", on ? Theme.Teal : Theme.TextMuted, 20);
        var tickTap = new TapGestureRecognizer();
        tickTap.Tapped += (_, _) => _ = Switch(part, !on);
        tick.GestureRecognizers.Add(tickTap);
        ToolTipProperties.SetText(tick, on ? $"Switch {part.Name} off" : $"Switch {part.Name} on");
        var tiles = TileCatalog.TilesUsing(host.Layouts, part.Id);
        return Row(1, tick, new VerticalStackLayout
        {
            Children =
            {
                new Label { Text = part.Name, FontSize = 14, TextColor = on ? Theme.Text : Theme.TextSecondary },
                new Label { Text = on ? TilesText(tiles) : "Off", FontSize = 11, TextColor = Theme.TextMuted },
            },
        }, () => Select(part.Id), selected: part.Id == selectedId);
    }

    static View Adder(string text, int depth, System.Action add) =>
        Row(depth, null, new Label { Text = text, FontSize = 13, TextColor = Theme.Teal, VerticalOptions = LayoutOptions.Center }, add);

    static string TilesText(int tiles) => tiles == 0 ? "on no tile" : tiles == 1 ? "on 1 tile" : $"on {tiles} tiles";

    /// <summary>Opens <paramref name="id"/>, unfolding the branches it is in.</summary>
    void Reveal(string id)
    {
        selectedId = id;
        var catalog = Catalog;
        if (catalog.FindWidget(id) is not null) { folded.Remove(HaBranch); folded.Remove(WidgetsBranch); }
        else if (catalog.FindAction(id) is not null) { folded.Remove(HaBranch); folded.Remove(ActionsBranch); }
        else if (catalog.FindMeeting(id) is not null) { folded.Remove(ZoomBranch); folded.Remove(MeetingsBranch); }
        else if (ZoomParts.Find(id) is not null) folded.Remove(ZoomBranch);
    }

    void Select(string id)
    {
        Flush();
        Reveal(id);
        Status.Text = "";
        TestNote.Text = "";
        EntitySearch.Text = "";
        host.ZoomOnScreen = IsZoom;
        RefreshTree();
        RefreshEditor();
    }

    void AddWidget()
    {
        Flush();
        Change(Catalog.AddWidget("New widget", out var id));
        Select(id);
        NameEntry.Focus();
    }

    void AddAction()
    {
        Flush();
        Change(Catalog.AddAction("New action", out var id));
        Select(id);
        NameEntry.Focus();
    }

    void AddMeeting()
    {
        Flush();
        Change(Catalog.AddMeeting("New meeting", out var id));
        Select(id);
        NameEntry.Focus();
    }

    // ---- The editor

    void RefreshEditor()
    {
        var widget = Widget;
        var action = Action;
        var meeting = Meeting;
        var part = Part;
        var ha = widget is not null || action is not null;
        EditorScroll.IsVisible = ha || meeting is not null || part is not null;
        if (!EditorScroll.IsVisible) return;

        KindLine.IsVisible = part is null;
        KindLine.Text = widget is not null ? "Home Assistant widget: shows one thing, and can do something when tapped"
            : action is not null ? "Home Assistant action: does one thing"
            : "Zoom meeting: tap its tile on the Show to join it on this PC";
        ZoomEditor.IsVisible = part is not null;
        NameField.IsVisible = part is null;
        MeetingField.IsVisible = meeting is not null;
        ZoomTry.IsVisible = part is not null || meeting is not null;
        HaFields.IsVisible = ha;
        DeleteButton.IsVisible = part is null;
        UsedOn.IsVisible = part is null;

        if (part is null)
        {
            populating = true;
            var name = widget?.Name ?? action?.Name ?? meeting!.Name;
            if (NameEntry.Text != name && !NameEntry.IsFocused) NameEntry.Text = name;
            populating = false;
            var tiles = TileCatalog.TilesUsing(host.Layouts, selectedId!);
            UsedOn.Text = tiles == 0 ? "Not on any tile yet: add it to a layout in Layout." : tiles == 1 ? "On 1 tile." : $"On {tiles} tiles.";
        }

        if (part is not null) RefreshPart(part);
        if (meeting is not null) RefreshMeeting(meeting);
        if (ha) RefreshHa(widget, action);
        if (IsZoom) ShowZoomNow();
        RefreshPreview();
    }

    void RefreshPreview()
    {
        if (selectedId is null) return;
        var catalog = Catalog;
        // A part that is off is drawn as it would be once on.
        if (Part is { } part && !catalog.IsOn(part.Part)) catalog = catalog.SwitchZoom(part.Part, true);
        var tile = catalog.Resolve(new TileDefinition { Id = "preview", Label = "", Icon = "", Uses = selectedId }, e => Ha.Entity(e)?.StateText);
        if (tile is null) return;
        if (IsZoom)
        {
            var state = new TileState(tile);
#if WINDOWS
            var zoom = host.Zoom.State;
            state.Show(Part is { } p ? ZoomReadings.Of(p.Part, zoom) : ZoomReadings.Join(Meeting!, zoom));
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
        else if (Meeting is { } m) Change(Catalog.Replace(m with { Name = name }), soon: true);
    }

    // ---- Zoom's parts

    static string TestText(ZoomPart part) => part switch
    {
        ZoomPart.Microphone => "Test: mute or unmute",
        ZoomPart.Camera => "Test: camera on or off",
        ZoomPart.Hand => "Test: raise or lower",
        ZoomPart.Sharing => "Test: share or stop",
        _ => "Test: leave now",
    };

    void RefreshPart(ZoomPartInfo part)
    {
        var on = Catalog.IsOn(part.Part);
        ZoomTitle.Text = part.Name;
        ZoomSub.Text = $"Zoom on this PC · {(on ? TilesText(TileCatalog.TilesUsing(host.Layouts, part.Id)) : "off")}";
        ZoomOnButton.BackgroundColor = on ? Chosen : Unchosen;
        ZoomOffButton.BackgroundColor = on ? Unchosen : Chosen;
        ZoomOnNote.Text = on ? "On: can be added as a tile in Layout." : "Off: not offered in Layout.";
        ZoomDescription.Text = part.Description;
        TestButton.IsVisible = part.Taps;
        TestButton.Text = TestText(part.Part);
    }

    void OnZoomOn(object? sender, EventArgs e) { if (Part is { } part) _ = Switch(part, true); }
    void OnZoomOff(object? sender, EventArgs e) { if (Part is { } part) _ = Switch(part, false); }

    /// <summary>Switches a part on or off. Off takes its tiles off their layouts, once asked.</summary>
    async Task Switch(ZoomPartInfo part, bool on)
    {
        Flush();
        if (Catalog.IsOn(part.Part) == on) return;
        LayoutLibrary? layouts = null;
        if (!on && TileCatalog.TilesUsing(host.Layouts, part.Id) is var tiles and > 0)
        {
            var taken = tiles == 1 ? "Its tile is taken off its layout." : $"Its {tiles} tiles are taken off their layouts.";
            if (!await DisplayAlertAsync("Switch off", $"Switch {part.Name} off? {taken}", "Switch off", "Cancel")) return;
            layouts = TileCatalog.WithoutTilesUsing(host.Layouts, part.Id);
        }
        Status.Text = host.SaveCatalog(Catalog.SwitchZoom(part.Part, on), layouts);
        RefreshTree();
        RefreshEditor();
    }

    // ---- Meetings

    void RefreshMeeting(MeetingDefinition meeting)
    {
        populating = true;
        if (!MeetingEntry.IsFocused && MeetingEntry.Text != (meeting.Link ?? "")) MeetingEntry.Text = meeting.Link ?? "";
        populating = false;
        ShowMeetingNote(meeting.Link);
        TestButton.IsVisible = true;
        TestButton.Text = "Test: join now";
    }

    void ShowMeetingNote(string? link)
    {
        var meeting = ZoomMeeting.Parse(link, out var problem);
        MeetingNote.Text = meeting is null
            ? string.IsNullOrWhiteSpace(link) ? "The link from the invitation, with the passcode in it. It stays on this PC: the Show only asks the PC to join." : problem
            : $"Meeting {meeting.DisplayId}{(meeting.Passcode is null ? " · no passcode in the link" : " · passcode included")} · stays on this PC";
        MeetingNote.TextColor = meeting is null && !string.IsNullOrWhiteSpace(link) ? Theme.Coral : Theme.TextSecondary;
    }

    void OnMeetingChanged(object? sender, TextChangedEventArgs e)
    {
        if (populating || Meeting is not { } m) return;
        var link = string.IsNullOrWhiteSpace(e.NewTextValue) ? null : e.NewTextValue.Trim();
        ShowMeetingNote(link);
        Change(Catalog.Replace(m with { Link = link }), soon: true);
    }

    // ---- Trying Zoom here

    void ShowZoomNow()
    {
#if WINDOWS
        var z = host.Zoom.State;
        static string Of(bool? value, string yes, string no) => value is { } v ? v ? yes : no : $"{no}?";
        ZoomNow.Text = !z.Running ? "Zoom now: not running."
            : !z.InMeeting ? "Zoom now: running, not in a meeting."
            : $"Zoom now: in {(z.Meeting is { } name ? $"“{name}”" : "a meeting")} · {Of(z.Muted is { } m ? !m : null, "mic live", "muted")} · " +
              $"{Of(z.VideoOn, "camera on", "camera off")} · {Of(z.HandRaised, "hand raised", "hand down")} · {Of(z.Sharing, "sharing", "not sharing")}";
        DiagnosticsButton.IsVisible = true;
#else
        ZoomNow.Text = "Zoom is worked from the companion on Windows.";
        DiagnosticsButton.IsVisible = false;
#endif
    }

    async void OnTest(object? sender, EventArgs e)
    {
        if (selectedId is not { } id) return;
        Flush();
        // Leaving asks first, as it does on the Show.
        if (Part is { Part: ZoomPart.Leave })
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

    // ---- Home Assistant

    void RefreshHa(WidgetDefinition? widget, ActionDefinition? action)
    {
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

        ServiceField.IsVisible = action is not null;
        TapField.IsVisible = widget is not null;
        if (action is not null) RefreshServices(action);
        if (widget is not null) RefreshTap(widget);

        RefreshSwatches(widget?.Accent ?? action!.Accent);
        IconCaption.Text = $"Icon: {widget?.Icon ?? action!.Icon}";
    }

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

    void RefreshTap(WidgetDefinition widget)
    {
        var services = Ha.ServicesFor(widget.EntityId);
        // Unknown until connected: then nothing is ruled out.
        var canToggle = widget.EntityId is not null && (Ha.Services.Count == 0 || services.Contains("toggle"));
        TapToggle.IsEnabled = canToggle || widget.Tap == WidgetTap.Toggle;
        TapAction.IsEnabled = Catalog.Actions.Count > 0;
        foreach (var (button, tap) in new[] { (TapNothing, WidgetTap.Nothing), (TapToggle, WidgetTap.Toggle), (TapAction, WidgetTap.RunAction) })
            button.BackgroundColor = widget.Tap == tap ? Chosen : Unchosen;

        TapNote.Text = widget.EntityId is null ? "Choose what it shows first to toggle it."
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

    // ---- Deleting: a widget, action or meeting

    async void OnDelete(object? sender, EventArgs e)
    {
        if (selectedId is not { } id || Part is not null) return;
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
        selectedId = FirstChoice(host.Catalog);
        host.ZoomOnScreen = IsZoom;
        RefreshTree();
        RefreshEditor();
    }
}
