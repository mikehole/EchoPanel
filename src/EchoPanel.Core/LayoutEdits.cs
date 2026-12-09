namespace EchoPanel.Core;

/// <summary>
/// The designer's edits, each returning a new layout and leaving the old one as it was. They keep
/// to <see cref="LayoutRules"/>: an edit that would break a rule returns null instead.
/// </summary>
public static class LayoutEdits
{
    public static IEnumerable<string> Ids(this PanelLayout layout) =>
        layout.Pages.SelectMany(p => p.Tiles.Select(t => t.Id).Prepend(p.Id));

    /// <summary>
    /// A new grid page after <paramref name="after"/>, its index <paramref name="after"/> + 1; or, when
    /// that is the home page or among its tabs, after the last tab, since a grid page there would cut
    /// the tabs after it off from the home page.
    /// </summary>
    public static PanelLayout AddPage(this PanelLayout layout, int after, string title = "New page")
    {
        var page = new PageDefinition { Id = LayoutRules.NewId("page", layout.Ids()), Title = title };
        var at = Math.Clamp(after + 1, 0, layout.Pages.Count);
        at = Math.Max(at, HomeTabs.Count(layout.Pages));
        return layout with { Pages = layout.Pages.Insert(at, page) };
    }

    /// <summary>
    /// A new tab of the home page (<see cref="HomeTabs"/>): an empty home-style page after
    /// <paramref name="after"/> when that is the home page or a tab, else after the last tab. Null when
    /// the first page isn't a home page, so there is nothing for it to be a tab of, or it has all the
    /// tabs it can (<see cref="HomeTabs.Max"/>).
    /// </summary>
    public static PanelLayout? AddTab(this PanelLayout layout, int after, string title = "New tab")
    {
        if (!HomeTabs.HasRoom(layout.Pages)) return null;
        var homes = HomeTabs.Count(layout.Pages);
        var page = new PageDefinition { Id = LayoutRules.NewId("page", layout.Ids()), Title = title, Style = PageStyle.Home };
        var at = after >= 0 && after < homes ? after + 1 : homes;
        return layout with { Pages = layout.Pages.Insert(at, page) };
    }

    /// <summary>
    /// Null when it is the last page: a panel always has one. Tiles elsewhere that went to the page
    /// go with it; the tiles left keep their places.
    /// </summary>
    public static PanelLayout? DeletePage(this PanelLayout layout, int index)
    {
        if (layout.Pages.Count <= 1) return null;
        var gone = layout.Pages[index].Id;
        return layout with
        {
            Pages = layout.Pages.RemoveAt(index)
                .Select(p => p.Tiles.Any(t => PageJumps.PageOf(t.Uses) == gone) ? p with { Tiles = p.Tiles.Where(t => PageJumps.PageOf(t.Uses) != gone).ToList() } : p)
                .ToList(),
        };
    }

    /// <summary>Moves a page by <paramref name="by"/> places. Null if that moves it off the end, moves the
    /// home page from first place, or moves a tab among the pages or a page among the tabs.</summary>
    public static PanelLayout? MovePage(this PanelLayout layout, int index, int by)
    {
        var to = index + by;
        if (to < 0 || to >= layout.Pages.Count || by == 0) return null;
        if (layout.Pages[0].Style == PageStyle.Home && (index == 0 || to == 0)) return null;
        var moved = layout.Pages.Move(index, to);
        if (!HomeTabs.InOrder(moved) || HomeTabs.Count(moved) != HomeTabs.Count(layout.Pages)) return null;
        return layout with { Pages = moved };
    }

    /// <summary>
    /// Null when the change would break a rule: a home page that isn't first or a tab straight after
    /// the home page, a home page made a grid page while it has tabs, or a tile that fits nowhere on
    /// the page's grid. Every tile's place is written in as it will be drawn
    /// (<see cref="PageGrid.Settle"/>), so what is saved is what the panel shows.
    /// </summary>
    public static PanelLayout? UpdatePage(this PanelLayout layout, int index, Func<PageDefinition, PageDefinition> change)
    {
        var page = change(layout.Pages[index]);
        if (PageGrid.Settle(page) is not { } settled) return null;
        var pages = layout.Pages.SetAt(index, settled);
        if (page.Style != layout.Pages[index].Style && !HomeTabs.InOrder(pages)) return null;
        if (page.Style == PageStyle.Home && !LayoutRules.MayBeHome(pages, index)) return null;
        return layout with { Pages = pages };
    }

    /// <summary>
    /// A new tile using <paramref name="uses"/>, tile-sized where there is room and a button where
    /// only a button's space is left. Dropped on cell <paramref name="at"/>: a tile there if one fits
    /// with its top-left cell there, else a button on that very cell, else wherever there is room.
    /// Null when the page has no free cell at all.
    /// </summary>
    public static PanelLayout? AddTile(this PanelLayout layout, int pageIndex, out string tileId, string? uses = null, string label = "New tile", GridCell? at = null)
    {
        tileId = LayoutRules.NewId("tile", layout.Ids());
        var page = layout.Pages[pageIndex];
        var (columns, rows) = PageGrid.Size(page.Style);
        var size = TileSize.Tile;
        GridCell? cell = null;
        if (at is { } dropped)
        {
            var spot = PageGrid.KeepOn(dropped, TileSize.Tile, columns, rows);
            if (PageGrid.Fits(page, spot, TileSize.Tile)) cell = spot;
            else if (PageGrid.Fits(page, dropped, TileSize.Button)) (cell, size) = (dropped, TileSize.Button);
        }
        if (cell is null && !PageGrid.HasRoom(page, TileSize.Tile)) size = TileSize.Button;

        var tile = new TileDefinition { Id = tileId, Label = label, Icon = "gesture-tap", Uses = uses, Column = cell?.Column, Row = cell?.Row }.Sized(size);
        return layout.UpdatePage(pageIndex, p => p with { Tiles = [.. p.Tiles, tile] });
    }

