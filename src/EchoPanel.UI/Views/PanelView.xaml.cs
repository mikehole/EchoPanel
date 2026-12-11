namespace EchoPanel.UI.Views;

public partial class PanelView : ContentView
{
    public static readonly BindableProperty PagesProperty = BindableProperty.Create(
        nameof(Pages), typeof(IReadOnlyList<PageState>), typeof(PanelView),
        propertyChanged: (b, _, value) => ((PanelView)b).OnPagesChanged(value as IReadOnlyList<PageState>));

    /// <summary>
    /// Every page of the layout, in its order, tabs included. The pages are swiped between left and
    /// right; the home page's tabs (<see cref="PageState.IsTab"/>) are not among them but slide up and
    /// down beside its clock. Pages are counted as the layout counts them, tabs included, wherever an
    /// index is given or reported here.
    /// </summary>
    public IReadOnlyList<PageState>? Pages
    {
        get => (IReadOnlyList<PageState>?)GetValue(PagesProperty);
        set => SetValue(PagesProperty, value);
    }

    /// <summary>How long the panel waits on another page before sliding back home; never when null.</summary>
    public TimeSpan? ReturnHomeAfter { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>In the designer a tap selects a tile instead of working it.</summary>
    public bool EditMode { get; set; }

    /// <summary>A tile was tapped while <see cref="EditMode"/> is on.</summary>
    public event EventHandler<TileState>? TileSelected;

    /// <summary>The carousel moved to another page, by a swipe or by <see cref="ShowPage(int, bool)"/>.</summary>
    public event EventHandler<int>? PageShown;

    readonly IDispatcherTimer returnHome;

    public PanelView()
    {
        InitializeComponent();
        // The Live background follows the sky outside: worked out again every minute, so dawn comes on
        // time, and redrawn only when it changes. Only while the view is on screen.
        var skyTimer = Dispatcher.CreateTimer();
        skyTimer.Interval = TimeSpan.FromMinutes(1);
        skyTimer.Tick += (_, _) => SkyNow.Instance.Refresh();
        void SkyChanged(object? sender, EventArgs e) => ShowSky();
        Loaded += (_, _) =>
        {
            SkyNow.Instance.Changed += SkyChanged;
            SkyNow.Instance.Refresh();
            ShowSky();
            skyTimer.Start();
        };
        Unloaded += (_, _) =>
        {
            SkyNow.Instance.Changed -= SkyChanged;
            skyTimer.Stop();
        };
        returnHome = Dispatcher.CreateTimer();
        returnHome.IsRepeating = false;
        returnHome.Tick += (_, _) =>
        {
            Carousel.ScrollTo(0, animate: true);
            if (home is not null) home.CurrentTab = 0;
        };
    }

    PageState? home;                 // the first page, while it has tabs
    IReadOnlyList<PageState> swiped = [];   // the pages in the carousel: every page but the tabs

    void OnPagesChanged(IReadOnlyList<PageState>? pages)
    {
        if (home is not null) home.PropertyChanged -= OnHomeChanged;
        home = pages is { Count: > 0 } && pages[0].HasTabs ? pages[0] : null;
        if (home is not null) home.PropertyChanged += OnHomeChanged;
        swiped = pages?.Where(p => !p.IsTab).ToList() ?? [];
        Carousel.ItemsSource = swiped;
        history.Clear();
        shown = 0;
        LayScenery();
    }

    /// <summary>The picture behind the pages, the layout's <see cref="Core.PanelLayout.Backdrop"/>.</summary>
    public string? BackdropStyle
    {
        get => Sky.Style;
        set
        {
            foreach (var layer in Layers()) layer.Style = value;
            ShowSky();
        }
    }

    /// <summary>
    /// The sky the Live background draws instead of the one outside: the designer's preview of how it
    /// looks at another time or in other weather. Null to draw the one outside (<see cref="SkyNow"/>).
    /// </summary>
    public Core.Weather.SkyConditions? SkyShown
    {
        get => skyShown;
        set
        {
            skyShown = value;
            ShowSky();
        }
    }
    Core.Weather.SkyConditions? skyShown;

    IEnumerable<Backdrop> Layers() => Scenery.Children.OfType<Backdrop>().Prepend(Sky);

    void ShowSky()
    {
        var sky = skyShown ?? SkyNow.Instance.Current;
        foreach (var layer in Layers()) layer.Sky = sky;
    }

    double scrolled;   // how far the pages have been swiped, from the first

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        LayScenery();
    }

    /// <summary>Makes each hill wide enough to drift across every page, and puts it where the pages are.</summary>
    void LayScenery()
    {
        if (Width <= 0 || Height <= 0) return;
        foreach (var hill in Scenery.Children.OfType<Backdrop>())
        {
            var width = Width * (1 + hill.Drift * Math.Max(0, swiped.Count - 1));
            AbsoluteLayout.SetLayoutBounds(hill, new Rect(0, 0, Math.Ceiling(width), Height));
        }
        DriftScenery();
    }

