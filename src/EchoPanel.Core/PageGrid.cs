namespace EchoPanel.Core;

/// <summary>A cell of a page's grid, a button's space: its column and row, from 0 at the top left.</summary>
public readonly record struct GridCell(int Column, int Row);

/// <summary>A tile size in cells. A cell holds a button; a tile is 2 × 2 of them.</summary>
public readonly record struct TileSize(int Width, int Height)
{
    /// <summary>One cell: just an icon to press, four to a tile's space.</summary>
    public static readonly TileSize Button = new(1, 1);
    /// <summary>Half a tile high: the icon beside the name and state, two to a tile's space.</summary>
    public static readonly TileSize Short = new(2, 1);
    /// <summary>The tile as it has always been, and the size of one with no size given.</summary>
    public static readonly TileSize Tile = new(2, 2);
    public static readonly TileSize Wide = new(4, 2);
    public static readonly TileSize Tall = new(2, 4);
    public static readonly TileSize Large = new(4, 4);

    /// <summary>The sizes a tile may be, smallest first.</summary>
    public static readonly IReadOnlyList<TileSize> All = [Button, Short, Tile, Wide, Tall, Large];

    public string Name =>
        this == Button ? "Button" : this == Short ? "Short" : this == Tile ? "Tile" : this == Wide ? "Wide" : this == Tall ? "Tall" : this == Large ? "Large" : $"{Width} × {Height}";
}

/// <summary>Where a tile is drawn on its page's grid.</summary>
public readonly record struct Placement(TileDefinition Tile, int Column, int Row, int Width, int Height)
{
    public GridCell Cell => new(Column, Row);
    public bool Covers(GridCell cell) => cell.Column >= Column && cell.Column < Column + Width && cell.Row >= Row && cell.Row < Row + Height;
}

/// <summary>
/// The grid a page's tiles sit on, and where each tile is drawn, decided here so the designer and the
/// panel agree. A cell is a button's space; a tile covers 2 × 2 of them, and bigger ones more
/// (<see cref="TileSize"/>), from the cell it is placed on.
/// </summary>
public static class PageGrid
{
    /// <summary>
    /// The home page's grid beside the clock is 6 × 4 cells, three tiles by two; a grid page's is
    /// 8 × 4, four tiles by two.
    /// </summary>
    public static (int Columns, int Rows) Size(PageStyle style) => style == PageStyle.Home ? (6, 4) : (8, 4);

    /// <summary>
    /// A tile's size. Absent is a tile's 2 × 2, so a layout from before sizes draws as it did; a value
    /// outside 1–4 is read as 2 too, drawing a tile rather than nothing.
    /// </summary>
    public static TileSize SizeOf(TileDefinition tile) => new(Span(tile.Width), Span(tile.Height));

    static int Span(int? cells) => cells is >= 1 and <= 4 ? cells.Value : 2;

    /// <summary>
    /// Where each tile on <paramref name="tiles"/> is drawn, in the order given. A tile keeps its
    /// place when it is on the grid and clear of every tile placed before it; the rest then take,
    /// in order, the first free place where they fit (<see cref="FirstFree"/>). A tile that fits
    /// nowhere is left out.
    /// </summary>
    public static IReadOnlyList<Placement> Place(IReadOnlyList<TileDefinition> tiles, int columns, int rows)
    {
        var taken = new bool[columns, rows];
        var placed = new Placement?[tiles.Count];

        for (var i = 0; i < tiles.Count; i++)
        {
            var tile = tiles[i];
            if (tile.Column is not { } c || tile.Row is not { } r) continue;
            var size = SizeOf(tile);
            if (!Free(taken, c, r, size)) continue;
            Take(taken, c, r, size);
            placed[i] = new Placement(tile, c, r, size.Width, size.Height);
        }
        for (var i = 0; i < tiles.Count; i++)
        {
            if (placed[i] is not null) continue;
            var size = SizeOf(tiles[i]);
            if (FirstFree(taken, size) is not { } cell) continue;
            Take(taken, cell.Column, cell.Row, size);
            placed[i] = new Placement(tiles[i], cell.Column, cell.Row, size.Width, size.Height);
        }
        return placed.Where(p => p is not null).Select(p => p!.Value).ToList();
    }

    public static IReadOnlyList<Placement> Place(PageDefinition page)
    {
        var (columns, rows) = Size(page.Style);
        return Place(page.Tiles, columns, rows);
    }