    /// <summary>The tile at <paramref name="size"/>; a tile's own 2 × 2 is written as no size, as a layout from before sizes has it.</summary>
    public static TileDefinition Sized(this TileDefinition tile, TileSize size) => tile with
    {
        Width = size.Width == TileSize.Tile.Width ? null : size.Width,
        Height = size.Height == TileSize.Tile.Height ? null : size.Height,
    };

    public static PanelLayout DeleteTile(this PanelLayout layout, int pageIndex, string tileId) =>
        layout.UpdatePage(pageIndex, p => p with { Tiles = p.Tiles.Where(t => t.Id != tileId).ToList() })!;

    /// <summary>
    /// Moves a tile so its top-left cell is <paramref name="to"/>, on any column or row, kept on the grid.
    /// A tile in the way takes the moved tile's old place, lined up for its own size (<see cref="PageGrid.Snap"/>),
    /// if it fits there, as dropping one tile on another swaps them,
    /// and otherwise the first free cell. Null when it wouldn't move, or something then fits nowhere.
    /// </summary>
    public static PanelLayout? MoveTileTo(this PanelLayout layout, int pageIndex, string tileId, GridCell to)
    {
        var page = layout.Pages[pageIndex];
        var placed = PageGrid.Place(page);
        if (placed.FirstOrDefault(p => p.Tile.Id == tileId) is not { Tile: not null } mover) return null;
        var (columns, rows) = PageGrid.Size(page.Style);
        var at = PageGrid.KeepOn(to, new TileSize(mover.Width, mover.Height), columns, rows);
        if (at == mover.Cell) return null;

        var moved = mover with { Column = at.Column, Row = at.Row };
        bool InTheWay(Placement p) => p.Tile.Id != tileId && Overlap(p, moved);
        var tiles = new List<TileDefinition> { mover.Tile with { Column = at.Column, Row = at.Row } };
        tiles.AddRange(placed.Where(p => p.Tile.Id != tileId && !InTheWay(p)).Select(p => p.Tile with { Column = p.Column, Row = p.Row }));
        tiles.AddRange(placed.Where(InTheWay).Select(p =>
        {
            var back = PageGrid.Snap(mover.Cell, new TileSize(p.Width, p.Height), columns, rows);
            return p.Tile with { Column = back.Column, Row = back.Row };
        }));
        return layout.UpdatePage(pageIndex, p => p with { Tiles = tiles });
    }

    /// <summary>
    /// Makes a tile <paramref name="size"/>, growing right and down from where it is, or back from the
    /// edge where there isn't room. Tiles it now covers move to the first free cells. Null when the
    /// size is the same, or something then fits nowhere.
    /// </summary>
    public static PanelLayout? ResizeTile(this PanelLayout layout, int pageIndex, string tileId, TileSize size)
    {
        var page = layout.Pages[pageIndex];
        var placed = PageGrid.Place(page);
        if (placed.FirstOrDefault(p => p.Tile.Id == tileId) is not { Tile: not null } tile) return null;
        if (PageGrid.SizeOf(tile.Tile) == size) return null;
        var (columns, rows) = PageGrid.Size(page.Style);
        var at = PageGrid.KeepOn(tile.Cell, size, columns, rows);
        var tiles = new List<TileDefinition> { (tile.Tile with { Column = at.Column, Row = at.Row }).Sized(size) };
        tiles.AddRange(placed.Where(p => p.Tile.Id != tileId).Select(p => p.Tile with { Column = p.Column, Row = p.Row }));
        return layout.UpdatePage(pageIndex, p => p with { Tiles = tiles });
    }

    static bool Overlap(Placement a, Placement b) =>
        a.Column < b.Column + b.Width && b.Column < a.Column + a.Width && a.Row < b.Row + b.Height && b.Row < a.Row + a.Height;

    public static PanelLayout UpdateTile(this PanelLayout layout, int pageIndex, string tileId, Func<TileDefinition, TileDefinition> change) =>
        layout.UpdatePage(pageIndex, p => p with { Tiles = p.Tiles.Select(t => t.Id == tileId ? change(t) : t).ToList() })!;

    static List<T> Insert<T>(this IReadOnlyList<T> list, int at, T item) { var l = list.ToList(); l.Insert(at, item); return l; }
    static List<T> RemoveAt<T>(this IReadOnlyList<T> list, int at) { var l = list.ToList(); l.RemoveAt(at); return l; }
    static List<T> SetAt<T>(this IReadOnlyList<T> list, int at, T item) { var l = list.ToList(); l[at] = item; return l; }
    static List<T> Move<T>(this IReadOnlyList<T> list, int from, int to) { var l = list.ToList(); var x = l[from]; l.RemoveAt(from); l.Insert(to, x); return l; }
}