    void OnScrolled(object? sender, ItemsViewScrolledEventArgs e)
    {
        scrolled = e.HorizontalOffset;
        DriftScenery();
    }

    /// <summary>Each hill moves its own part of the way the pages have: less than they do, so they seem further away.</summary>
    void DriftScenery()
    {
        var pages = Math.Max(0, swiped.Count - 1);
        foreach (var hill in Scenery.Children.OfType<Backdrop>())
            hill.TranslationX = -Math.Clamp(scrolled * hill.Drift, 0, Width * hill.Drift * pages);
    }

    // The pages the panel was on before this one, latest last, for the back button. Emptied whenever
    // the first page is reached, so going back never leads past it.
    readonly List<int> history = [];
    int shown;                  // the page last reported
    DateTime movingUntil;       // a move ShowPage made is still sliding: the pages it passes aren't visits

    /// <summary>
    /// A move <see cref="ShowPage(int, bool)"/> made is still settling: the pages
    /// <see cref="PageShown"/> reports meanwhile are on the way, or where the carousel drifted
    /// before it is put right, not pages someone swiped to.
    /// </summary>
    public bool IsMoving => DateTime.UtcNow < movingUntil;

    void Visited(int page)
    {
        if (page == shown) return;
        if (DateTime.UtcNow >= movingUntil) Remember(shown);
        shown = page;
        if (page == 0) history.Clear();
    }

    void Remember(int page)
    {
        if (history.Count > 0 && history[^1] == page) return;
        history.Add(page);
        if (history.Count > 20) history.RemoveAt(0);
    }

    /// <summary>Goes back to the page the panel was on before this one; home when there is none.</summary>
    public void GoBack()
    {
        var page = 0;
        if (history.Count > 0)
        {
            page = history[^1];
            history.RemoveAt(history.Count - 1);
        }
        Move(page, animate: true, remember: false);
    }

    /// <summary>The layout's index of the page at carousel position <paramref name="position"/>, the tab in view for the home page.</summary>
    int PageAt(int position)
    {
        if (position == 0 && home is not null) return home.CurrentTab;
        return Pages is { } pages && position >= 0 && position < swiped.Count ? IndexOf(pages, swiped[position]) : position;
    }

    /// <summary>The carousel position of the layout's page <paramref name="index"/>: the home page's for one of its tabs.</summary>
    int PositionOf(int index) => home is null ? index : Math.Max(0, index - (home.Tabs.Count - 1));

    static int IndexOf(IReadOnlyList<PageState> pages, PageState page)
    {
        for (var i = 0; i < pages.Count; i++)
            if (ReferenceEquals(pages[i], page)) return i;
        return -1;
    }

    /// <summary>The page in view, as the layout counts it: the tab in view, on the home page.</summary>
    public int CurrentPage => PageAt(Carousel.Position);

    int latest = -1;   // the page last asked for, so a correction never undoes a newer request

    public void ShowPage(int page, bool animate) => Move(page, animate, remember: true);

    void Move(int page, bool animate, bool remember)
    {
        if (Pages is not { Count: > 0 } pages) return;
        page = Math.Clamp(page, 0, pages.Count - 1);
        if (remember && page != CurrentPage) Remember(CurrentPage);
        shown = page;
        if (page == 0) history.Clear();
        movingUntil = DateTime.UtcNow + TimeSpan.FromMilliseconds(animate ? 1500 : 1400);
        if (home is not null && page < home.Tabs.Count) home.CurrentTab = page;
        var index = Math.Clamp(PositionOf(page), 0, swiped.Count - 1);
        var from = Carousel.Position;
        // On Windows an unanimated move only scrolls. Setting Position as well starts the carousel's
        // own scroll, animated (AnimatePositionChanges, which can't be turned off there: the companion
        // fails to start), and that race left the designer's preview a page out: picking Lights showed
        // Media, picking Home from Lights showed Lights. Scrolling alone lands, and Position follows it.
        // (Measured in the designer, every page picked from the list, three rounds.)
        var setPosition = animate || !OperatingSystem.IsWindows();
        Go();
        // On Windows, straight after its items are replaced the carousel ignores the request or
        // stops a few pixels short, and setting Position alone moves the dots but not the view; so
        // an unanimated move is made again once it has laid the items out.
        // How long it takes depends on what else is happening (a dialog closing delays it), so
        // the move is repeated a few times rather than once.
        // An animated move can stop part-way too, leaving two pages half in view, and the carousel then
        // reports the page it set off from, or one on the way; once the slide has had time to finish
        // it is snapped into place. Only a page outside the way it went is a swipe elsewhere, left
        // alone, as is another move asked for since.
        // An unanimated move is a rebuild, not a swipe, and is made again wherever the carousel says it
        // is: replaced in the middle of a drag and drop, it drifts toward the first page and reports the
        // page it drifted to.
        var again = animate ? (int[])[450, 900] : [120, 350, 700, 1200];
        foreach (var ms in again)
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(ms), () =>
            {
                if (ReferenceEquals(Pages, pages) && latest == index && (!animate || OnTheWay(Carousel.Position))) Snap();
            });
        latest = index;

