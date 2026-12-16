using EchoPanel.Core;
using EchoPanel.Core.Pc;
using EchoPanel.Core.Voice;
using EchoPanel.Core.Weather;
using EchoPanel.Core.Zoom;
using EchoPanel.UI;
using EchoPanel.UI.Views;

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
    static readonly string[] HomeStyleNames = ["Home: clock and 6 tiles", "Grid: title and 8 tiles"];
    /// <summary>For any page but the first: home-style there is a tab of the home page (<see cref="HomeTabs"/>).</summary>
    static readonly string[] TabStyleNames = ["Tab: 6 more tiles by the home clock", "Grid: title and 8 tiles"];
    static readonly PageStyle[] Styles = [PageStyle.Home, PageStyle.Grid];
    /// <summary>The layout to open when the page next appears, set by Home.</summary>
    public static string? Requested { get; set; }

    readonly CompanionHost host = CompanionHost.Instance;
    readonly IDispatcherTimer saveTimer;
    readonly IDispatcherTimer pcTimer;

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
        // Zoom tiles show what Zoom is doing now, as the Show draws them, while the designer is open.
        pcTimer = Dispatcher.CreateTimer();
        pcTimer.Interval = TimeSpan.FromSeconds(1);
        pcTimer.Tick += (_, _) => ShowPcReadings();

        PageStylePicker.ItemsSource = HomeStyleNames;

        Preview.ReturnHomeAfter = null; // the designer stays on the page being worked on
        Preview.EditMode = true;
        Preview.TileSelected += (_, tile) => SelectTile(tile.Id);
        Preview.TileDropped += (_, drop) => OnTileDropped(drop);
        Preview.CellDropped += (_, drop) => OnCellDropped(drop);
        Preview.PageShown += (_, index) =>
        {
            if (!rebuilding && !Preview.IsMoving && index != pageIndex) SelectPage(index, scroll: false);
        };

        layoutId = host.Layouts.DefaultId;
        layout = host.Layouts.Default.Layout;
        Status.Text = host.LinkProblem ?? host.LoadMessage;
        SettleTabs();
        host.PanelsChanged += (_, _) => RefreshLayoutBar();
        host.CatalogSaved += (_, _) => OnCatalogSaved();
        host.HomeAssistant.Changed += (_, _) => RefreshPreviewTiles();
        RefreshLayoutBar();
        RebuildPreview();
        RefreshPages();
        RefreshTileEditor();
        RefreshPalette();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        pcTimer.Stop();
        StopTestLive();
        Flush();
    }

    /// <summary>A widget or action changed: redraw what uses it, and pick up tiles taken off with a deleted one.</summary>
    void OnCatalogSaved()
    {
        layout = host.Layouts.For(layoutId).Layout;
        pageIndex = Math.Min(pageIndex, layout.Pages.Count - 1);
        if (Tile is null) tileId = null;
        RebuildPreview();
        RefreshPages();
        RefreshTileEditor();
        RefreshPalette();
    }

    /// <summary>
    /// A tile as the Show draws it: filled in from its widget or action, with the entity's state where
    /// known, or from the page it goes to.
    /// </summary>
    TileDefinition Drawn(TileDefinition tile) =>
        (PageJumps.IsLayoutTile(tile.Uses) ? PageJumps.Resolve(tile, layout) : host.Catalog.Resolve(tile, StateText))
        ?? tile with { Label = "Missing", Icon = "help-circle-outline", Kind = TileKind.Sensor, OnText = null };

    /// <summary>The label a new tile using <paramref name="uses"/> starts with.</summary>
    string NameFor(string uses) =>
        PageJumps.IsPages(uses) ? "Pages" : PageJumps.Target(uses, layout)?.Title ?? host.Catalog.NameOf(uses) ?? "Tile";

    /// <summary>The pages a tile on the current page can go to: every other page of the layout.</summary>
    IEnumerable<PageDefinition> OtherPages() => layout.Pages.Where((_, i) => i != pageIndex);

    string? StateText(string entityId) => host.HomeAssistant.Entity(entityId)?.StateText;

    /// <summary>Entity states came in: the preview's readings follow without a rebuild.</summary>
    void RefreshPreviewTiles()
    {
        if (Preview.Pages is not { } pages) return;
        for (var i = 0; i < pages.Count && i < layout.Pages.Count; i++)
            foreach (var state in pages[i].Tiles)
                if (layout.Pages[i].Tiles.FirstOrDefault(t => t.Id == state.Id) is { } tile)
                    state.Definition = Drawn(tile);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        IconChoices.AppsOnPc(Dispatcher);   // so a shortcut that opens an app can say which
        ShowPcReadings();
        pcTimer.Start();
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
        SettleTabs();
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

    /// <summary>
    /// A layout saved with more tabs than the home page holds has the extra ones made grid pages
    /// (<see cref="HomeTabs.Settle"/>), saved so its Shows draw what the designer shows.
    /// </summary>
    void SettleTabs()
    {
        var settled = HomeTabs.Settle(layout);
        if (ReferenceEquals(settled, layout)) return;
        var moved = settled.Pages.Where((p, i) => p.Style != layout.Pages[i].Style).Select(p => $"“{p.Title}”").ToList();
        Apply(settled);
        Status.Text = $"The home page holds {HomeTabs.Max - 1} tabs, so {string.Join(", ", moved)} {(moved.Count == 1 ? "is now a page" : "are now pages")} of {(moved.Count == 1 ? "its" : "their")} own.";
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

    /// <summary>
    /// Draws the layout in the preview. When the pages are the same ones, in the same order and
    /// styles, as an edit to a tile or a title leaves them, they are updated where they are: replacing
    /// the carousel's pages sends it back to the first page and then slides it on to this one again,
    /// on every change.
    /// </summary>
    void RebuildPreview()
    {
        Preview.BackdropStyle = layout.Backdrop;
        RefreshBackdropPicker();
        var pages = PageState.From(layout with
        {
            Pages = layout.Pages.Select(p => p with { Tiles = p.Tiles.Select(Drawn).ToList() }).ToList(),
        }, LitTiles());
        if (Preview.Pages is { } shown && shown.Count == pages.Count
            && shown.Zip(pages).All(x => x.First.Definition.Id == x.Second.Definition.Id && x.First.Definition.Style == x.Second.Definition.Style))
        {
            for (var i = 0; i < pages.Count; i++)
            {
                shown[i].Definition = pages[i].Definition;
                shown[i].Tiles = pages[i].Tiles;
            }
            if (Preview.CurrentPage != pageIndex)
            {
                rebuilding = true;
                Preview.ShowPage(pageIndex, animate: false);
                Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(900), () => rebuilding = false);
            }
            ShowPcReadings();
            if (PreviewTile is { } kept) kept.IsSelected = true;
            return;
        }

        rebuilding = true;
        Preview.Pages = pages;
        Preview.ShowPage(pageIndex, animate: false);
        ShowPcReadings();
        if (PreviewTile is { } tile) tile.IsSelected = true;
        // The carousel settles after the call returns; until then its position reports aren't swipes.
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(900), () => rebuilding = false);
    }

    void OnShowOnChanged(object? sender, CheckedChangedEventArgs e)
    {
        // Tiles with a live reading from this PC keep it: "on" for them is what Zoom says.
        var live = host.PcReadings;
        foreach (var tile in Preview.Pages?.SelectMany(p => p.Tiles) ?? [])
            if (tile.Definition.Uses is not { } uses || !live.ContainsKey(uses)) tile.IsOn = e.Value;
    }

    /// <summary>Draws each tile that runs on this PC with what it is doing now, as a Show would.</summary>
    void ShowPcReadings()
    {
        var live = host.PcReadings;
        if (live.Count == 0) return;
        foreach (var tile in Preview.Pages?.SelectMany(p => p.Tiles) ?? [])
            if (tile.Definition.Uses is { } uses && live.TryGetValue(uses, out var reading)) tile.Show(reading);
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
            var tab = HomeTabs.IsTab(layout.Pages, i);
            var row = new Border
            {
                StrokeThickness = 0,
                Padding = new Thickness(10, 6),
                // A tab sits in under its home page, as its grid sits beside the home page's clock.
                Margin = new Thickness(tab ? 18 : 0, 0, 0, 0),
                BackgroundColor = selected ? Color.FromArgb("#2C3540") : Colors.Transparent,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 },
                // The page's icon, as the tiles that go to it show it, beside its name and summary.
                Content = new Grid
                {
                    ColumnDefinitions = { new ColumnDefinition(28), new ColumnDefinition(GridLength.Star) },
                    ColumnSpacing = 8,
                    Children =
                    {
                        new IconView
                        {
                            Icon = PageJumps.IconOf(page, tab), Size = 20, Color = Theme.Teal,
                            VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center,
                        },
                        Column(1, new VerticalStackLayout
                        {
                            Children =
                            {
                                new Label { Text = page.Title, FontSize = 14, TextColor = Theme.Text, LineBreakMode = LineBreakMode.TailTruncation },
                                new Label
                                {
                                    Text = Summary(page, tab),
                                    FontSize = 11, TextColor = Theme.TextMuted,
                                },
                            },
                        }),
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
        var names = pageIndex == 0 ? HomeStyleNames : TabStyleNames;
        if (!ReferenceEquals(PageStylePicker.ItemsSource, names)) PageStylePicker.ItemsSource = names;
        PageStylePicker.SelectedIndex = Array.IndexOf(Styles, Page.Style);
        PageButtonsRow.IsVisible = Page.Style == PageStyle.Home && pageIndex == 0;
        PageButtonsCheck.IsChecked = Page.PageButtons;
        populating = false;

        DeletePageButton.IsEnabled = layout.Pages.Count > 1;
        AddTabButton.IsEnabled = layout.AddTab(pageIndex) is not null;
        PageUpButton.IsEnabled = layout.MovePage(pageIndex, -1) is not null;
        PageDownButton.IsEnabled = layout.MovePage(pageIndex, 1) is not null;
        PageIconGlyph.Icon = PageJumps.IconOf(layout, Page);
        PageIconName.Text = string.IsNullOrWhiteSpace(Page.Icon) ? "Default" : IconChoices.NameOf(Page.Icon);
        RefreshPalette(); // its pages to go to are every page but this one
    }

    /// <summary>
    /// A page in a line for the list: "Grid · 3 tiles · room for 5 more", counted in tiles, and in
    /// buttons once there is no room left for a tile.
    /// </summary>
    static string Summary(PageDefinition page, bool tab)
    {
        var tiles = page.Tiles.Count == 1 ? "1 tile" : $"{page.Tiles.Count} tiles";
        var room = Room(page, TileSize.Tile);
        var buttons = Room(page, TileSize.Button);
        var free = room > 0 ? $"room for {room} more" : buttons == 1 ? "room for 1 button" : buttons > 0 ? $"room for {buttons} buttons" : "full";
        return $"{(tab ? "Tab" : page.Style.ToString())} · {tiles} · {free}";
    }

    /// <summary>How many more of <paramref name="size"/> the page has room for, as many as adding them one by one would place.</summary>
    static int Room(PageDefinition page, TileSize size)
    {
        var count = 0;
        var tiles = page.Tiles.ToList();
        while (true)
        {
            var next = page with { Tiles = [.. tiles, new TileDefinition { Id = $"room-{count}", Label = "", Icon = "" }.Sized(size)] };
            if (PageGrid.Place(next).Count < next.Tiles.Count) return count;
            tiles = next.Tiles.ToList();
            count++;
        }
    }

    /// <summary>Why a page style is refused: its grid has no room for the page's tiles.</summary>
    static string Full(PageStyle style)
    {
        var (columns, rows) = PageGrid.Size(style);
        return $"No room: a {style.ToString().ToLowerInvariant()} page's grid is {columns} × {rows}, and its tiles would not all fit.";
    }

    void SelectPage(int index, bool scroll)
    {
        pageIndex = Math.Clamp(index, 0, layout.Pages.Count - 1);
        SelectTile(null);
        RefreshPages();
        // Picked from the list, the preview jumps there: a jump is put right until it is there, while
        // a slide on Windows can stop short or overshoot and was left on the wrong page. What it
        // reports until it has settled is ignored (Preview.IsMoving).
        if (scroll) Preview.ShowPage(pageIndex, animate: false);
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

    /// <summary>A new tab of the home page, after the tab in view or after the last.</summary>
    void OnAddTab(object? sender, EventArgs e)
    {
        if (layout.AddTab(pageIndex) is not { } next)
        {
            Status.Text = HomeTabs.Count(layout.Pages) == 0
                ? "Only a home page has tabs: make the first page a home page first."
                : $"The home page has all the tabs it can: {HomeTabs.Max - 1}, beside its own grid.";
            return;
        }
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
        if (!Apply(layout.MovePage(pageIndex, by), "The home page stays first, its tabs straight after it, and the other pages after them.")) return;
        pageIndex += by;
        RebuildPreview();
        RefreshPages();
    }

    /// <summary>The home page's column of page buttons beside the clock, on or off.</summary>
    void OnPageButtonsChanged(object? sender, CheckedChangedEventArgs e)
    {
        if (populating || e.Value == Page.PageButtons) return;
        if (!Apply(layout.UpdatePage(pageIndex, p => p with { PageButtons = e.Value }))) return;
        if (PreviewPage is { } page) page.Definition = Page;
    }

    static T Column<T>(int column, T view) where T : BindableObject
    {
        Grid.SetColumn(view, column);
        return view;
    }

    void OnPageTitleChanged(object? sender, TextChangedEventArgs e)
    {
        if (populating) return;
        var title = e.NewTextValue ?? "";
        if (!Apply(layout.UpdatePage(pageIndex, p => p with { Title = title }), soon: true)) return;
        if (PreviewPage is { } page) page.Definition = Page;
        if (PageList.Children.ElementAtOrDefault(pageIndex) is Border { Content: Grid { Children: [_, VerticalStackLayout { Children: [Label name, ..] }] } })
            name.Text = title;
        RefreshPreviewTiles(); // tiles that go to this page are labelled with its title
        RefreshPalette();
    }

    void OnPageStyleChanged(object? sender, EventArgs e)
    {
        if (populating || PageStylePicker.SelectedIndex < 0) return;
        var style = Styles[PageStylePicker.SelectedIndex];
        if (style == Page.Style) return;

        var homes = HomeTabs.Count(layout.Pages);
        var refusal =
            style == PageStyle.Home && homes == HomeTabs.Max && pageIndex >= homes
                ? $"The home page has all the tabs it can: {HomeTabs.Max - 1}, beside its own grid."
            : style == PageStyle.Home && !LayoutRules.MayBeHome(layout.Pages, pageIndex)
                ? "A tab goes straight after the home page or another tab: move this page up to just after them first."
            : style != PageStyle.Home && pageIndex == 0 && homes > 1
                ? "The home page has tabs: make them pages or delete them first."
            : style != PageStyle.Home && pageIndex < homes - 1
                ? "Only the last tab can become a page: move this one down first."
            : Full(style) + " Make some smaller or delete some first.";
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

    // ---- A page's icon

    async void OnChoosePageIcon(object? sender, TappedEventArgs e)
    {
        var page = pageIndex;
        if (await IconPopup.Choose(this, $"The icon for “{Page.Title}”, on the tiles that go to it", PageJumps.IconOf(layout, Page), offerDefault: true) is not { } chosen)
            return;
        if (page == pageIndex) SetPageIcon(chosen.Icon);
    }

    /// <summary>The page's own icon, or null for the default; the tiles that go to it follow.</summary>
    void SetPageIcon(string? icon)
    {
        if (!Apply(layout.UpdatePage(pageIndex, p => p with { Icon = icon }))) return;
        if (PreviewPage is { } page) page.Definition = Page;
        RefreshPreviewTiles();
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

    /// <summary>What a tile can show, in the order the picker lists them: Home Assistant's, Zoom's, the PC's, then the other pages.</summary>
    List<(string Id, string Text)> Choices() =>
        host.Catalog.Widgets.Select(w => (w.Id, $"{w.Name} · widget"))
            .Concat(host.Catalog.Actions.Select(a => (a.Id, $"{a.Name} · action")))
            .Concat(host.Catalog.Prompts.Select(x => (x.Id, $"{x.Name} · prompt")))
            .Concat(host.Catalog.Zoom.Select(p => ZoomParts.Of(p)).Select(p => (p.Id, $"{p.Name} · Zoom")))
            .Concat(host.Catalog.Meetings.Select(m => (m.Id, $"{m.Name} · Zoom meeting")))
            .Concat(host.Catalog.Pc.Select(p => PcParts.Of(p)).Select(p => (p.Id, $"{p.Name} · PC")))
            .Concat(host.Catalog.Shortcuts.Select(x => (x.Id, $"{x.Name} · PC shortcut")))
            .Concat(host.Catalog.Voice.Select(VoiceParts.Of).Select(p => (p.Id, $"{p.Name} · voice")))
            .Append((PageJumps.PagesUses, "All the pages · pages"))
            .Concat(OtherPages().Select(p => (PageJumps.UsesFor(p.Id), $"Go to {p.Title} · page")))
            .ToList();

    void RefreshTileEditor()
    {
        var tile = Tile;
        TileEditor.IsVisible = tile is not null;
        NoTile.IsVisible = tile is null;
        DeleteTileButton.IsEnabled = tile is not null;
        RefreshSizeButtons(tile);
        if (tile is null) return;

        var choices = Choices();
        populating = true;
        TileUsesPicker.ItemsSource = choices.Select(c => c.Text).ToList();
        TileUsesPicker.SelectedIndex = choices.FindIndex(c => c.Id == tile.Uses);
        populating = false;
        TileUsesDetail.Text = Describe(tile.Uses);
        EditUsesButton.IsVisible = !PageJumps.IsLayoutTile(tile.Uses);
    }

    /// <summary>What a widget or action is linked to, in a line.</summary>
    string Describe(string? id)
    {
        var catalog = host.Catalog;
        if (PageJumps.IsPages(id))
            return "Pages · as a button, a tap lists the pages to go to; at any bigger size it shows them as buttons itself";
        if (PageJumps.IsJump(id))
            return PageJumps.Target(id, layout) is { } page ? $"Page · tap goes to {page.Title}" : "Goes to a page that has been deleted: choose something else, or delete the tile.";
        if (catalog.FindWidget(id) is { } widget)
        {
            var shows = widget.EntityId is { } entity ? $"shows {host.HomeAssistant.Entity(entity)?.Name ?? entity}" : "not linked to Home Assistant yet";
            var tap = widget.Tap switch
            {
                WidgetTap.Toggle => " · tap toggles it",
                WidgetTap.RunAction => $" · tap runs {catalog.NameOf(widget.ActionId)}",
                _ => "",
            };
            return $"Widget · {shows}{tap}";
        }
        if (catalog.FindAction(id) is { } action)
            return action.Service is { } service && action.EntityId is { } target
                ? $"Action · runs {service} on {host.HomeAssistant.Entity(target)?.Name ?? target}"
                : "Action · not linked to Home Assistant yet";
        if (catalog.FindZoom(id) is { } part) return $"Zoom on this PC · {part.Description}";
        if (catalog.FindMeeting(id) is { } meeting)
            return ZoomMeeting.Parse(meeting.Link, out _) is { } m ? $"Zoom meeting · tap joins {m.DisplayId}" : "Zoom meeting · no link yet";
        if (catalog.FindPc(id) is { } pc) return $"This PC · {pc.Description}";
        if (catalog.FindShortcut(id) is { } shortcut)
            return shortcut.Problem() is { } problem ? $"PC shortcut · {problem}" : $"PC shortcut · {ShortcutText(shortcut)}";
        return "Shows nothing that exists any more: choose something else, or delete the tile.";
    }

    static string ShortcutText(ShortcutDefinition s) => s.Does switch
    {
        ShortcutKind.Keys => $"presses {s.Target}",
        ShortcutKind.Script => $"runs {Path.GetFileName(s.Target)}",
        ShortcutKind.Sound => $"moves {s.App} between {s.Output?.Short} and {s.OtherOutput?.Short}",
        ShortcutKind.Type => $"types {s.Target}",
        _ => $"opens {IconChoices.Describe(s.Target)}",
    };

    void OnTileUsesChanged(object? sender, EventArgs e)
    {
        if (populating || tileId is null || TileUsesPicker.SelectedIndex < 0) return;
        var (id, _) = Choices()[TileUsesPicker.SelectedIndex];
        var name = NameFor(id);
        if (!Apply(layout.UpdateTile(pageIndex, tileId, t => t with { Uses = id, Label = name }))) return;
        if (PreviewTile is { } preview) preview.Definition = Drawn(Tile!);
        TileUsesDetail.Text = Describe(id);
        EditUsesButton.IsVisible = !PageJumps.IsLayoutTile(id);
    }

    async void OnEditUses(object? sender, EventArgs e)
    {
        if (Tile?.Uses is not { } id || !host.Catalog.Contains(id)) return;
        ActionsPage.Requested = id;
        await Shell.Current.GoToAsync("//actions");
    }

    // ---- Dragging tiles: from the list on the right onto the page, around the page, and back off it

    /// <summary>The drag property a row of the list carries: the id of what a tile made from it uses.</summary>
    const string PaletteItem = "echopanel.uses";

    /// <summary>A tile took the drop, so the preview behind it, which hears it too, leaves it alone.</summary>
    bool dropTaken;

    /// <summary>Only a change in what is searched for rebuilds the list, not spaces at its ends.</summary>
    void OnPaletteSearchChanged(object? sender, TextChangedEventArgs e)
    {
        if ((e.OldTextValue?.Trim() ?? "") == (e.NewTextValue?.Trim() ?? "")) return;
        RefreshPalette();
    }

    void RefreshPalette()
    {
        var catalog = host.Catalog;
        var search = PaletteSearch.Text?.Trim() ?? "";
        var anything = false;
        Palette.Children.Clear();
        void Group(string title, IEnumerable<(string Id, string Name, string Icon, string Accent)> items)
        {
            var list = items.ToList();
            if (list.Count > 0) anything = true;
            // A search matching the group's own name keeps the whole group.
            if (search.Length > 0 && !title.Contains(search, StringComparison.CurrentCultureIgnoreCase))
                list = list.Where(i => i.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)).ToList();
            if (list.Count == 0) return;
            Palette.Children.Add(new Label
            {
                Text = title, FontFamily = "OpenSansSemibold", FontSize = 12, TextColor = Theme.TextSecondary,
                Margin = new Thickness(2, Palette.Children.Count == 0 ? 0 : 10, 0, 2),
            });
            foreach (var item in list) Palette.Children.Add(PaletteRow(item.Id, item.Name, item.Icon, item.Accent));
        }
        Group("Home Assistant", catalog.Widgets.Select(w => (w.Id, w.Name, w.Icon, w.Accent))
            .Concat(catalog.Actions.Select(a => (a.Id, a.Name, a.Icon, a.Accent)))
            .Concat(catalog.Prompts.Select(x => (x.Id, x.Name, x.Icon, x.Accent))));
        Group("Zoom", catalog.Zoom.Select(ZoomParts.Of).Select(p => (p.Id, p.Name, p.Icon, p.Accent))
            .Concat(catalog.Meetings.Select(m => (m.Id, m.Name, MeetingDefinition.Icon, MeetingDefinition.Accent))));
        Group("PC", catalog.Pc.Select(PcParts.Of).Select(p => (p.Id, p.Name, p.Icon, p.Accent))
            .Concat(catalog.Shortcuts.Select(x => (x.Id, x.Name, x.Icon, x.Accent))));
        Group("Voice", catalog.Voice.Select(VoiceParts.Of).Select(p => (p.Id, p.Name, p.Icon, p.Accent)));
        Group("Pages", OtherPages().Select(p => (PageJumps.UsesFor(p.Id), $"Go to {p.Title}", PageJumps.IconOf(layout, p), PageJumps.Accent))
            .Prepend((PageJumps.PagesUses, "All the pages", PageJumps.PagesIcon, PageJumps.Accent)));
        if (Palette.Children.Count == 0)
            Palette.Children.Add(new Label
            {
                Text = anything
                    ? $"No tiles match “{search}”."
                    : "Nothing to add yet: make a widget, or switch parts of Zoom or the PC on, in Actions and widgets.",
                FontSize = 13, TextColor = Theme.TextMuted,
            });
    }

    View PaletteRow(string id, string name, string icon, string accent)
    {
        var row = new Border
        {
            StrokeThickness = 0,
            Padding = new Thickness(6, 6),
            BackgroundColor = Colors.Transparent,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 },
            Content = new HorizontalStackLayout
            {
                Spacing = 10,
                Children =
                {
                    new IconView
                    {
                        Icon = icon, Size = 20, Color = Theme.Accent(accent),
                        VerticalOptions = LayoutOptions.Center, WidthRequest = 24,
                    },
                    new Label { Text = name, FontSize = 14, TextColor = Theme.Text, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation },
                },
            },
        };
        ToolTipProperties.SetText(row, "Drag onto the page, or click to add");
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => AddFromPalette(id, at: null);
        var drag = new DragGestureRecognizer();
        drag.DragStarting += (_, e) =>
        {
            e.Data.Properties[PaletteItem] = id;
            e.Data.Text = name;
        };
        var hover = new PointerGestureRecognizer();
        hover.PointerEntered += (_, _) => row.BackgroundColor = Color.FromArgb("#262D35");
        hover.PointerExited += (_, _) => row.BackgroundColor = Colors.Transparent;
        row.GestureRecognizers.Add(tap);
        row.GestureRecognizers.Add(drag);
        row.GestureRecognizers.Add(hover);
        return row;
    }

    /// <summary>A tile made from <paramref name="uses"/>, on cell <paramref name="at"/> if it is free, or the first free one.</summary>
    void AddFromPalette(string uses, GridCell? at)
    {
        if (!Apply(layout.AddTile(pageIndex, out var id, uses: uses, label: NameFor(uses), at: at), "This page is full.")) return;
        tileId = id;
        RebuildPreview();
        RefreshPages();
        RefreshTileEditor();
    }

    /// <summary>
    /// Something dropped on a tile, on one of its cells. A tile dragged there lands with the cell it
    /// was picked up by on that cell, swapping with what is in the way; something from the list goes
    /// there if it fits, or on the first free place. The change waits for the drag to finish:
    /// replacing the preview's pages while the drag is still going on leaves its carousel between two pages.
    /// </summary>
    void OnTileDropped(TileDrop drop)
    {
        TakeDrop();
        Dispatcher.Dispatch(() =>
        {
            if (PageGrid.Place(Page).FirstOrDefault(p => p.Tile?.Id == drop.Target.Id) is not { Tile: not null } target) return;
            Dropped(drop.Properties, new GridCell(target.Column + drop.At.Column, target.Row + drop.At.Row));
        });
    }

    /// <summary>Something dropped on a free cell: it goes there.</summary>
    void OnCellDropped(CellDrop drop)
    {
        TakeDrop();
        Dispatcher.Dispatch(() => Dropped(drop.Properties, drop.Cell));
    }

    /// <summary>Something dropped with the pointer on <paramref name="cell"/>.</summary>
    void Dropped(IReadOnlyDictionary<string, object> properties, GridCell cell)
    {
        if (properties.TryGetValue(PaletteItem, out var item) && item is string uses) AddFromPalette(uses, cell);
        else if (properties.TryGetValue(TileView.DraggedTile, out var dragged) && dragged is TileState tile)
        {
            var grabbed = properties.TryGetValue(TileView.GrabbedCell, out var g) && g is GridCell at ? at : new GridCell(0, 0);
            MoveTo(tile.Id, new GridCell(cell.Column - grabbed.Column, cell.Row - grabbed.Row));
        }
    }

    /// <summary>A tile or cell took the drop, so the preview behind it, which hears it too, leaves it alone.</summary>
    void TakeDrop()
    {
        dropTaken = true;
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(300), () => dropTaken = false);
    }

    void MoveTo(string id, GridCell cell)
    {
        // Dropped where it already is (on itself, by the cell it was picked up by): nothing to do, and nothing to refuse.
        var (columns, rows) = PageGrid.Size(Page.Style);
        if (PageGrid.Place(Page).FirstOrDefault(p => p.Tile?.Id == id) is { Tile: not null } now
            && PageGrid.KeepOn(cell, new TileSize(now.Width, now.Height), columns, rows) == now.Cell) return;
        if (!Apply(layout.MoveTileTo(pageIndex, id, cell), "No room there: the tiles in the way would not all fit elsewhere.")) return;
        tileId = id;
        RebuildPreview();
        RefreshPages();
        RefreshTileEditor();
    }

    static void Accept(DragEventArgs e, DataPackageOperation operation) => e.AcceptedOperation = operation;

    void OnPreviewDragOver(object? sender, DragEventArgs e) => Accept(e, DataPackageOperation.Copy);

    /// <summary>Dropped on the page but not on a tile or a free cell: something from the list goes on the first free cell.</summary>
    void OnPreviewDrop(object? sender, DropEventArgs e)
    {
        var properties = e.Data.Properties.ToDictionary(p => p.Key, p => p.Value);
        Dispatcher.Dispatch(() =>
        {
            if (dropTaken) return;
            if (properties.TryGetValue(PaletteItem, out var item) && item is string uses) AddFromPalette(uses, at: null);
        });
    }

    void OnPaletteDragOver(object? sender, DragEventArgs e) =>
        Accept(e, e.Data.Properties.ContainsKey(TileView.DraggedTile) ? DataPackageOperation.Copy : DataPackageOperation.None);

    /// <summary>A tile dragged off the page onto the list is taken off the page; what it showed stays in the list.</summary>
    void OnPaletteDrop(object? sender, DropEventArgs e)
    {
        if (!e.Data.Properties.TryGetValue(TileView.DraggedTile, out var dragged) || dragged is not TileState tile) return;
        Dispatcher.Dispatch(() =>
        {
            if (Page.Tiles.All(t => t.Id != tile.Id)) return;
            Apply(layout.DeleteTile(pageIndex, tile.Id));
            if (tileId == tile.Id) tileId = null;
            RebuildPreview();
            RefreshPages();
            RefreshTileEditor();
        });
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

    // ---- Background

    /// <summary>The background picker shows this layout's: Ocean when it names none.</summary>
    void RefreshBackdropPicker()
    {
        populating = true;
        if (BackdropPicker.ItemsSource is null) BackdropPicker.ItemsSource = Backdrops.All.Select(Backdrops.Name).ToList();
        BackdropPicker.SelectedIndex = Backdrops.All.ToList().IndexOf(Backdrops.Known(layout.Backdrop));
        populating = false;
        ShowTestLive();
    }

    void OnBackdropPicked(object? sender, EventArgs e)
    {
        if (populating || BackdropPicker.SelectedIndex < 0) return;
        var picked = Backdrops.All[BackdropPicker.SelectedIndex];
        if (picked == Backdrops.Known(layout.Backdrop)) return;
        // Ocean, the first, is written as none, as a layout from before backgrounds has it.
        Apply(layout with { Backdrop = picked == Backdrops.Ocean ? null : picked });
        Preview.BackdropStyle = layout.Backdrop;
        ShowTestLive();
    }

    // ---- Testing Live: the preview played through the skies it can draw, then back to the sky now.

    /// <summary>Every time of day in clear weather, then every weather by day.</summary>
    static readonly SkyConditions[] TestSkies =
    [
        .. Enum.GetValues<SkyTime>().Select(time => new SkyConditions(time, SkyWeather.Clear)),
        .. Enum.GetValues<SkyWeather>().Where(w => w != SkyWeather.Clear).Select(w => new SkyConditions(SkyTime.Day, w)),
    ];
    static readonly TimeSpan TestStep = TimeSpan.FromSeconds(2);
    IDispatcherTimer? testing;
    int testAt;
    string statusBeforeTest = "";

    /// <summary>The Test button only with Live; picking another background stops a test.</summary>
    void ShowTestLive()
    {
        var live = Backdrops.Known(layout.Backdrop) == Backdrops.Live;
        TestLiveButton.IsVisible = live;
        if (!live) StopTestLive();
    }

    void OnTestLive(object? sender, EventArgs e)
    {
        if (testing is not null) { StopTestLive(); return; }
        testAt = 0;
        statusBeforeTest = Status.Text ?? "";
        testing = Dispatcher.CreateTimer();
        testing.Interval = TestStep;
        testing.Tick += (_, _) => NextTestSky();
        TestLiveButton.Text = "Stop";
        ShowTestSky();
        testing.Start();
    }

    void NextTestSky()
    {
        if (++testAt >= TestSkies.Length) StopTestLive();
        else ShowTestSky();
    }

    void ShowTestSky()
    {
        var sky = TestSkies[testAt];
        Preview.SkyShown = sky;
        Status.Text = $"Testing Live: {sky.Time}, {sky.Weather.ToString().ToLowerInvariant()} ({testAt + 1} of {TestSkies.Length})";
    }

    void StopTestLive()
    {
        if (testing is null) return;
        testing.Stop();
        testing = null;
        TestLiveButton.Text = "Test";
        Preview.SkyShown = null;
        Status.Text = statusBeforeTest;
    }
    /// <summary>
    /// Button, Short, Tile, Wide, Tall and Large for the selected tile, its own size lit, and a size
    /// it can't be made greyed out, with why in a line under them (SizeNote).
    /// </summary>
    void RefreshSizeButtons(TileDefinition? tile)
    {
        SizeButtons.Children.Clear();
        var refused = tile is null ? [] : TileSize.All
            .Where(s => s != PageGrid.SizeOf(tile) && layout.ResizeTile(pageIndex, tile.Id, s) is null)
            .ToList();
        SizeNote.IsVisible = refused.Count > 0;
        if (tile is not null && refused.Count > 0)
        {
            // The cells this tile has: the page's, less what the other tiles take.
            var (columns, rows) = PageGrid.Size(Page.Style);
            var taken = PageGrid.Place(Page).Where(p => p.Tile.Id != tile.Id).Sum(p => p.Width * p.Height);
            var names = string.Join(" and ", refused.Select(s => s.Name));
            SizeNote.Text = $"{names} {(refused.Count == 1 ? "doesn't" : "don't")} fit: with the other tiles on the page, " +
                $"this one has {columns * rows - taken} of its {columns * rows} cells to take, and they must be the right shape. " +
                "Delete or shrink a tile to make room.";
        }
        foreach (var size in TileSize.All)
        {
            var current = tile is not null && PageGrid.SizeOf(tile) == size;
            var button = new Button { Text = size.Name, IsEnabled = tile is not null && !refused.Contains(size) };
            if (current) { button.BackgroundColor = Theme.Amber; button.TextColor = Colors.Black; }
            ToolTipProperties.SetText(button,
                size == TileSize.Button ? "An icon to press: four fit in a tile's space"
                : size == TileSize.Short ? "Half a tile high: two fit in a tile's space"
                : size == TileSize.Tile ? "The usual tile"
                : size == TileSize.Wide ? "Two tiles across"
                : size == TileSize.Tall ? "Two tiles high"
                : "Two tiles across and two high");
            // Each size's cells, so the note's count can be weighed against them: "Large · 16 cells".
            ToolTipProperties.SetText(button, $"{ToolTipProperties.GetText(button)} · {size.Width * size.Height} cells");
            button.Clicked += (_, _) => Resize(size);
            SizeButtons.Children.Add(button);
        }
    }

    void Resize(TileSize size)
    {
        if (tileId is null || Tile is not { } tile || PageGrid.SizeOf(tile) == size) return;
        if (!Apply(layout.ResizeTile(pageIndex, tileId, size), $"No room for a {size.Name.ToLowerInvariant()} tile here: the others would not all fit.")) return;
        RebuildPreview();
        RefreshPages();
        RefreshTileEditor();
    }
}
