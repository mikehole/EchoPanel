namespace EchoPanel.Core;

/// <summary>
/// The designer's edits, each returning a new layout and leaving the old one as it was. They keep
/// to <see cref="LayoutRules"/>: an edit that would break a rule returns null instead.
/// </summary>
public static class LayoutEdits
{
    public static IEnumerable<string> Ids(this PanelLayout layout) =>
        layout.Pages.SelectMany(p => p.Tiles.Select(t => t.Id).Prepend(p.Id));

    /// <summary>A new grid page after <paramref name="after"/>; its index is <paramref name="after"/> + 1.</summary>
    public static PanelLayout AddPage(this PanelLayout layout, int after, string title = "New page")
    {
        var page = new PageDefinition { Id = LayoutRules.NewId("page", layout.Ids()), Title = title };
        var at = Math.Clamp(after + 1, 0, layout.Pages.Count);
        if (layout.Pages.Count > 0 && layout.Pages[0].Style == PageStyle.Home) at = Math.Max(at, 1);
        return layout with { Pages = layout.Pages.Insert(at, page) };
    }

    /// <summary>Null when it is the last page: a panel always has one.</summary>
    public static PanelLayout? DeletePage(this PanelLayout layout, int index) =>
        layout.Pages.Count <= 1 ? null : layout with { Pages = layout.Pages.RemoveAt(index) };

    /// <summary>Moves a page by <paramref name="by"/> places. Null if that moves it off the end or
    /// moves the home page from first place.</summary>
    public static PanelLayout? MovePage(this PanelLayout layout, int index, int by)
    {
        var to = index + by;
        if (to < 0 || to >= layout.Pages.Count || by == 0) return null;
        if (layout.Pages[0].Style == PageStyle.Home && (index == 0 || to == 0)) return null;
        return layout with { Pages = layout.Pages.Move(index, to) };
    }

    /// <summary>Null when the change would break a rule: a home page that isn't first, or a page
    /// holding more tiles than its style shows.</summary>
    public static PanelLayout? UpdatePage(this PanelLayout layout, int index, Func<PageDefinition, PageDefinition> change)
    {
        var page = change(layout.Pages[index]);
        if (page.Style == PageStyle.Home && !LayoutRules.MayBeHome(index)) return null;
        if (page.Tiles.Count > LayoutRules.Capacity(page.Style)) return null;
        return layout with { Pages = layout.Pages.SetAt(index, page) };
    }

    /// <summary>
    /// A new tile using <paramref name="uses"/>, at <paramref name="at"/> on the page (the tile there and
    /// those after it move along) or at the end; null when the page is full.
    /// </summary>
    public static PanelLayout? AddTile(this PanelLayout layout, int pageIndex, out string tileId, string? uses = null, string label = "New tile", int? at = null)
    {
        tileId = LayoutRules.NewId("tile", layout.Ids());
        var tile = new TileDefinition { Id = tileId, Label = label, Icon = "gesture-tap", Uses = uses };
        return layout.UpdatePage(pageIndex, p => p with { Tiles = p.Tiles.Insert(Math.Clamp(at ?? p.Tiles.Count, 0, p.Tiles.Count), tile) });
    }

    public static PanelLayout DeleteTile(this PanelLayout layout, int pageIndex, string tileId) =>
        layout.UpdatePage(pageIndex, p => p with { Tiles = p.Tiles.Where(t => t.Id != tileId).ToList() })!;

    /// <summary>Moves a tile by <paramref name="by"/> places on its page; null off either end.</summary>
    public static PanelLayout? MoveTile(this PanelLayout layout, int pageIndex, string tileId, int by)
    {
        var tiles = layout.Pages[pageIndex].Tiles;
        var from = tiles.IndexOf(tileId);
        var to = from + by;
        if (from < 0 || to < 0 || to >= tiles.Count || by == 0) return null;
        return layout.UpdatePage(pageIndex, p => p with { Tiles = tiles.Move(from, to) });
    }

    /// <summary>Moves a tile to place <paramref name="to"/> on its page, as dropping it on the tile there does; null when it wouldn't move.</summary>
    public static PanelLayout? MoveTileTo(this PanelLayout layout, int pageIndex, string tileId, int to)
    {
        var from = layout.Pages[pageIndex].Tiles.IndexOf(tileId);
        if (from < 0) return null;
        return layout.MoveTile(pageIndex, tileId, Math.Clamp(to, 0, layout.Pages[pageIndex].Tiles.Count - 1) - from);
    }

    public static PanelLayout UpdateTile(this PanelLayout layout, int pageIndex, string tileId, Func<TileDefinition, TileDefinition> change) =>
        layout.UpdatePage(pageIndex, p => p with { Tiles = p.Tiles.Select(t => t.Id == tileId ? change(t) : t).ToList() })!;

    static int IndexOf(this IReadOnlyList<TileDefinition> tiles, string id)
    {
        for (var i = 0; i < tiles.Count; i++) if (tiles[i].Id == id) return i;
        return -1;
    }

    static List<T> Insert<T>(this IReadOnlyList<T> list, int at, T item) { var l = list.ToList(); l.Insert(at, item); return l; }
    static List<T> RemoveAt<T>(this IReadOnlyList<T> list, int at) { var l = list.ToList(); l.RemoveAt(at); return l; }
    static List<T> SetAt<T>(this IReadOnlyList<T> list, int at, T item) { var l = list.ToList(); l[at] = item; return l; }
    static List<T> Move<T>(this IReadOnlyList<T> list, int from, int to) { var l = list.ToList(); var x = l[from]; l.RemoveAt(from); l.Insert(to, x); return l; }
}
