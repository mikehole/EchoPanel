using EchoPanel.Core;

namespace EchoPanel.UI.Views;

public partial class TileView : ContentView
{
    /// <summary>The drag property a tile carries when it is dragged in the designer: its <see cref="TileState"/>.</summary>
    public const string DraggedTile = "echopanel.tile";

    public TileView()
    {
        InitializeComponent();
        Loaded += (_, _) => AllowDragging();
    }

    bool draggable;

    /// <summary>
    /// The tile's size on the grid. A button is its icon alone, centred, the colour of its card
    /// saying whether it is on; a large tile has a bigger icon and type, and a tall or wide one a
    /// little bigger, so the extra room reads as a bigger tile rather than an emptier one.
    /// </summary>
    public TileSize Size
    {
        get => size;
        set
        {
            size = value;
            var button = value == TileSize.Button;
            LabelText.IsVisible = StateText.IsVisible = !button;
            IconText.HorizontalOptions = button ? LayoutOptions.Center : LayoutOptions.Start;
            IconText.VerticalOptions = button ? LayoutOptions.Center : LayoutOptions.Start;
            Grid.SetRowSpan(IconText, button ? 3 : 1);
            Card.Padding = button ? new Thickness(4) : new Thickness(14, 12);
            Card.StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = button ? 12 : 16 };

            var scale = value == TileSize.Large ? 1.6 : value == TileSize.Tile || button ? 1.0 : 1.25;
            IconText.FontSize = 30 * scale;
            LabelText.FontSize = 15 * Math.Min(scale, 1.35);
            StateText.FontSize = 13 * Math.Min(scale, 1.35);
        }
    }

    TileSize size = TileSize.Tile;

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
        // A page tile goes to its page, on the panel itself; there is nothing to run.
        if (tile.Definition.GoToPage is { } page)
        {
            panel?.ShowPage(page);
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