    /// <summary>The cells of <paramref name="page"/> no tile covers, in reading order.</summary>
    public static IReadOnlyList<GridCell> FreeCells(PageDefinition page)
    {
        var (columns, rows) = Size(page.Style);
        var placed = Place(page);
        var free = new List<GridCell>();
        for (var r = 0; r < rows; r++)
            for (var c = 0; c < columns; c++)
                if (!placed.Any(p => p.Covers(new GridCell(c, r)))) free.Add(new GridCell(c, r));
        return free;
    }

    /// <summary>Whether a tile of <paramref name="size"/> would fit on the page with its top-left cell on <paramref name="cell"/>.</summary>
    public static bool Fits(PageDefinition page, GridCell cell, TileSize size)
    {
        var (columns, rows) = Size(page.Style);
        var taken = new bool[columns, rows];
        foreach (var p in Place(page)) Take(taken, p.Column, p.Row, new TileSize(p.Width, p.Height));
        return Free(taken, cell.Column, cell.Row, size);
    }

    /// <summary>Whether a tile of <paramref name="size"/> would fit somewhere on the page's free cells.</summary>
    public static bool HasRoom(PageDefinition page, TileSize size)
    {
        var (columns, rows) = Size(page.Style);
        var taken = new bool[columns, rows];
        foreach (var p in Place(page)) Take(taken, p.Column, p.Row, new TileSize(p.Width, p.Height));
        return FirstFree(taken, size) is not null;
    }

    /// <summary>
    /// <paramref name="cell"/> moved back from the edges as far as a tile of <paramref name="size"/>
    /// needs to stay on the grid. Where a tile is dropped or resized, this is all that is done to the
    /// place it was given: it goes exactly there, on any column, so it can be centred.
    /// </summary>
    public static GridCell KeepOn(GridCell cell, TileSize size, int columns, int rows) =>
        new(Math.Clamp(cell.Column, 0, Math.Max(0, columns - size.Width)), Math.Clamp(cell.Row, 0, Math.Max(0, rows - size.Height)));

    /// <summary>
    /// The cell a tile of <paramref name="size"/> lines up on near <paramref name="cell"/>, for a place the
    /// app picks rather than the person: a tile two or more cells across starts on an even column, and
    /// one two or more down on an even row, so tiles line up with each other and four buttons fill a
    /// tile's space; and it is kept on the grid.
    /// </summary>
    public static GridCell Snap(GridCell cell, TileSize size, int columns, int rows)
    {
        var c = size.Width >= 2 ? cell.Column - cell.Column % 2 : cell.Column;
        var r = size.Height >= 2 ? cell.Row - cell.Row % 2 : cell.Row;
        return new GridCell(Math.Clamp(c, 0, Math.Max(0, columns - size.Width)), Math.Clamp(r, 0, Math.Max(0, rows - size.Height)));
    }

    /// <summary>
    /// The page with every tile's place written in as it is drawn, in reading order, which is also
    /// the order an older panel draws them in. Null when a tile fits nowhere.
    /// </summary>
    public static PageDefinition? Settle(PageDefinition page)
    {
        var placed = Place(page);
        if (placed.Count < page.Tiles.Count) return null;
        return page with
        {
            Tiles = placed
                .OrderBy(p => p.Row).ThenBy(p => p.Column)
                .Select(p => p.Tile with { Column = p.Column, Row = p.Row })
                .ToList(),
        };
    }

    static bool Free(bool[,] taken, int column, int row, TileSize size)
    {
        if (column < 0 || row < 0 || column + size.Width > taken.GetLength(0) || row + size.Height > taken.GetLength(1)) return false;
        for (var c = column; c < column + size.Width; c++)
            for (var r = row; r < row + size.Height; r++)
                if (taken[c, r]) return false;
        return true;
    }

    static void Take(bool[,] taken, int column, int row, TileSize size)
    {
        for (var c = column; c < column + size.Width; c++)
            for (var r = row; r < row + size.Height; r++)
                taken[c, r] = true;
    }

    /// <summary>
    /// The first free place for <paramref name="size"/>, reading left to right and top to bottom:
    /// first among the places it would snap to (<see cref="Snap"/>), so tiles line up, and only then
    /// anywhere it fits.
    /// </summary>
    static GridCell? FirstFree(bool[,] taken, TileSize size)
    {
        for (var aligned = 1; aligned >= 0; aligned--)
            for (var r = 0; r < taken.GetLength(1); r++)
                for (var c = 0; c < taken.GetLength(0); c++)
                {
                    if (aligned == 1 && ((size.Width >= 2 && c % 2 != 0) || (size.Height >= 2 && r % 2 != 0))) continue;
                    if (Free(taken, c, r, size)) return new GridCell(c, r);
                }
        return null;
    }
}
