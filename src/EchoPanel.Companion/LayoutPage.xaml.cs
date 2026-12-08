using EchoPanel.Core;
using EchoPanel.UI;

namespace EchoPanel.Companion;

/// <summary>
/// The layout designer, working on one of the companion's layouts at a time (<see cref="LayoutLibrary"/>).
/// The layout is held as immutable records and every edit replaces it
/// (<see cref="LayoutEdits"/>); the preview is the panel's own views, rebuilt when the shape of the
/// layout changes and updated in place when only a tile's text, icon or colour does. Every change
/// is saved to the layout file shortly after it is made, and sent to the paired panels (<see cref="CompanionHost"/>).
/// </summary>
public partial class LayoutPage : ContentPage
{
    static readonly string[] StyleNames = ["Home: clock and 6 tiles", "Grid: title and 8 tiles"];
    static readonly PageStyle[] Styles = [PageStyle.Home, PageStyle.Grid];
    static readonly string[] KindNames = ["Toggle: on or off", "Action: runs something", "Sensor: shows a reading"];
    static readonly TileKind[] Kinds = [TileKind.Toggle, TileKind.Action, TileKind.Sensor];

    /// <summary>Shown in the icon picker before anything is typed.</summary>
    static readonly string[] CommonIcons =
    [
        "lightbulb", "lightbulb-group", "lamp", "floor-lamp", "ceiling-light", "led-strip-variant", "desk-lamp", "string-lights",
        "television", "speaker", "music", "play-pause", "skip-next", "volume-high", "cast", "remote-tv",
        "thermometer", "radiator", "fan", "air-conditioner", "water-percent", "snowflake", "fire", "weather-partly-cloudy",
        "lock", "door", "garage", "cctv", "bell", "shield-home", "motion-sensor", "window-shutter",
        "power", "power-plug", "monitor", "laptop", "desktop-tower", "gamepad-variant", "printer", "console",
        "home", "sofa", "bed", "silverware-fork-knife", "washing-machine", "robot-vacuum", "fridge", "coffee",
        "weather-night", "white-balance-sunny", "movie-open", "book-open-variant", "car", "flower", "dog", "gesture-tap",
    ];

    /// <summary>The layout to open when the page next appears, set by Home.</summary>
    public static string? Requested { get; set; }

    readonly CompanionHost host = CompanionHost.Instance;
    readonly IDispatcherTimer saveTimer;

    string layoutId;
    PanelLayout layout;
    int pageIndex;
    string? tileId;

    bool populating;   // the editors are being filled in: their change events are not edits
    bool rebuilding;   // the carousel is being rebuilt: its position changes are not swipes
    bool unsaved;

