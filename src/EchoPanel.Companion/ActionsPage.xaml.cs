using EchoPanel.Core;
using EchoPanel.Core.HomeAssistant;
using EchoPanel.Core.Pc;
using EchoPanel.Core.Voice;
using EchoPanel.Core.Zoom;
using EchoPanel.UI;

namespace EchoPanel.Companion;

/// <summary>
/// Where what tiles are made from is kept, as a tree: Home Assistant's widgets (one entity, and
/// something to do when tapped) and actions (one service); Zoom's built-in parts, which are only
/// switched on or off, and meetings, a name and a link; and the PC's built-in parts, also switched on or
/// off, and shortcuts, which open something, run a script or press keys. Each is used by any number of
/// tiles in any layout, and every change is saved at once (typing, after a pause) and sent to the Shows
/// it changes. Tiles are added in Layout.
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
    const string HaBranch = "ha", WidgetsBranch = "ha.widgets", ActionsBranch = "ha.actions", PromptsBranch = "ha.prompts", ZoomBranch = "zoom", MeetingsBranch = "zoom.meetings",
        PcBranch = "pc", ShortcutsBranch = "pc.shortcuts", VoiceBranch = "voice";
    static string GroupBranch(PcGroup group) => $"pc.{group}";
    readonly HashSet<string> folded = [];

    readonly CompanionHost host = CompanionHost.Instance;
    readonly IDispatcherTimer saveTimer;
    readonly IDispatcherTimer liveTimer;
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
        // What Zoom or the PC is doing, kept current on screen while one of theirs is open.
        liveTimer = Dispatcher.CreateTimer();
        liveTimer.Interval = TimeSpan.FromSeconds(1);
        liveTimer.Tick += (_, _) => { if (IsLive) { ShowLiveNow(); RefreshPreview(); } };

        host.HomeAssistant.Changed += (_, _) => { RefreshTree(); RefreshEditor(); };
        host.EchoMuse.Changed += (_, _) => Dispatcher.Dispatch(RefreshEditor);
        host.LayoutSaved += (_, _) => { RefreshTree(); RefreshEditor(); };
        selectedId = FirstChoice(host.Catalog);
        RefreshTree();
        RefreshEditor();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        IconChoices.AppsOnPc(Dispatcher);   // so a shortcut that opens an app can say which
        if (Requested is { } id && Catalog.Contains(id)) Reveal(id);
        Requested = null;
        RefreshTree();
        RefreshEditor();
        liveTimer.Start();
        host.LiveOnScreen = IsLive;
        _ = host.HomeAssistant.ReadAgain(); // new entities and services, for choosing what a tile shows or does
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        liveTimer.Stop();
        host.LiveOnScreen = false;
        Flush();
    }

    TileCatalog Catalog => draft ?? host.Catalog;
    WidgetDefinition? Widget => Catalog.FindWidget(selectedId);
    ActionDefinition? Action => Catalog.FindAction(selectedId);
    MeetingDefinition? Meeting => Catalog.FindMeeting(selectedId);
    ZoomPartInfo? Part => ZoomParts.Find(selectedId);
    PcPartInfo? PcInfo => PcParts.Find(selectedId);
    VoicePartInfo? VoiceInfo => VoiceParts.Find(selectedId);
    ShortcutDefinition? Shortcut => Catalog.FindShortcut(selectedId);
    PromptDefinition? Prompt => Catalog.FindPrompt(selectedId);
    HomeAssistantLink Ha => host.HomeAssistant;

    bool IsZoom => Part is not null || Meeting is not null;
    bool IsPc => PcInfo is not null || Shortcut is not null;

    /// <summary>What is open is read live from this PC: a part of Zoom or the PC, a meeting or a shortcut.</summary>
    bool IsLive => IsZoom || IsPc;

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

    /// <summary>A row of the tree: <see cref="Sig"/> is everything it shows, so a row whose signature is unchanged is kept.</summary>
    readonly record struct TreeRow(string Sig, Func<View> Make);

    /// <summary>The signatures of the rows the tree shows now, in order.</summary>
    List<string> shownRows = [];

    void RefreshTree()
    {
        var catalog = Catalog;
        var scrolled = TreeScroll.ScrollY;
        var next = new List<TreeRow>();

        next.Add(Branch(HaBranch, "Home Assistant", "home-assistant", 0));
        if (!folded.Contains(HaBranch))
        {
            var connected = Ha.Status == HomeAssistantLink.State.Connected;
            if (connected && catalog.Widgets.Count == 0 && catalog.Actions.Count == 0)
                next.Add(new TreeRow("pointer", () => Row(1, null, new Label
                {
                    FontSize = 12, TextColor = Theme.TextSecondary, LineBreakMode = LineBreakMode.WordWrap,
                    FormattedText = new FormattedString
                    {
                        Spans =
                        {
                            new Span { Text = "Nothing here yet. " },
                            new Span { Text = "Import from Home Assistant", TextColor = Theme.Teal, FontFamily = "OpenSansSemibold" },
                            new Span { Text = ", or add one with +." },
                        },
                    },
                }, () => _ = Import())));
            next.Add(connected
                ? Adder("Import from Home Assistant", 1, () => _ = Import())
                : new TreeRow("not-connected", () => Row(1, null, new Label
                {
                    Text = "Import from Home Assistant: connect Home Assistant on the Home Assistant page first.",
                    FontSize = 12, TextColor = Theme.TextMuted, LineBreakMode = LineBreakMode.WordWrap,
                }, null)));
            next.Add(Branch(WidgetsBranch, "Widgets", null, 1));
            if (!folded.Contains(WidgetsBranch))
            {
                foreach (var w in catalog.Widgets) next.Add(Leaf(w.Id, w.Name, w.EntityId ?? "Not linked yet", 2));
                next.Add(Adder("+ Widget", 2, AddWidget));
            }
            next.Add(Branch(ActionsBranch, "Actions", null, 1));
            if (!folded.Contains(ActionsBranch))
            {
                foreach (var a in catalog.Actions)
                    next.Add(Leaf(a.Id, a.Name, a.Service is { } s && a.EntityId is { } e ? $"{s} · {e}" : "Not linked yet", 2));
                next.Add(Adder("+ Action", 2, AddAction));
            }
            next.Add(Branch(PromptsBranch, "Prompts", null, 1));
            if (!folded.Contains(PromptsBranch))
            {
                foreach (var p in catalog.Prompts) next.Add(Leaf(p.Id, p.Name, FirstLine(p.Text) ?? "No prompt yet", 2));
                next.Add(Adder("+ Prompt", 2, AddPrompt));
            }
        }

        next.Add(Branch(ZoomBranch, "Zoom", "video", 0));
        if (!folded.Contains(ZoomBranch))
        {
            foreach (var part in ZoomParts.All)
                next.Add(Ticked(part.Id, part.Name, catalog.IsOn(part.Part), 1, on => _ = SwitchZoom(part, on)));
            next.Add(Branch(MeetingsBranch, "Meetings", null, 1));
            if (!folded.Contains(MeetingsBranch))
            {
                foreach (var m in catalog.Meetings)
                    next.Add(Leaf(m.Id, m.Name, ZoomMeeting.Parse(m.Link, out _) is { } link ? $"Joins {link.DisplayId}" : "No link yet", 2));
                next.Add(Adder("+ Meeting", 2, AddMeeting));
            }
        }

        next.Add(Branch(PcBranch, "PC", "monitor", 0));
        if (!folded.Contains(PcBranch))
        {
            foreach (var group in Enum.GetValues<PcGroup>())
            {
                next.Add(Branch(GroupBranch(group), PcParts.GroupName(group), null, 1));
                if (folded.Contains(GroupBranch(group))) continue;
                foreach (var part in PcParts.All.Where(p => p.Group == group))
                    next.Add(Ticked(part.Id, part.Name, catalog.IsOn(part.Part), 2, on => _ = SwitchPc(part, on)));
            }
            next.Add(Branch(ShortcutsBranch, "Shortcuts", null, 1));
            if (!folded.Contains(ShortcutsBranch))
            {
                foreach (var x in catalog.Shortcuts) next.Add(Leaf(x.Id, x.Name, x.Problem() is null ? DoesText(x) : "Not set up", 2));
                next.Add(Adder("+ Shortcut", 2, AddShortcut));
            }
        }

        next.Add(Branch(VoiceBranch, "Voice", "microphone", 0));
        if (!folded.Contains(VoiceBranch))
            foreach (var part in VoiceParts.All)
                next.Add(Ticked(part.Id, part.Name, catalog.IsOn(part.Part), 1, on => _ = SwitchVoice(part, on)));

        Show(next);
        if (scrolled > 0) Dispatcher.Dispatch(() => _ = TreeScroll.ScrollToAsync(0, scrolled, false));
    }

    /// <summary>
    /// Puts <paramref name="next"/> in the tree, making only the rows that changed: with hundreds of widgets,
    /// making every row again took seconds on each click.
    /// </summary>
    void Show(List<TreeRow> next)
    {
        if (next.Count == shownRows.Count && Tree.Children.Count == shownRows.Count)
        {
            for (var i = 0; i < next.Count; i++)
                if (next[i].Sig != shownRows[i]) Tree.Children[i] = next[i].Make();
        }
        else
        {
            var old = Tree.Children.Count == shownRows.Count ? shownRows : [];
            if (old.Count == 0) Tree.Children.Clear();
            var same = 0;
            while (same < next.Count && same < old.Count && next[same].Sig == old[same]) same++;
            var end = 0;
            while (end < next.Count - same && end < old.Count - same && next[^(end + 1)].Sig == old[^(end + 1)]) end++;
            for (var i = old.Count - end - 1; i >= same; i--) Tree.Children.RemoveAt(i);
            for (var i = same; i < next.Count - end; i++) Tree.Children.Insert(i, next[i].Make());
        }
        shownRows = next.Select(r => r.Sig).ToList();
    }

    /// <summary>A prompt's first line, cut to fit under its name in the tree.</summary>
    static string? FirstLine(string? text)
    {
        if (text?.Split('\n')[0].Trim() is not { Length: > 0 } line) return null;
        return line.Length > 40 ? line[..39].TrimEnd() + "…" : line;
    }

    static string DoesText(ShortcutDefinition x) => x.Does switch
    {
        ShortcutKind.Keys => $"Presses {KeyCombo.Parse(x.Target, out _)?.Text ?? x.Target}",
        ShortcutKind.Script => $"Runs {Path.GetFileName(x.Target)}",
        ShortcutKind.Sound => $"Moves {x.App}'s sound",
        ShortcutKind.Type => $"Types {x.Target}",
        _ => $"Opens {IconChoices.Describe(x.Target)}",
    };

    static IconView Glyph(string icon, Color colour, double size = 18) => new()
    {
        Icon = icon, Size = size, Color = colour,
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

    TreeRow Branch(string key, string title, string? icon, int depth)
    {
        var open = !folded.Contains(key);
        return new TreeRow($"branch|{key}|{title}|{depth}|{open}", () => BranchView(key, title, icon, depth, open));
    }

    View BranchView(string key, string title, string? icon, int depth, bool open)
    {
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

    TreeRow Leaf(string id, string name, string detail, int depth)
    {
        var tiles = TileCatalog.TilesUsing(host.Layouts, id);
        var selected = id == selectedId;
        return new TreeRow($"leaf|{id}|{name}|{detail}|{tiles}|{depth}|{selected}", () => Row(depth, null, new VerticalStackLayout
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
        }, () => Select(id), selected: selected));
    }

    /// <summary>A built-in part: its tick switches it on or off; the rest of the row opens it.</summary>
    TreeRow Ticked(string id, string name, bool on, int depth, Action<bool> @switch)
    {
        var tiles = TileCatalog.TilesUsing(host.Layouts, id);
        var selected = id == selectedId;
        return new TreeRow($"ticked|{id}|{name}|{on}|{tiles}|{depth}|{selected}", () => TickedView(id, name, on, depth, @switch, tiles, selected));
    }

    View TickedView(string id, string name, bool on, int depth, Action<bool> @switch, int tiles, bool selected)
    {
        var tick = Glyph(on ? "checkbox-marked" : "checkbox-blank-outline", on ? Theme.Teal : Theme.TextMuted, 20);
        var tickTap = new TapGestureRecognizer();
        tickTap.Tapped += (_, _) => @switch(!on);
        tick.GestureRecognizers.Add(tickTap);
        ToolTipProperties.SetText(tick, on ? $"Switch {name} off" : $"Switch {name} on");
        return Row(depth, tick, new VerticalStackLayout
        {
            Children =
            {
                new Label { Text = name, FontSize = 14, TextColor = on ? Theme.Text : Theme.TextSecondary },
                new Label { Text = on ? TilesText(tiles) : "Off", FontSize = 11, TextColor = Theme.TextMuted },
            },
        }, () => Select(id), selected: selected);
    }

    static TreeRow Adder(string text, int depth, System.Action add) =>
        new($"adder|{text}|{depth}", () => Row(depth, null, new Label { Text = text, FontSize = 13, TextColor = Theme.Teal, VerticalOptions = LayoutOptions.Center }, add));

    static string TilesText(int tiles) => tiles == 0 ? "on no tile" : tiles == 1 ? "on 1 tile" : $"on {tiles} tiles";

    /// <summary>Opens <paramref name="id"/>, unfolding the branches it is in.</summary>
    void Reveal(string id)
    {
        selectedId = id;
        var catalog = Catalog;
        if (catalog.FindWidget(id) is not null) { folded.Remove(HaBranch); folded.Remove(WidgetsBranch); }
        else if (catalog.FindAction(id) is not null) { folded.Remove(HaBranch); folded.Remove(ActionsBranch); }
        else if (catalog.FindPrompt(id) is not null) { folded.Remove(HaBranch); folded.Remove(PromptsBranch); }
        else if (catalog.FindMeeting(id) is not null) { folded.Remove(ZoomBranch); folded.Remove(MeetingsBranch); }
        else if (ZoomParts.Find(id) is not null) folded.Remove(ZoomBranch);
        else if (catalog.FindShortcut(id) is not null) { folded.Remove(PcBranch); folded.Remove(ShortcutsBranch); }
        else if (PcParts.Find(id) is { } pc) { folded.Remove(PcBranch); folded.Remove(GroupBranch(pc.Group)); }
        else if (VoiceParts.Find(id) is not null) folded.Remove(VoiceBranch);
    }

    void Select(string id)
    {
        Flush();
        Reveal(id);
        Status.Text = "";
        TestNote.Text = "";
        EntitySearch.Text = "";
        host.LiveOnScreen = IsLive;
        RefreshTree();
        RefreshEditor();
    }

    void Add(Func<TileCatalog, (TileCatalog, string)> add)
    {
        Flush();
        var (next, id) = add(Catalog);
        Change(next);
        Select(id);
        NameEntry.Focus();
    }

    /// <summary>
    /// Import from Home Assistant: adds the entities ticked as widgets and actions, to the catalog as it is
    /// when Import is pressed (so nothing is added twice), and opens the first one added.
    /// </summary>
    async Task Import()
    {
        Flush();
        if (await ImportPopup.Choose(this, Ha, Catalog) is not { Count: > 0 } chosen) return;
        Flush();
        var before = Catalog;
        var (next, widgets, actions) = HaImport.Apply(before, chosen);
        var summary = HaImport.Summary(widgets, actions);
        if (widgets + actions == 0) { Status.Text = summary + "."; return; }
        Change(next);
        var saved = Status.Text;
        var first = next.Widgets.FirstOrDefault(w => before.FindWidget(w.Id) is null)?.Id ?? next.Actions.First(a => before.FindAction(a.Id) is null).Id;
        Select(first);
        Status.Text = saved.StartsWith("Couldn't", StringComparison.Ordinal) ? $"{summary}, but {saved}" : summary + ".";
    }

    void AddWidget() => Add(c => (c.AddWidget("New widget", out var id), id));
    void AddAction() => Add(c => (c.AddAction("New action", out var id), id));
    void AddMeeting() => Add(c => (c.AddMeeting("New meeting", out var id), id));
    void AddShortcut() => Add(c => (c.AddShortcut("New shortcut", out var id), id));
    void AddPrompt() => Add(c => (c.AddPrompt("New prompt", out var id), id));

    // ---- The editor

    void RefreshEditor()
    {
        var widget = Widget;
        var action = Action;
        var meeting = Meeting;
        var shortcut = Shortcut;
        var prompt = Prompt;
        var zoomPart = Part;
        var pcPart = PcInfo;
        var voicePart = VoiceInfo;
        var ha = widget is not null || action is not null;
        var builtIn = zoomPart is not null || pcPart is not null || voicePart is not null;
        EditorScroll.IsVisible = ha || meeting is not null || shortcut is not null || prompt is not null || builtIn;
        if (!EditorScroll.IsVisible) return;

        KindLine.IsVisible = !builtIn;
        KindLine.Text = widget is not null ? "Home Assistant widget: shows one thing, and can do something when tapped"
            : action is not null ? "Home Assistant action: does one thing"
            : meeting is not null ? "Zoom meeting: tap its tile on the Show to join it on this PC"
            : prompt is not null ? "Prompt: the Show asks first, sends this to your OpenClaw agent through Home Assistant, and shows the answer when the agent sends it back"
            : "PC shortcut: tap its tile on the Show to do it on this PC";
        PartEditor.IsVisible = builtIn;
        NameField.IsVisible = !builtIn;
        MeetingField.IsVisible = meeting is not null;
        ShortcutFields.IsVisible = shortcut is not null;
        PromptFields.IsVisible = prompt is not null;
        LiveTry.IsVisible = IsLive;
        HaFields.IsVisible = ha;
        LooksFields.IsVisible = ha || shortcut is not null || prompt is not null;
        DeleteButton.IsVisible = !builtIn;
        UsedOn.IsVisible = !builtIn;
        EchoMuseFields.IsVisible = voicePart?.Part == VoicePart.Assistant;

        if (!builtIn)
        {
            populating = true;
            var name = widget?.Name ?? action?.Name ?? meeting?.Name ?? shortcut?.Name ?? prompt!.Name;
            if (NameEntry.Text != name && !NameEntry.IsFocused) NameEntry.Text = name;
            populating = false;
            var tiles = TileCatalog.TilesUsing(host.Layouts, selectedId!);
            UsedOn.Text = tiles == 0 ? "Not on any tile yet: add it to a layout in Layout." : tiles == 1 ? "On 1 tile." : $"On {tiles} tiles.";
        }

        if (zoomPart is not null)
            RefreshPart(zoomPart.Id, zoomPart.Name, "Zoom on this PC", Catalog.IsOn(zoomPart.Part), zoomPart.Description,
                zoomPart.Taps ? ZoomTestText(zoomPart.Part) : null);
        if (pcPart is not null)
            RefreshPart(pcPart.Id, pcPart.Name, "This PC", Catalog.IsOn(pcPart.Part), pcPart.Description, pcPart.Taps ? PcTestText(pcPart.Part) : null);
        if (voicePart is not null)
        {
            RefreshPart(voicePart.Id, voicePart.Name, voicePart.NeedsPc ? "The Show's microphone, typed on this PC" : "The Show's microphone",
                Catalog.IsOn(voicePart.Part), voicePart.Description + (voicePart.Part == VoicePart.Dictate ? SpeechNote : ""), null);
            if (voicePart.Part == VoicePart.Assistant) RefreshEchoMuse();
        }
        if (meeting is not null) RefreshMeeting(meeting);
        if (shortcut is not null) RefreshShortcut(shortcut);
        if (prompt is not null) RefreshPrompt(prompt);
        if (ha) RefreshHa(widget, action);
        if (ha || shortcut is not null || prompt is not null)
        {
            RefreshSwatches(widget?.Accent ?? action?.Accent ?? shortcut?.Accent ?? prompt!.Accent);
            ShowIcon(widget?.Icon ?? action?.Icon ?? shortcut?.Icon ?? prompt!.Icon);
        }
        if (IsLive) ShowLiveNow();
        RefreshPreview();
    }

    void RefreshPreview()
    {
        if (selectedId is null) return;
        var catalog = Catalog;
        // A part that is off is drawn as it would be once on.
        if (Part is { } zoomPart && !catalog.IsOn(zoomPart.Part)) catalog = catalog.SwitchZoom(zoomPart.Part, true);
        if (PcInfo is { } pcPart && !catalog.IsOn(pcPart.Part)) catalog = catalog.SwitchPc(pcPart.Part, true);
        if (VoiceInfo is { } voicePart && !catalog.IsOn(voicePart.Part)) catalog = catalog.SwitchVoice(voicePart.Part, true);
        var tile = catalog.Resolve(new TileDefinition { Id = "preview", Label = "", Icon = "", Uses = selectedId }, e => Ha.Entity(e)?.StateText);
        if (tile is null) return;
        if (IsLive)
        {
            var state = new TileState(tile);
#if WINDOWS
            state.Show(Part is { } z ? ZoomReadings.Of(z.Part, host.Zoom.State)
                : Meeting is { } m ? ZoomReadings.Join(m, host.Zoom.State)
                : PcInfo is { } p ? PcReadings.Of(p.Part, host.Pc.State)
                : PcReadings.Of(Shortcut!, host.Pc.State));
#endif
            PreviewTile.BindingContext = state;
            PreviewNote.Text = IsZoom ? "With what Zoom on this PC is doing now, as the Show draws it." : "With what this PC is doing now, as the Show draws it.";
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
        else if (Shortcut is { } x) Change(Catalog.Replace(x with { Name = name }), soon: true);
        else if (Prompt is { } p) Change(Catalog.Replace(p with { Name = name }), soon: true);
    }

    // ---- Prompts

    void RefreshPrompt(PromptDefinition prompt)
    {
        populating = true;
        if (!PromptEntry.IsFocused && PromptEntry.Text != (prompt.Text ?? "")) PromptEntry.Text = prompt.Text ?? "";
        PromptEntry.MaxLength = PromptDefinition.MaxTextLength;
        populating = false;
        PromptNote.Text = host.PromptScriptProblem
            ?? "The agent answers by calling the Home Assistant script echopanel_reply, which the companion adds to Home Assistant for you. "
             + "If the agent can only use what is exposed to Assist, expose that script to it.";
    }

    void OnPromptChanged(object? sender, TextChangedEventArgs e)
    {
        if (populating || Prompt is not { } p) return;
        Change(Catalog.Replace(p with { Text = e.NewTextValue }), soon: true);
    }

    // ---- Built-in parts, of Zoom and of the PC

    static string ZoomTestText(ZoomPart part) => part switch
    {
        ZoomPart.Microphone => "Test: mute or unmute",
        ZoomPart.Camera => "Test: camera on or off",
        ZoomPart.Hand => "Test: raise or lower",
        ZoomPart.Sharing => "Test: share or stop",
        _ => "Test: leave now",
    };

    static string PcTestText(PcPart part) => part switch
    {
        PcPart.PlayPause => "Test: play or pause",
        PcPart.Next => "Test: next track",
        PcPart.Previous => "Test: previous track",
        PcPart.Volume => "Test: mute or unmute",
        PcPart.VolumeUp => "Test: volume up",
        PcPart.VolumeDown => "Test: volume down",
        PcPart.Lock => "Test: lock now",
        PcPart.Sleep => "Test: sleep now",
        PcPart.Restart => "Test: restart now",
        _ => "Test: shut down now",
    };

    void RefreshPart(string id, string name, string where, bool on, string description, string? test)
    {
        PartTitle.Text = name;
        PartSub.Text = $"{where} · {(on ? TilesText(TileCatalog.TilesUsing(host.Layouts, id)) : "off")}";
        PartOnButton.BackgroundColor = on ? Chosen : Unchosen;
        PartOffButton.BackgroundColor = on ? Unchosen : Chosen;
        PartOnNote.Text = on ? "On: can be added as a tile in Layout." : "Off: not offered in Layout.";
        PartDescription.Text = description;
        TestButton.IsVisible = test is not null;
        TestButton.Text = test ?? "";
    }

    void OnPartOn(object? sender, EventArgs e) => SwitchOpen(true);
    void OnPartOff(object? sender, EventArgs e) => SwitchOpen(false);

    void SwitchOpen(bool on)
    {
        if (Part is { } zoomPart) _ = SwitchZoom(zoomPart, on);
        else if (PcInfo is { } pcPart) _ = SwitchPc(pcPart, on);
        else if (VoiceInfo is { } voicePart) _ = SwitchVoice(voicePart, on);
    }

    Task SwitchVoice(VoicePartInfo part, bool on) => Switch(part.Id, part.Name, Catalog.IsOn(part.Part), on, c => c.SwitchVoice(part.Part, on));

    // ---- Voice

    /// <summary>Where Dictate's words come from, said under it.</summary>
    const string SpeechNote = "\n\nThe Show turns speech into words through Home Assistant's Assist pipeline (the preferred one), "
        + "so the Show needs its Home Assistant link.";

    void RefreshEchoMuse()
    {
        var link = host.EchoMuse;
        var shows = host.Server?.Panels.Count(p => !p.NeedsPairing) ?? 0;
        EchoMuseNote.TextColor = link.Problem is null ? Theme.Text : Theme.Coral;
        EchoMuseNote.Text =
            !Catalog.IsOn(VoicePart.Assistant) ? "Switch it on to add the Shows to your EchoMuse controller, through Home Assistant."
            : link.Problem is { } problem ? problem
            : host.HomeAssistant.Status != HomeAssistantLink.State.Connected
                ? "Sign the companion in to Home Assistant first: the Shows join EchoMuse through it, as your Home Assistant user, who must be an administrator."
            : shows == 0 ? "Pair a Show first."
            : link.ShowCount == 0 ? "Adding the Shows to EchoMuse…"
            : $"{(link.ShowCount == 1 ? "1 Show has" : $"{link.ShowCount} Shows have")} joined EchoMuse at {link.Controller}. "
              + "Approve each new one in the EchoMuse dashboard as you would a new Echo Dot, then add it in Home Assistant "
              + "(ESPHome, \"<name> Voice Assistant\") and set its Assistant to Preferred. If your Echos listen on the controller, set the Show's listening to "
              + "\"On this Echo\": it has no wake word, so it listens only when its tile is tapped.";
        EchoMuseAgainButton.IsVisible = Catalog.IsOn(VoicePart.Assistant) && host.HomeAssistant.Status == HomeAssistantLink.State.Connected;
    }

    /// <summary>Fetches every Show's credentials again: for a Show removed from EchoMuse, or one it refuses.</summary>
    async void OnEchoMuseAgain(object? sender, EventArgs e)
    {
        host.EchoMuse.Forget();
        RefreshEchoMuse();
        await host.SyncEchoMuse();
        RefreshEchoMuse();
        Status.Text = host.EchoMuse.Problem ?? $"The Shows joined EchoMuse again, {DateTime.Now:HH:mm:ss}.";
    }

    Task SwitchZoom(ZoomPartInfo part, bool on) => Switch(part.Id, part.Name, Catalog.IsOn(part.Part), on, c => c.SwitchZoom(part.Part, on));
    Task SwitchPc(PcPartInfo part, bool on) => Switch(part.Id, part.Name, Catalog.IsOn(part.Part), on, c => c.SwitchPc(part.Part, on));

    /// <summary>Switches a part on or off. Off takes its tiles off their layouts, once asked.</summary>
    async Task Switch(string id, string name, bool isOn, bool on, Func<TileCatalog, TileCatalog> apply)
    {
        Flush();
        if (isOn == on) return;
        LayoutLibrary? layouts = null;
        if (!on && TileCatalog.TilesUsing(host.Layouts, id) is var tiles and > 0)
        {
            var taken = tiles == 1 ? "Its tile is taken off its layout." : $"Its {tiles} tiles are taken off their layouts.";
            if (!await DisplayAlertAsync("Switch off", $"Switch {name} off? {taken}", "Switch off", "Cancel")) return;
            layouts = TileCatalog.WithoutTilesUsing(host.Layouts, id);
        }
        Status.Text = host.SaveCatalog(apply(Catalog), layouts);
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

    // ---- Shortcuts

    void RefreshShortcut(ShortcutDefinition shortcut)
    {
        foreach (var (button, kind) in new[] { (DoesOpen, ShortcutKind.Open), (DoesScript, ShortcutKind.Script), (DoesKeys, ShortcutKind.Keys), (DoesSound, ShortcutKind.Sound), (DoesType, ShortcutKind.Type) })
            button.BackgroundColor = shortcut.Does == kind ? Chosen : Unchosen;
        TargetEntry.Placeholder = shortcut.Does switch
        {
            ShortcutKind.Type => "The text to type, such as TL;DR",
            ShortcutKind.Sound => "The app, as Task Manager's Details tab names it: Spotify",
            ShortcutKind.Keys => "Keys, such as Win+Shift+S or Ctrl+Alt+T",
            ShortcutKind.Script => "The script's full path, such as C:\\Scripts\\backup.ps1",
            _ => "An app, file, folder or web address: notepad, C:\\Notes\\todo.txt, https://…",
        };
        BrowseButton.IsVisible = shortcut.Does is ShortcutKind.Open or ShortcutKind.Script;
        SoundFields.IsVisible = shortcut.Does == ShortcutKind.Sound;
        if (shortcut.Does == ShortcutKind.Sound) RefreshOutputs(shortcut);
        AppButton.IsVisible = SwitchRow.IsVisible = shortcut.Does == ShortcutKind.Open;
        EnterRow.IsVisible = shortcut.Does == ShortcutKind.Type;
        populating = true;
        if (!TargetEntry.IsFocused && TargetEntry.Text != (shortcut.Target ?? "")) TargetEntry.Text = shortcut.Target ?? "";
        AskBox.IsChecked = shortcut.Ask;
        SwitchBox.IsChecked = shortcut.SwitchTo;
        EnterBox.IsChecked = shortcut.PressEnter;
        populating = false;
        ShowTargetNote(shortcut);
        TestButton.IsVisible = true;
        TestButton.Text = "Test: do it now";
    }

    void ShowTargetNote(ShortcutDefinition shortcut)
    {
        var problem = string.IsNullOrWhiteSpace(shortcut.Target) ? null : shortcut.Problem();
        TargetNote.Text = problem ?? shortcut.Does switch
        {
            ShortcutKind.Keys when KeyCombo.Parse(shortcut.Target, out _) is { } combo =>
                $"Presses {combo.Text} in whatever app is in front on the PC. Windows keeps a few to itself, such as Win+L and Ctrl+Alt+Del: use Lock PC for that.",
            ShortcutKind.Keys => "Modifiers are Ctrl, Alt, Shift and Win; write + as Plus. To type words, use Type text.",
            ShortcutKind.Type => "Types this, exactly as written, into whatever app is in front on the PC. It stays on this PC: the Show only asks the PC to do it.",
            ShortcutKind.Sound => $"Moves {shortcut.App}'s sound between the two outputs below, as Windows' Volume mixer does; everything else stays where it is. {shortcut.App} has to be open.",
            ShortcutKind.Script => "PowerShell runs a .ps1, hidden; anything else opens as Windows would open it. Anyone with a paired Show can start it, so it asks first unless you untick that.",
            _ when PcApps.IdOf(shortcut.Target) is not null && IconChoices.AppName(shortcut.Target) is { } app =>
                $"Opens {app} as Start does. It stays on this PC: the Show only asks the PC to do it.",
            _ => "Opens as Windows would on a double-click. It stays on this PC: the Show only asks the PC to do it.",
        };
        TargetNote.TextColor = problem is null ? Theme.TextSecondary : Theme.Coral;
    }

    void OnDoesOpen(object? sender, EventArgs e) => SetDoes(ShortcutKind.Open);
    void OnDoesScript(object? sender, EventArgs e) => SetDoes(ShortcutKind.Script);
    void OnDoesKeys(object? sender, EventArgs e) => SetDoes(ShortcutKind.Keys);
    void OnDoesSound(object? sender, EventArgs e) => SetDoes(ShortcutKind.Sound);
    void OnDoesType(object? sender, EventArgs e) => SetDoes(ShortcutKind.Type);

    void SetDoes(ShortcutKind does)
    {
        if (Shortcut is not { } x || x.Does == does) return;
        // A script asks first unless told otherwise: anyone with a paired Show could start it.
        // The keys typed so far carry over to text to type, and back: "TL;DR" entered as keys is meant as text.
        var keep = does is ShortcutKind.Type or ShortcutKind.Keys && x.Does is ShortcutKind.Type or ShortcutKind.Keys;
        var next = x with
        {
            Does = does, Target = keep ? x.Target : null, Ask = does == ShortcutKind.Script || x.Ask, Output = null, OtherOutput = null, PressEnter = false,
        };
        if (x.Icon is "rocket-launch" or "open-in-new" or "script-text-play-outline" or "keyboard" or "speaker-wireless" or "form-textbox")
            next = next with
            {
                Icon = does switch
                {
                    ShortcutKind.Keys => "keyboard", ShortcutKind.Script => "script-text-play-outline", ShortcutKind.Sound => "speaker-wireless",
                    ShortcutKind.Type => "form-textbox", _ => "rocket-launch",
                },
            };
        if (does == ShortcutKind.Sound) next = SoundDefaults(next);
        TargetEntry.Text = next.Target ?? "";
        Change(Catalog.Replace(next));
        RefreshEditor();
    }

    /// <summary>
    /// A new sound shortcut starts as Spotify, sent to an Echo Show when Windows has one (a Show that is a
    /// Bluetooth speaker), and back to whatever plays everything else now.
    /// </summary>
    static ShortcutDefinition SoundDefaults(ShortcutDefinition x)
    {
#if WINDOWS
        var outputs = Platforms.Windows.SoundRouting.Outputs();
        var others = Platforms.Windows.SoundRouting.DefaultOutput() is { } id ? outputs.FirstOrDefault(o => o.Id == id) : null;
        var show = outputs.FirstOrDefault(o => o.Name.Contains("Echo", StringComparison.OrdinalIgnoreCase) && o.Id != others?.Id)
            ?? outputs.FirstOrDefault(o => o.Id != others?.Id);
        x = x with { Target = "Spotify", Output = show, OtherOutput = others ?? outputs.FirstOrDefault(o => o.Id != show?.Id) };
#endif
        return x.Name.StartsWith("New ", StringComparison.Ordinal) ? x with { Name = "Spotify output" } : x;
    }

    /// <summary>The outputs Windows has now, and the shortcut's own when they aren't there (a speaker that's off).</summary>
    List<SoundOutput> outputChoices = [];

    void RefreshOutputs(ShortcutDefinition shortcut)
    {
#if WINDOWS
        var live = Platforms.Windows.SoundRouting.Outputs();
        outputChoices = [.. live];
        foreach (var saved in new[] { shortcut.Output, shortcut.OtherOutput })
            if (saved is not null && outputChoices.All(o => o.Id != saved.Id)) outputChoices.Add(saved);
        var names = outputChoices.Select(o => live.Any(l => l.Id == o.Id) ? o.Name : $"{o.Name} (not connected)").ToList();
        populating = true;
        OutputPicker.ItemsSource = names;
        OtherOutputPicker.ItemsSource = names.ToList();
        OutputPicker.SelectedIndex = outputChoices.FindIndex(o => o.Id == shortcut.Output?.Id);
        OtherOutputPicker.SelectedIndex = outputChoices.FindIndex(o => o.Id == shortcut.OtherOutput?.Id);
        populating = false;
#endif
    }

    void OnOutputPicked(object? sender, EventArgs e) => PickOutput(OutputPicker.SelectedIndex, other: false);
    void OnOtherOutputPicked(object? sender, EventArgs e) => PickOutput(OtherOutputPicker.SelectedIndex, other: true);

    void PickOutput(int index, bool other)
    {
        if (populating || Shortcut is not { } x || index < 0 || index >= outputChoices.Count) return;
        var output = outputChoices[index];
        // Kept with the name Windows gives it now, so the Show can name it while the PC can't see it.
        Change(Catalog.Replace(other ? x with { OtherOutput = output } : x with { Output = output }));
        RefreshEditor();
    }

    void OnTargetChanged(object? sender, TextChangedEventArgs e)
    {
        if (populating || Shortcut is not { } x) return;
        // Text to type is kept as written, spaces and all; anything else is trimmed.
        var next = x with
        {
            Target = string.IsNullOrWhiteSpace(e.NewTextValue) ? null : x.Does == ShortcutKind.Type ? e.NewTextValue : e.NewTextValue.Trim(),
        };
        ShowTargetNote(next);
        Change(Catalog.Replace(next), soon: true);
    }

    async void OnBrowse(object? sender, EventArgs e)
    {
        if (Shortcut is not { } x) return;
        var picked = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = x.Does == ShortcutKind.Script ? "Choose a script" : "Choose what to open" });
        if (picked?.FullPath is not { } path || Shortcut is not { } now) return;
        var named = now.Name.StartsWith("New ", StringComparison.Ordinal) ? Path.GetFileNameWithoutExtension(path) : now.Name;
        Change(Catalog.Replace(now with { Target = path, Name = named }));
        populating = true;
        TargetEntry.Text = path;
        populating = false;
        RefreshEditor();
    }

    /// <summary>
    /// One of the apps Start lists becomes what the shortcut opens: named after it while the shortcut
    /// still has its first name, given its icon while it still has a default one, and switching to it
    /// when it is already open.
    /// </summary>
    async void OnChooseApp(object? sender, EventArgs e)
    {
        if (Shortcut is not { } x || await AppPopup.Choose(this, $"An app for “{x.Name}” to open") is not { } app || Shortcut is not { } now) return;
        var named = now.Name.StartsWith("New ", StringComparison.Ordinal) ? app.Name : now.Name;
        var icon = now.Icon is "rocket-launch" or "open-in-new" ? IconChoices.Keep(app.Icon) : now.Icon;
        Change(Catalog.Replace(now with { Target = app.Target, Name = named, Icon = icon, SwitchTo = true }));
        populating = true;
        TargetEntry.Text = app.Target;
        populating = false;
        RefreshEditor();
    }

    void OnSwitchChanged(object? sender, CheckedChangedEventArgs e)
    {
        if (populating || Shortcut is not { } x || x.SwitchTo == e.Value) return;
        Change(Catalog.Replace(x with { SwitchTo = e.Value }));
    }

    void OnAskChanged(object? sender, CheckedChangedEventArgs e)
    {
        if (populating || Shortcut is not { } x || x.Ask == e.Value) return;
        Change(Catalog.Replace(x with { Ask = e.Value }));
    }

    void OnEnterChanged(object? sender, CheckedChangedEventArgs e)
    {
        if (populating || Shortcut is not { } x || x.PressEnter == e.Value) return;
        Change(Catalog.Replace(x with { PressEnter = e.Value }));
    }

    // ---- What Zoom or the PC is doing, and trying it here

    void ShowLiveNow()
    {
#if WINDOWS
        DiagnosticsButton.IsVisible = IsZoom;
        if (IsZoom)
        {
            var z = host.Zoom.State;
            static string Of(bool? value, string yes, string no) => value is { } v ? v ? yes : no : $"{no}?";
            LiveNow.Text = !z.Running ? "Zoom now: not running."
                : !z.InMeeting ? "Zoom now: running, not in a meeting."
                : $"Zoom now: in {(z.Meeting is { } name ? $"“{name}”" : "a meeting")} · {Of(z.Muted is { } m ? !m : null, "mic live", "muted")} · " +
                  $"{Of(z.VideoOn, "camera on", "camera off")} · {Of(z.HandRaised, "hand raised", "hand down")} · {Of(z.Sharing, "sharing", "not sharing")}";
            return;
        }
        var pc = host.Pc.State;
        var parts = new List<string>
        {
            pc.Playing is null ? "nothing playing" : $"{(pc.Playing.Value ? "playing" : "paused")}{(pc.Track is { } t ? $" “{t}”" : "")}",
            pc.Muted == true ? "muted" : pc.Volume is { } v ? $"volume {v}%" : "volume ?",
            pc.Cpu is { } cpu ? $"CPU {cpu}%" : "CPU ?",
            pc.Memory is { } mem ? $"memory {mem}%" : "memory ?",
            pc.Locked == true ? "locked" : pc.Idle is { } idle && idle >= PcReadings.IdleAfter ? $"idle {PcReadings.Duration(idle)}" : "in use",
        };
        if (pc.Locked != true && pc.App is { } app) parts.Add($"in front: {app}");
        LiveNow.Text = $"PC now: {string.Join(" · ", parts)}";
#else
        LiveNow.Text = "Zoom and the PC are worked from the companion on Windows.";
        DiagnosticsButton.IsVisible = false;
#endif
    }

    async void OnTest(object? sender, EventArgs e)
    {
        if (selectedId is not { } id) return;
        Flush();
        // What the Show asks before doing, this asks too; and before locking the PC this is on.
        string? question = null;
        if (Part is { Part: ZoomPart.Leave })
        {
#if WINDOWS
            var meeting = host.Zoom.State.Meeting;
#else
            string? meeting = null;
#endif
            question = meeting is null ? "Leave the meeting?" : $"Leave {meeting}?";
        }
        else if (PcInfo is { } pc && (pc.Confirm is not null || pc.Part == PcPart.Lock)) question = pc.Confirm ?? "Lock the PC now?";
        else if (Shortcut is { Ask: true } x) question = $"{x.Name}?";
        if (question is not null && !await DisplayAlertAsync("Test", question, question.StartsWith("Leave", StringComparison.Ordinal) ? "Yes, leave" : "Yes", "No"))
            return;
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

    // ---- Looks: a Home Assistant widget or action, or a shortcut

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
                else if (Shortcut is { } x) Change(Catalog.Replace(x with { Accent = name }));
                else if (Prompt is { } p) Change(Catalog.Replace(p with { Accent = name }));
                RefreshSwatches(name);
            };
            swatch.GestureRecognizers.Add(tap);
            AccentSwatches.Children.Add(swatch);
        }
    }

    void ShowIcon(string icon)
    {
        IconGlyph.Icon = icon;
        IconCaption.Text = IconChoices.NameOf(icon);
    }

    async void OnChooseIcon(object? sender, TappedEventArgs e)
    {
        var current = Widget?.Icon ?? Action?.Icon ?? Shortcut?.Icon ?? Prompt?.Icon;
        var name = Widget?.Name ?? Action?.Name ?? Shortcut?.Name ?? Prompt?.Name;
        if (current is null || await IconPopup.Choose(this, $"The icon for “{name}”", current) is not { Icon: { } icon }) return;
        if (Widget is { } w) Change(Catalog.Replace(w with { Icon = icon }));
        else if (Action is { } a) Change(Catalog.Replace(a with { Icon = icon }));
        else if (Shortcut is { } x) Change(Catalog.Replace(x with { Icon = icon }));
        else if (Prompt is { } p) Change(Catalog.Replace(p with { Icon = icon }));
        ShowIcon(icon);
    }

    // ---- Deleting: a widget, action, meeting or shortcut

    async void OnDelete(object? sender, EventArgs e)
    {
        if (selectedId is not { } id || Part is not null || PcInfo is not null) return;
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
        host.LiveOnScreen = IsLive;
        RefreshTree();
        RefreshEditor();
    }
}