        bool OnTheWay(int at) => at >= Math.Min(from, index) && at <= Math.Max(from, index);

        void Go()
        {
            Carousel.ScrollTo(index, position: ScrollToPosition.Center, animate: animate);
            if (setPosition) Carousel.Position = index;
        }

        void Snap()
        {
            Carousel.ScrollTo(index, position: ScrollToPosition.Center, animate: false);
            if (setPosition) Carousel.Position = index;
        }
    }

    /// <summary>Slides to the page with this id (a page tile was tapped); nothing if it isn't there.</summary>
    public void ShowPage(string pageId)
    {
        if (Pages is not { } pages) return;
        for (var i = 0; i < pages.Count; i++)
            if (pages[i].Definition.Id == pageId)
            {
                ShowPage(i, animate: true);
                return;
            }
    }

    /// <summary>
    /// The Pages tile, or the home page's "more pages" button (null), asked for the list of pages to
    /// choose from (on the panel, not in the designer).
    /// </summary>
    public event EventHandler<TileState?>? PagesRequested;

    internal void OnPagesRequested(TileState? tile) => PagesRequested?.Invoke(this, tile);

    internal void OnTileTapped(TileState tile) => TileSelected?.Invoke(this, tile);

    /// <summary>A tile with a service to run was tapped on the panel (not in the designer).</summary>
    public event EventHandler<TileState>? TileWorked;

    internal void OnTileWorked(TileState tile) => TileWorked?.Invoke(this, tile);

    /// <summary>A tile that asks before it runs was tapped: ask, and raise <see cref="TileWorked"/> on a yes.</summary>
    public event EventHandler<TileState>? TileConfirm;

    internal void OnTileConfirm(TileState tile) => TileConfirm?.Invoke(this, tile);

    /// <summary>A voice tile was tapped on the panel: listen, and do what it does with what was said.</summary>
    public event EventHandler<TileState>? TileListen;

    internal void OnTileListen(TileState tile) => TileListen?.Invoke(this, tile);

    /// <summary>A dimmable tile was held on the panel: offer its brightness.</summary>
    public event EventHandler<TileState>? TileHeld;

    internal void OnTileHeld(TileState tile) => TileHeld?.Invoke(this, tile);

    /// <summary>
    /// Something was dropped on a tile while <see cref="EditMode"/> is on: another tile dragged there
    /// (<see cref="TileView.DraggedTile"/> in the properties) or something from outside the panel.
    /// </summary>
    public event EventHandler<TileDrop>? TileDropped;

    internal void OnTileDropped(TileDrop drop) => TileDropped?.Invoke(this, drop);

    /// <summary>Something was dropped on a free cell of a page's grid while <see cref="EditMode"/> is on.</summary>
    public event EventHandler<CellDrop>? CellDropped;

    internal void OnCellDropped(CellDrop drop) => CellDropped?.Invoke(this, drop);

    void OnPositionChanged(object? sender, PositionChangedEventArgs e)
    {
        Visited(PageAt(e.CurrentPosition));
        PageShown?.Invoke(this, PageAt(e.CurrentPosition));
        WaitToReturnHome();
    }

    /// <summary>The home page's tab in view changed, by a tap on its button or a swipe.</summary>
    void OnHomeChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PageState.CurrentTab) || Carousel.Position != 0) return;
        Visited(CurrentPage);
        PageShown?.Invoke(this, CurrentPage);
        WaitToReturnHome();
    }

    /// <summary>Anywhere but the home page's own grid, the panel goes back there after <see cref="ReturnHomeAfter"/>.</summary>
    void WaitToReturnHome()
    {
        returnHome.Stop();
        if (CurrentPage == 0 || ReturnHomeAfter is not { } after) return;
        returnHome.Interval = after;
        returnHome.Start();
    }
}

/// <summary>
/// What was dropped on <see cref="Target"/>, as the drag's own properties, and which of the target's
/// cells it was dropped on, counted from its top-left.
/// </summary>
public sealed record TileDrop(TileState Target, IReadOnlyDictionary<string, object> Properties, EchoPanel.Core.GridCell At);

/// <summary>What was dropped on the free cell <see cref="Cell"/>, as the drag's own properties.</summary>
public sealed record CellDrop(EchoPanel.Core.GridCell Cell, IReadOnlyDictionary<string, object> Properties);
