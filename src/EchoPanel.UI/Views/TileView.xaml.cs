using EchoPanel.Core;

namespace EchoPanel.UI.Views;

public partial class TileView : ContentView
{
    /// <summary>The drag property a tile carries when it is dragged in the designer: its <see cref="TileState"/>.</summary>
    public const string DraggedTile = "echopanel.tile";

    public TileView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            AllowDragging();
            RefreshStrip();
        };
    }

    TileState? watching;

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (watching is not null) watching.PropertyChanged -= OnTileChanged;
        watching = BindingContext as TileState;
        if (watching is not null) watching.PropertyChanged += OnTileChanged;
        RefreshStrip();
    }

    // The designer can turn a tile into a Pages tile, or back, in place.
    void OnTileChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TileState.Definition)) RefreshStrip();
    }

    bool draggable;

    /// <summary>
    /// The tile's size on the grid. A button is its icon alone, centred, the colour of its card
    /// saying whether it is on; a large tile has a bigger icon and type, and a tall or wide one a
    /// little bigger, so the extra room reads as a bigger tile rather than an emptier one. A short
    /// tile, half a tile high, has its icon beside the name and state rather than above them.
    /// </summary>
    public TileSize Size
    {
        get => size;
        set
        {
            size = value;
            ApplySize();
            RefreshStrip();
        }
    }

    void ApplySize()
    {
        var button = size == TileSize.Button;
        var low = size.Height == 1 && !button;
        LabelText.IsVisible = StateText.IsVisible = !button;
        IconText.HorizontalOptions = button ? LayoutOptions.Center : LayoutOptions.Start;
        IconText.VerticalOptions = button || low ? LayoutOptions.Center : LayoutOptions.Start;

        // Low: the icon at the left, the name over the state beside it, the pair centred in the height.
        // One column, the text inset past the icon, so it still truncates to the tile's width.
        Face.RowDefinitions = low
            ? [new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star)]
            : [new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto)];
        Grid.SetRowSpan(IconText, button ? 3 : low ? 4 : 1);
        var inset = low ? new Thickness(30 + 12, 0, 0, 0) : new Thickness(0);
        LabelText.Margin = StateText.Margin = inset;
        Card.Padding = button ? new Thickness(4) : low ? new Thickness(14, 6) : new Thickness(14, 12);
        Card.StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = button ? 12 : 16 };

        var scale = size == TileSize.Large ? 1.6 : size == TileSize.Tile || button || low ? 1.0 : 1.25;
        IconText.Size = 30 * scale;
        LabelText.FontSize = 15 * Math.Min(scale, 1.35);
        StateText.FontSize = 13 * Math.Min(scale, 1.35);
    }

    TileSize size = TileSize.Tile;

    // ---- A Pages tile bigger than a button: the pages drawn as buttons, one to a cell or more

    /// <summary>How the pages are laid out, while the strip is drawn instead of the tile's face.</summary>
    PageStrip? strip;

    /// <summary>The pages the strip was drawn from, in its order.</summary>
    IReadOnlyList<PageState> stripPages = [];

    void RefreshStrip()
    {
        var panel = FindPanel();
        if (BindingContext is not TileState { Definition.ShowsPages: true } tile || size == TileSize.Button || panel?.Pages is not { Count: > 0 } pages)
        {
            Strip.IsVisible = false;
            Face.IsVisible = true;
            if (strip is null) return;
            strip = null;
            Strip.Children.Clear();
            Card.SetBinding(BackgroundColorProperty, static (TileState t) => t.Background);
            Card.SetBinding(Border.StrokeProperty, static (TileState t) => t.Outline);
            ApplySize();
            return;
        }

        strip = PageStrip.For(size, pages.Count);
        stripPages = pages;
        Face.IsVisible = false;
        Strip.IsVisible = true;
        Card.BackgroundColor = Colors.Transparent;
        // Each page button has its own glass edge; the card is outlined only when picked in the designer.
        Card.SetBinding(Border.StrokeProperty, static (TileState t) => t.StripOutline);
        Card.Padding = 0;
        Card.StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 };

        // Spaced as the page's grid is, so each page lines up with the buttons around the tile.
        var spacing = TileGridSpacing();
        Strip.Children.Clear();
        Strip.RowDefinitions.Clear();
        Strip.ColumnDefinitions.Clear();
        Strip.RowSpacing = Strip.ColumnSpacing = spacing;
        for (var c = 0; c < strip.Columns; c++) Strip.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        for (var r = 0; r < strip.Rows; r++) Strip.RowDefinitions.Add(new RowDefinition(GridLength.Star));

        var mine = pages.FirstOrDefault(p => p.Tiles.Contains(tile));
        for (var i = 0; i < strip.Shown + (strip.More ? 1 : 0); i++)
        {
            var item = i < strip.Shown ? PageButton(pages[i], ReferenceEquals(pages[i], mine), tile.Accent) : MoreButton();
            Grid.SetColumn(item, i % strip.Columns);
            Grid.SetRow(item, i / strip.Columns);
            Strip.Children.Add(item);
        }
    }

    double TileGridSpacing()
    {
        for (var e = Parent; e is not null; e = e.Parent)
            if (e is TileGrid grid) return grid.Spacing;
        return 12;
    }

    /// <summary>How many cells each page's button covers: the more, the bigger its icon and title.</summary>
    int ItemCells => strip is { } s ? s.ItemWidth * s.ItemHeight : 1;

    /// <summary>A page as a button: its icon and title, lit in the tile's colour on the page the tile is on.</summary>
    View PageButton(PageState page, bool current, Color accent)
    {
        var icon = new IconView
        {
            Size = ItemCells >= 4 ? 36 : ItemCells >= 2 ? 30 : 26,
            Color = current ? Theme.Soft(accent) : Theme.TextSecondary,
            HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
        };
        icon.SetBinding(IconView.IconProperty, static (PageState p) => p.Icon, source: page);
        var title = new Label
        {
            FontSize = ItemCells >= 4 ? 16 : ItemCells >= 2 ? 14 : 11, TextColor = Theme.Text, LineBreakMode = LineBreakMode.TailTruncation,
            HorizontalTextAlignment = TextAlignment.Center, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
        };
        title.SetBinding(Label.TextProperty, static (PageState p) => p.Title, source: page);
        return Item(icon, title, current ? Theme.GlassTint(accent) : Theme.Glass);
    }

    View MoreButton() => Item(
        new IconView
        {
            Icon = "dots-horizontal", Size = 26, Color = Theme.TextSecondary,
            HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
        },
        new Label { Text = "More", FontSize = 11, TextColor = Theme.Text, HorizontalOptions = LayoutOptions.Center },
        Theme.Glass);

    /// <summary>Icon above title, or beside it on a button wider than it is tall.</summary>
    View Item(View icon, Label title, Color background)
    {
        var wide = strip is { } s && s.ItemWidth > s.ItemHeight;
        View content = wide
            ? new HorizontalStackLayout { Spacing = 10, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, Children = { icon, title } }
            : new VerticalStackLayout { Spacing = 2, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, Children = { icon, title } };
        return new Border
        {
            StrokeThickness = 1,
            Stroke = Theme.GlassEdge,
            BackgroundColor = background,
            Padding = new Thickness(4),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
            Content = content,
        };
    }

    /// <summary>Where the last tap landed on the card, to tell which page of a strip it was on.</summary>
    Point? tapAt;

    /// <summary>
    /// The drag property saying which of a dragged tile's cells it was picked up by, as a
    /// <see cref="EchoPanel.Core.GridCell"/> counted from its top-left: the tile lands with that cell under the pointer.
    /// </summary>
    public const string GrabbedCell = "echopanel.grabbed";

    /// <summary>
    /// In the designer a tile can be dragged to another place, and things can be dropped on it. Only
    /// there: on the Show a long press is a hold, and must stay one. A tile may be dropped on itself,
    /// a cell or more along, which moves it by that much: that is how one is nudged into the middle.
    /// </summary>
    void AllowDragging()
    {
        if (draggable || FindPanel() is not { EditMode: true }) return;
        draggable = true;
        var drag = new DragGestureRecognizer();
        drag.DragStarting += (_, e) =>
        {
            if (BindingContext is not TileState tile) { e.Cancel = true; return; }
            e.Data.Properties[DraggedTile] = tile;
            e.Data.Properties[GrabbedCell] = CellAt(e.GetPosition(Card));
            e.Data.Text = tile.Label;
        };
        var drop = new DropGestureRecognizer { AllowDrop = true };
        drop.DragOver += (_, e) =>
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            if (!IsThisTile(e.Data.Properties)) Card.Scale = 0.93;
        };
        drop.DragLeave += (_, _) => Card.Scale = 1;
        drop.Drop += (_, e) =>
        {
            Card.Scale = 1;
            if (BindingContext is not TileState target) return;
            var properties = e.Data.Properties.ToDictionary(p => p.Key, p => p.Value);
            FindPanel()?.OnTileDropped(new TileDrop(target, properties, CellAt(e.GetPosition(Card))));
        };
        Card.GestureRecognizers.Add(drag);
        Card.GestureRecognizers.Add(drop);
    }

    bool IsThisTile(DataPackagePropertySet properties) =>
        properties.TryGetValue(DraggedTile, out var dragged) && ReferenceEquals(dragged, BindingContext);

    /// <summary>Which of this tile's cells <paramref name="point"/> (on its card) is in, from its top-left; the first when unknown.</summary>
    EchoPanel.Core.GridCell CellAt(Point? point)
    {
        if (point is not { } p || Card.Width <= 0 || Card.Height <= 0) return new(0, 0);
        return new(
            Math.Clamp((int)(p.X / Card.Width * size.Width), 0, size.Width - 1),
            Math.Clamp((int)(p.Y / Card.Height * size.Height), 0, size.Height - 1));
    }

    /// <summary>How long a press lasts before it is a hold rather than a tap.</summary>
    static readonly TimeSpan HoldTime = TimeSpan.FromMilliseconds(450);

    /// <summary>How far a finger may wander and still be holding: further, and it is swiping between pages.</summary>
    const double HoldSlop = 14;

    IDispatcherTimer? holding;
    Point? pressedAt;
    bool held;

    /// <summary>
    /// Held, waiting for the finger to lift before the tile's sheet opens: opened while the finger is
    /// still down, the sheet takes its release as a tap of its own (on Android), and sets a level.
    /// </summary>
    TileState? opening;

    /// <summary>
    /// Android reports a tap about 30 ms after the finger lands, before it can be known whether the
    /// press will become a hold. On a tile that can be held, that tap waits here for the finger to
    /// lift, and is dropped if it was held or slid away.
    /// </summary>
    bool tapWaiting;

    void OnPressed(object? sender, PointerEventArgs e)
    {
        held = false;
        tapWaiting = false;
        pressedAt = e.GetPosition(this);
        if (BindingContext is not TileState { Dimmable: true } || FindPanel() is not { EditMode: false }) return;
        holding ??= Dispatcher.CreateTimer();
        holding.IsRepeating = false;
        holding.Interval = HoldTime;
        holding.Tick -= OnHeld;
        holding.Tick += OnHeld;
        holding.Start();
    }

    void OnMoved(object? sender, PointerEventArgs e)
    {
        if (pressedAt is not { } start || e.GetPosition(this) is not { } now) return;
        if (Math.Abs(now.X - start.X) > HoldSlop || Math.Abs(now.Y - start.Y) > HoldSlop)
        {
            holding?.Stop();
            tapWaiting = false; // a swipe between pages, not a tap
        }
    }

    void OnReleased(object? sender, PointerEventArgs e)
    {
        holding?.Stop();
        pressedAt = null;
        if (opening is not null) Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(120), OpenHeld);
        if (tapWaiting && !held && BindingContext is TileState tile)
        {
            tapWaiting = false;
            Work(tile);
        }
        tapWaiting = false;
    }

    async void OnHeld(object? sender, EventArgs e)
    {
        if (BindingContext is not TileState tile) return;
        held = true;
        opening = tile;
        // Should the release never be reported, open anyway.
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(1500), OpenHeld);
        await Card.ScaleToAsync(0.96, 90, Easing.CubicOut);
        _ = Card.ScaleToAsync(1, 160, Easing.SpringOut);
    }

    void OpenHeld()
    {
        if (opening is not { } tile) return;
        opening = null;
        FindPanel()?.OnTileHeld(tile);
    }

    void OnTapped(object? sender, TappedEventArgs e)
    {
        if (BindingContext is not TileState tile) return;
        tapAt = e.GetPosition(Card);
        // The end of a hold is not a tap as well.
        if (held)
        {
            held = false;
            return;
        }
        // The finger is still down on a tile that could yet be held: decide when it lifts.
        if (pressedAt is not null && holding?.IsRunning == true)
        {
            tapWaiting = true;
            return;
        }
        Work(tile);
    }

    async void Work(TileState tile)
    {
        // A page on a Pages strip: that page's button presses in, not the whole tile, and the panel goes there.
        if (strip is { } shown && FindPanel() is { EditMode: false } showing)
        {
            if (shown.At(CellAt(tapAt)) is not { } place || Strip.Children.ElementAtOrDefault(place) is not View item) return;
            await item.ScaleToAsync(0.92, 70, Easing.CubicOut);
            _ = item.ScaleToAsync(1, 160, Easing.SpringOut);
            if (place < shown.Shown) showing.ShowPage(stripPages[place].Definition.Id);
            else showing.OnPagesRequested(tile);
            return;
        }

        // A quick press-in and spring back, so a tap on glass feels like it landed.
        await Card.ScaleToAsync(0.94, 70, Easing.CubicOut);
        _ = Card.ScaleToAsync(1, 160, Easing.SpringOut);

        // In the designer a tap picks the tile to edit rather than working it.
        var panel = FindPanel();
        if (panel is { EditMode: true })
        {
            panel.OnTileTapped(tile);
            return;
        }
        // The Pages tile as a button: the panel lists the pages to choose from.
        if (tile.Definition.ShowsPages)
        {
            panel?.OnPagesRequested(tile);
            return;
        }

        // A page tile goes to its page, on the panel itself; there is nothing to run.
        if (tile.Definition.GoToPage is { } page)
        {
            panel?.ShowPage(page);
            return;
        }

        // A voice tile listens, on the panel itself.
        if (tile.Definition.Voice is not null)
        {
            panel?.OnTileListen(tile);
            return;
        }

        // Nothing to do now (no meeting to mute): the press shows it was felt, and that's all.
        if (tile.Unavailable) return;

        // Leaving a meeting asks first; the panel runs it once the answer is yes.
        if (tile.Definition.Confirm && panel is not null)
        {
            panel.OnTileConfirm(tile);
            return;
        }

        // The Show runs the service, or asks the PC to; the answer then sets the state. The change below
        // shows the tap landed in the meantime, and stands alone for a tile linked to nothing.
        if (tile.Definition.TapService is not null || tile.Definition.RunsOnPc) panel?.OnTileWorked(tile);

        switch (tile.Kind)
        {
            case TileKind.Toggle:
                tile.IsOn = !tile.IsOn;
                break;
            case TileKind.Action:
                // A scene is run, not held: light up for a moment, then go back.
                tile.IsOn = true;
                await Task.Delay(900);
                tile.IsOn = false;
                break;
        }
    }

    PanelView? FindPanel()
    {
        for (var e = Parent; e is not null; e = e.Parent)
            if (e is PanelView panel) return panel;
        return null;
    }
}
