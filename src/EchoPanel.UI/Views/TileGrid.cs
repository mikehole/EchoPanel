using EchoPanel.Core;

namespace EchoPanel.UI.Views;

/// <summary>
/// Lays a page's tiles out on its grid, each on its own cell and as many cells as its size covers
/// (<see cref="PageGrid"/>): a cell is a button's space, a tile 2 × 2 of them. In the designer the
/// free cells show too, as places to drop a tile.
/// </summary>
public sealed class TileGrid : ContentView
{
    public static readonly BindableProperty TilesProperty = BindableProperty.Create(
        nameof(Tiles), typeof(IReadOnlyList<TileState>), typeof(TileGrid), propertyChanged: (b, _, _) => ((TileGrid)b).Build());
    public static readonly BindableProperty ColumnsProperty = BindableProperty.Create(
        nameof(Columns), typeof(int), typeof(TileGrid), 4, propertyChanged: (b, _, _) => ((TileGrid)b).Build());
    public static readonly BindableProperty RowsProperty = BindableProperty.Create(
        nameof(Rows), typeof(int), typeof(TileGrid), 2, propertyChanged: (b, _, _) => ((TileGrid)b).Build());

    public IReadOnlyList<TileState>? Tiles { get => (IReadOnlyList<TileState>?)GetValue(TilesProperty); set => SetValue(TilesProperty, value); }
    public int Columns { get => (int)GetValue(ColumnsProperty); set => SetValue(ColumnsProperty, value); }
    public int Rows { get => (int)GetValue(RowsProperty); set => SetValue(RowsProperty, value); }
    public double Spacing { get; set; } = 12;

    public TileGrid()
    {
        // Whether it is in the designer is known only once it is in a panel.
        Loaded += (_, _) => { if (FindPanel() is { EditMode: true } && !editing) { editing = true; Build(); } };
    }

    bool editing;

    void Build()
    {
        var grid = new Grid { RowSpacing = Spacing, ColumnSpacing = Spacing };
        for (var c = 0; c < Columns; c++) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        for (var r = 0; r < Rows; r++) grid.RowDefinitions.Add(new RowDefinition(GridLength.Star));

        var tiles = Tiles ?? [];
        var placed = PageGrid.Place(tiles.Select(t => t.Definition).ToList(), Columns, Rows);
        if (editing)
            for (var r = 0; r < Rows; r++)
                for (var c = 0; c < Columns; c++)
                {
                    var cell = new GridCell(c, r);
                    if (placed.Any(p => p.Covers(cell))) continue;
                    var free = FreeCell(cell);
                    Grid.SetColumn(free, c);
                    Grid.SetRow(free, r);
                    grid.Children.Add(free);
                }
        foreach (var p in placed)
        {
            var state = tiles.First(t => ReferenceEquals(t.Definition, p.Tile));
            var view = new TileView { BindingContext = state, Size = new TileSize(p.Width, p.Height) };
            Grid.SetColumn(view, p.Column);
            Grid.SetRow(view, p.Row);
            Grid.SetColumnSpan(view, p.Width);
            Grid.SetRowSpan(view, p.Height);
            grid.Children.Add(view);
        }
        Content = grid;
    }

    /// <summary>A free cell in the designer: a dashed outline that takes a drop.</summary>
    View FreeCell(GridCell cell)
    {
        var view = new Border
        {
            Stroke = Theme.TextMuted.WithAlpha(0.35f),
            StrokeThickness = 1.5,
            StrokeDashArray = [4, 4],
            BackgroundColor = Colors.Transparent,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
        };
        var drop = new DropGestureRecognizer { AllowDrop = true };
        drop.DragOver += (_, e) => { e.AcceptedOperation = DataPackageOperation.Copy; view.BackgroundColor = Theme.TextMuted.WithAlpha(0.15f); };
        drop.DragLeave += (_, _) => view.BackgroundColor = Colors.Transparent;
        drop.Drop += (_, e) =>
        {
            view.BackgroundColor = Colors.Transparent;
            var properties = e.Data.Properties.ToDictionary(p => p.Key, p => p.Value);
            FindPanel()?.OnCellDropped(new CellDrop(cell, properties));
        };
        view.GestureRecognizers.Add(drop);
        return view;
    }

    PanelView? FindPanel()
    {
        for (var e = Parent; e is not null; e = e.Parent)
            if (e is PanelView panel) return panel;
        return null;
    }
}
