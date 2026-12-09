namespace EchoPanel.UI.Views;

public partial class PanelView : ContentView
{
    public static readonly BindableProperty PagesProperty = BindableProperty.Create(
        nameof(Pages), typeof(IReadOnlyList<PageState>), typeof(PanelView),
        propertyChanged: (b, _, value) => ((PanelView)b).Carousel.ItemsSource = value as IReadOnlyList<PageState>);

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
        returnHome = Dispatcher.CreateTimer();
        returnHome.IsRepeating = false;
        returnHome.Tick += (_, _) => Carousel.ScrollTo(0, animate: true);
    }

    public int CurrentPage => Carousel.Position;

    int latest = -1;   // the page last asked for, so a correction never undoes a newer request

    public void ShowPage(int index, bool animate)
    {
        if (Pages is not { Count: > 0 } pages) return;
        index = Math.Clamp(index, 0, pages.Count - 1);
        var from = Carousel.Position;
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
            Carousel.Position = index;
        }

        void Snap()
        {
            Carousel.ScrollTo(index, position: ScrollToPosition.Center, animate: false);
            Carousel.Position = index;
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
        PageShown?.Invoke(this, e.CurrentPosition);
        returnHome.Stop();
        if (e.CurrentPosition == 0 || ReturnHomeAfter is not { } after) return;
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