    public LayoutPage()
    {
        InitializeComponent();

        saveTimer = Dispatcher.CreateTimer();
        saveTimer.Interval = TimeSpan.FromMilliseconds(400);
        saveTimer.IsRepeating = false;
        saveTimer.Tick += (_, _) => Save();

        PageStylePicker.ItemsSource = StyleNames;
        TileKindPicker.ItemsSource = KindNames;

        Preview.ReturnHomeAfter = null; // the designer stays on the page being worked on
        Preview.EditMode = true;
        Preview.TileSelected += (_, tile) => SelectTile(tile.Id);
        Preview.PageShown += (_, index) =>
        {
            if (!rebuilding && index != pageIndex) SelectPage(index, scroll: false);
        };

        layoutId = host.Layouts.DefaultId;
        layout = host.Layouts.Default.Layout;
        Status.Text = host.LinkProblem ?? host.LoadMessage;
        host.PanelsChanged += (_, _) => RefreshLayoutBar();
        RefreshLayoutBar();
        RebuildPreview();
        RefreshPages();
        RefreshTileEditor();
        ShowIcons("");
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (Requested is not { } id) return;
        Requested = null;
        if (id != layoutId && host.Layouts.Find(id) is not null) SwitchTo(id);
    }

    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        // Typing that hasn't reached the debounce yet is saved when the window goes.
        if (Window is { } window) window.Destroying += (_, _) => { if (unsaved) Save(); };
    }

    PageDefinition Page => layout.Pages[pageIndex];
    TileDefinition? Tile => tileId is null ? null : Page.Tiles.FirstOrDefault(t => t.Id == tileId);
    PageState? PreviewPage => Preview.Pages is { } pages && pageIndex < pages.Count ? pages[pageIndex] : null;
    TileState? PreviewTile => PreviewPage?.Tiles.FirstOrDefault(t => t.Id == tileId);

    // ---- Loading and saving

    void Save()
    {
        saveTimer.Stop();
        if (host.Layouts.Replace(layoutId, layout) is { } layouts) Status.Text = host.Save(layouts, layoutId);
        unsaved = false;
    }

    // ---- Layouts

    void RefreshLayoutBar()
    {
        var layouts = host.Layouts;
        populating = true;
        LayoutPicker.ItemsSource = layouts.Layouts.Select(l => l.Id == layouts.DefaultId ? $"{l.Name} (default)" : l.Name).ToList();
        LayoutPicker.SelectedIndex = layouts.Layouts.ToList().FindIndex(l => l.Id == layoutId);
        populating = false;

        var users = host.ShowsUsing(layoutId).Select(p => p.Name).ToList();
        UsedBy.Text = users.Count == 0 ? "No Show uses it" : $"Used by {string.Join(", ", users)}";
        MakeDefaultButton.IsEnabled = layoutId != layouts.DefaultId;
        DeleteLayoutButton.IsEnabled = layouts.Layouts.Count > 1;
    }

    void Flush()
    {
        if (unsaved) Save();
    }

    /// <summary>Opens another layout, saving any typing on this one first.</summary>
    void SwitchTo(string id)
    {
        Flush();
        layoutId = id;
        layout = host.Layouts.For(id).Layout;
        pageIndex = 0;
        tileId = null;
        RefreshLayoutBar();
        RebuildPreview();
        RefreshPages();
        RefreshTileEditor();
    }

    void OnLayoutPicked(object? sender, EventArgs e)
    {
        if (populating || LayoutPicker.SelectedIndex < 0) return;
        var id = host.Layouts.Layouts[LayoutPicker.SelectedIndex].Id;
        if (id != layoutId) SwitchTo(id);
    }

    /// <summary>
    /// Saves a change to the set of layouts and opens <paramref name="open"/>. Callers save any typing
    /// (<see cref="Flush"/>) before working the change out, or the change would undo it.
    /// </summary>
    void SaveLayouts(LayoutLibrary? layouts, string? open = null, string? refusal = null)
    {
        if (layouts is null)
        {
            if (refusal is not null) Status.Text = refusal;
            return;
        }
        Status.Text = host.Save(layouts);
        if (open is not null && open != layoutId) SwitchTo(open);
        else RefreshLayoutBar();
    }

    async void OnNewLayout(object? sender, EventArgs e)
    {
        var name = await DisplayPromptAsync("New layout", "What is it called?", "Create", "Cancel",
            initialValue: "New layout", maxLength: LayoutLibrary.MaxNameLength);
        if (name is null) return;
        var blank = new PanelLayout { Pages = [new PageDefinition { Id = LayoutRules.NewId("page", []), Title = "Home", Style = PageStyle.Home }] };
        Flush();
        SaveLayouts(host.Layouts.Add(name, blank, out var id), open: id);
    }

    void OnDuplicateLayout(object? sender, EventArgs e)
    {
        Flush();
        SaveLayouts(host.Layouts.Duplicate(layoutId, out var id), open: id);
    }

    async void OnRenameLayout(object? sender, EventArgs e)
    {
        var current = host.Layouts.For(layoutId).Name;
        var name = await DisplayPromptAsync("Rename layout", $"What should “{current}” be called?", "Rename", "Cancel",
            initialValue: current, maxLength: LayoutLibrary.MaxNameLength);
        if (name is null || name.Trim() == current) return;
        Flush();
        SaveLayouts(host.Layouts.Rename(layoutId, name), refusal: string.IsNullOrWhiteSpace(name)
            ? "A layout needs a name."
            : $"Another layout is already called “{name.Trim()}”.");
    }

    void OnMakeDefault(object? sender, EventArgs e)
    {
        Flush();
        SaveLayouts(host.Layouts.MakeDefault(layoutId));
    }

    async void OnDeleteLayout(object? sender, EventArgs e)
    {
        var layouts = host.Layouts;
        if (layouts.Delete(layoutId) is not { } left) return;
        var name = layouts.For(layoutId).Name;
        var users = host.ShowsUsing(layoutId).Select(p => p.Name).ToList();
        var moveTo = left.Default.Name;
        var who = users.Count == 0 ? "No Show uses it." : $"{string.Join(", ", users)} will move to “{moveTo}”.";
        if (!await DisplayAlertAsync("Delete layout", $"Delete “{name}”? {who} This can't be undone.", "Delete", "Cancel")) return;
        unsaved = false; // typing on a layout being deleted goes with it
        saveTimer.Stop();
        SaveLayouts(host.Layouts.Delete(layoutId), open: left.DefaultId);
    }

    /// <summary>Takes an edit. Null means the edit would break a rule, and <paramref name="refusal"/> says which.</summary>
    bool Apply(PanelLayout? next, string? refusal = null, bool soon = false)
    {
        if (next is null)
        {
            if (refusal is not null) Status.Text = refusal;
            return false;
        }
        layout = next;
        unsaved = true;
        if (soon) { saveTimer.Stop(); saveTimer.Start(); } // typing: wait for a pause
        else Save();
        return true;
    }

    // ---- Preview

    IReadOnlySet<string> LitTiles() => ShowOn.IsChecked ? layout.Ids().ToHashSet() : new HashSet<string>();

    void RebuildPreview()
    {
        rebuilding = true;
        Preview.Pages = PageState.From(layout, LitTiles());
        Preview.ShowPage(pageIndex, animate: false);
        if (PreviewTile is { } tile) tile.IsSelected = true;
        // The carousel settles after the call returns; until then its position reports aren't swipes.
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(900), () => rebuilding = false);
    }

    void OnShowOnChanged(object? sender, CheckedChangedEventArgs e)
    {
        foreach (var tile in Preview.Pages?.SelectMany(p => p.Tiles) ?? [])
            tile.IsOn = e.Value;
    }

    // ---- Pages

    void RefreshPages()
    {
        PageList.Children.Clear();
        for (var i = 0; i < layout.Pages.Count; i++)
        {
            var page = layout.Pages[i];
            var index = i;
            var selected = i == pageIndex;
            var row = new Border
            {
                StrokeThickness = 0,
                Padding = new Thickness(10, 6),
                BackgroundColor = selected ? Color.FromArgb("#2C3540") : Colors.Transparent,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 },
                Content = new VerticalStackLayout
                {
                    Children =
                    {
                        new Label { Text = page.Title, FontSize = 14, TextColor = Theme.Text, LineBreakMode = LineBreakMode.TailTruncation },
                        new Label
                        {
                            Text = $"{page.Style} · {page.Tiles.Count} of {LayoutRules.Capacity(page.Style)} tiles",
                            FontSize = 11, TextColor = Theme.TextMuted,
                        },
                    },
                },
            };
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => SelectPage(index, scroll: true);
            row.GestureRecognizers.Add(tap);
            PageList.Children.Add(row);
        }

        populating = true;
        PageTitle.Text = Page.Title;
        PageStylePicker.SelectedIndex = Array.IndexOf(Styles, Page.Style);
        populating = false;

        DeletePageButton.IsEnabled = layout.Pages.Count > 1;
        PageUpButton.IsEnabled = layout.MovePage(pageIndex, -1) is not null;
        PageDownButton.IsEnabled = layout.MovePage(pageIndex, 1) is not null;
        AddTileButton.IsEnabled = Page.Tiles.Count < LayoutRules.Capacity(Page.Style);
    }

    void SelectPage(int index, bool scroll)
    {
        pageIndex = Math.Clamp(index, 0, layout.Pages.Count - 1);
        SelectTile(null);
        RefreshPages();
        if (scroll)
        {
            rebuilding = true;
            Preview.ShowPage(pageIndex, animate: true);
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(500), () => rebuilding = false);
        }
    }

    void OnAddPage(object? sender, EventArgs e)
    {
        var next = layout.AddPage(pageIndex);
        var added = next.Pages.Select((p, i) => (p, i)).First(x => layout.Pages.All(old => old.Id != x.p.Id)).i;
        Apply(next);
        pageIndex = added;
        tileId = null;
        RebuildPreview();
        RefreshPages();
        RefreshTileEditor();
        PageTitle.Focus();
    }

    async void OnDeletePage(object? sender, EventArgs e)
    {
        var page = Page;
        if (page.Tiles.Count > 0 &&
            !await DisplayAlertAsync("Delete page", $"Delete “{page.Title}” and {(page.Tiles.Count == 1 ? "its tile" : $"its {page.Tiles.Count} tiles")}? This can't be undone.", "Delete", "Cancel"))
            return;
        if (!Apply(layout.DeletePage(pageIndex), "A panel needs at least one page.")) return;
        pageIndex = Math.Min(pageIndex, layout.Pages.Count - 1);
        tileId = null;
        RebuildPreview();
        RefreshPages();
        RefreshTileEditor();
    }

    void OnPageUp(object? sender, EventArgs e) => MovePage(-1);
    void OnPageDown(object? sender, EventArgs e) => MovePage(1);

    void MovePage(int by)
    {
        if (!Apply(layout.MovePage(pageIndex, by), "The home page stays first.")) return;
        pageIndex += by;
        RebuildPreview();
        RefreshPages();
    }

    void OnPageTitleChanged(object? sender, TextChangedEventArgs e)
    {
        if (populating) return;
        var title = e.NewTextValue ?? "";
        if (!Apply(layout.UpdatePage(pageIndex, p => p with { Title = title }), soon: true)) return;
        if (PreviewPage is { } page) page.Definition = Page;
        if (PageList.Children.ElementAtOrDefault(pageIndex) is Border { Content: VerticalStackLayout { Children: [Label name, ..] } })
            name.Text = title;
    }

    void OnPageStyleChanged(object? sender, EventArgs e)
    {
        if (populating || PageStylePicker.SelectedIndex < 0) return;
        var style = Styles[PageStylePicker.SelectedIndex];
        if (style == Page.Style) return;

        var refusal = style == PageStyle.Home && !LayoutRules.MayBeHome(pageIndex)
            ? "Only the first page can be a home page."
            : $"A {style.ToString().ToLowerInvariant()} page shows {LayoutRules.Capacity(style)} tiles; delete {Page.Tiles.Count - LayoutRules.Capacity(style)} first.";
        if (!Apply(layout.UpdatePage(pageIndex, p => p with { Style = style }), refusal))
        {
            populating = true;
            PageStylePicker.SelectedIndex = Array.IndexOf(Styles, Page.Style);
            populating = false;
            return;
        }
        RebuildPreview();
        RefreshPages();
    }

    // ---- Tiles

    void SelectTile(string? id)
    {
        if (PreviewTile is { } old) old.IsSelected = false;
        tileId = id;
        if (PreviewTile is { } now) now.IsSelected = true;
        RefreshTileEditor();
    }

    void RefreshTileEditor()
    {
        var tile = Tile;
        TileEditor.IsVisible = tile is not null;
        NoTile.IsVisible = tile is null;
        var index = tile is null ? -1 : Page.Tiles.ToList().IndexOf(tile);
        TileEarlierButton.IsEnabled = index > 0;
        TileLaterButton.IsEnabled = index >= 0 && index < Page.Tiles.Count - 1;
        DeleteTileButton.IsEnabled = tile is not null;
        if (tile is null) return;

        populating = true;
        TileLabel.Text = tile.Label;
        TileKindPicker.SelectedIndex = Array.IndexOf(Kinds, tile.Kind);
        TileOnText.Text = tile.OnText ?? "";
        TileOffText.Text = tile.OffText ?? "";
        populating = false;
        RefreshKindFields(tile.Kind);
        RefreshSwatches(tile.Accent);
        IconCaption.Text = $"Icon: {tile.Icon}";
    }

    void RefreshKindFields(TileKind kind)
    {
        // A sensor shows its reading all the time; there is no off line to write.
        OnTextCaption.Text = kind == TileKind.Sensor ? "Reading" : "On text";
        TileOnText.Placeholder = kind == TileKind.Sensor ? "e.g. 21°" : "On";
        OffTextField.IsVisible = kind != TileKind.Sensor;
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
            tap.Tapped += (_, _) => EditTile(t => t with { Accent = name }, then: () => RefreshSwatches(name));
            swatch.GestureRecognizers.Add(tap);
            AccentSwatches.Children.Add(swatch);
        }
    }

    /// <summary>An edit to the selected tile that leaves the layout's shape alone, so the preview updates in place.</summary>
    void EditTile(Func<TileDefinition, TileDefinition> change, Action? then = null, bool soon = false)
    {
        if (populating || tileId is null) return;
        if (!Apply(layout.UpdateTile(pageIndex, tileId, change), soon: soon)) return;
        if (PreviewTile is { } preview) preview.Definition = Tile!;
        then?.Invoke();
    }

    void OnTileLabelChanged(object? sender, TextChangedEventArgs e) =>
        EditTile(t => t with { Label = e.NewTextValue ?? "" }, soon: true);

    void OnTileOnTextChanged(object? sender, TextChangedEventArgs e) =>
        EditTile(t => t with { OnText = NullIfBlank(e.NewTextValue) }, soon: true);

    void OnTileOffTextChanged(object? sender, TextChangedEventArgs e) =>
        EditTile(t => t with { OffText = NullIfBlank(e.NewTextValue) }, soon: true);

    void OnTileKindChanged(object? sender, EventArgs e)
    {
        if (TileKindPicker.SelectedIndex < 0) return;
        var kind = Kinds[TileKindPicker.SelectedIndex];
        EditTile(t => t with { Kind = kind }, then: () => RefreshKindFields(kind));
    }

    static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    void OnAddTile(object? sender, EventArgs e)
    {
        var refusal = $"This page is full: a {Page.Style.ToString().ToLowerInvariant()} page shows {LayoutRules.Capacity(Page.Style)} tiles.";
        if (!Apply(layout.AddTile(pageIndex, out var id), refusal)) return;
        tileId = id;
        RebuildPreview();
        RefreshPages();
        RefreshTileEditor();
        TileLabel.Focus();
    }

    void OnDeleteTile(object? sender, EventArgs e)
    {
        if (tileId is null) return;
        Apply(layout.DeleteTile(pageIndex, tileId));
        tileId = null;
        RebuildPreview();
        RefreshPages();
        RefreshTileEditor();
    }

    void OnTileEarlier(object? sender, EventArgs e) => MoveTile(-1);
    void OnTileLater(object? sender, EventArgs e) => MoveTile(1);

    void MoveTile(int by)
    {
        if (tileId is null || !Apply(layout.MoveTile(pageIndex, tileId, by))) return;
        RebuildPreview();
        RefreshTileEditor();
    }

    // ---- Icons

    void OnIconSearchChanged(object? sender, TextChangedEventArgs e) => ShowIcons(e.NewTextValue ?? "");

    void ShowIcons(string query)
    {
        var words = query.Trim().ToLowerInvariant().Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries);
        IReadOnlyList<string> found = words.Length == 0
            ? CommonIcons
            : Mdi.Names
                .Where(n => words.All(n.Contains))
                .OrderBy(n => n.StartsWith(words[0], StringComparison.Ordinal) ? 0 : 1)
                .ThenBy(n => n.Length)
                .Take(160)
                .ToList();
        populating = true;
        IconResults.SelectedItem = null;
        IconResults.ItemsSource = found;
        populating = false;
    }

    void OnIconPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (populating || e.CurrentSelection.FirstOrDefault() is not string icon) return;
        EditTile(t => t with { Icon = icon }, then: () => IconCaption.Text = $"Icon: {icon}");
        populating = true;
        IconResults.SelectedItem = null;
        populating = false;
    }
}
