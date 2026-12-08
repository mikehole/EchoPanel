using EchoPanel.Models;

namespace EchoPanel.Views;

/// <summary>Lays a page's tiles out in a fixed grid, filling rows left to right.</summary>
public sealed class TileGrid : ContentView
{
    public static readonly BindableProperty TilesProperty = BindableProperty.Create(
        nameof(Tiles), typeof(IReadOnlyList<Tile>), typeof(TileGrid), propertyChanged: (b, _, _) => ((TileGrid)b).Build());
    public static readonly BindableProperty ColumnsProperty = BindableProperty.Create(
        nameof(Columns), typeof(int), typeof(TileGrid), 4, propertyChanged: (b, _, _) => ((TileGrid)b).Build());
    public static readonly BindableProperty RowsProperty = BindableProperty.Create(
        nameof(Rows), typeof(int), typeof(TileGrid), 2, propertyChanged: (b, _, _) => ((TileGrid)b).Build());

    public IReadOnlyList<Tile>? Tiles { get => (IReadOnlyList<Tile>?)GetValue(TilesProperty); set => SetValue(TilesProperty, value); }
    public int Columns { get => (int)GetValue(ColumnsProperty); set => SetValue(ColumnsProperty, value); }
    public int Rows { get => (int)GetValue(RowsProperty); set => SetValue(RowsProperty, value); }
    public double Spacing { get; set; } = 12;

    void Build()
    {
        var grid = new Grid { RowSpacing = Spacing, ColumnSpacing = Spacing };
        for (var c = 0; c < Columns; c++) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        for (var r = 0; r < Rows; r++) grid.RowDefinitions.Add(new RowDefinition(GridLength.Star));

        var tiles = Tiles ?? [];
        for (var i = 0; i < tiles.Count && i < Columns * Rows; i++)
        {
            var view = new TileView { BindingContext = tiles[i] };
            Grid.SetColumn(view, i % Columns);
            Grid.SetRow(view, i / Columns);
            grid.Children.Add(view);
        }
        Content = grid;
    }
}
