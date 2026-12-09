namespace EchoPanel.Core;

/// <summary>
/// Tiles that take the panel to another page of its layout. Unlike everything in the catalog a page
/// belongs to the layout, so these tiles are filled in from the layout rather than from the catalog,
/// and work on the panel alone, with no PC and no Home Assistant. There are two:
/// <list type="bullet">
/// <item>a page tile, naming its page in <see cref="TileDefinition.Uses"/> ("page:" and the page's id),
/// drawn with the page's title and icon, which goes to that page;</item>
/// <item>the Pages tile ("pages"), which shows every page: as a button, a tap opens a list of them; at
/// any bigger size it draws them as buttons itself, one to a cell.</item>
/// </list>
/// </summary>
public static class PageJumps
{
    const string Prefix = "page:";

    /// <summary>What the Pages tile uses.</summary>
    public const string PagesUses = "pages";

    /// <summary>The icon of a page that hasn't chosen one, and of the tiles that go to it.</summary>
    public const string Icon = "arrow-right-circle";

    /// <summary>The icon of a home page that hasn't chosen one.</summary>
    public const string HomeIcon = "home";

    public const string PagesIcon = "view-grid";
    public const string Accent = Accents.Teal;

    /// <summary>What a tile that goes to <paramref name="pageId"/> uses.</summary>
    public static string UsesFor(string pageId) => Prefix + pageId;

    /// <summary>The page a tile goes to, from what it uses; null when it is not a page tile.</summary>
    public static string? PageOf(string? uses) =>
        uses is not null && uses.StartsWith(Prefix, StringComparison.Ordinal) && uses.Length > Prefix.Length ? uses[Prefix.Length..] : null;

    public static bool IsJump(string? uses) => PageOf(uses) is not null;

    public static bool IsPages(string? uses) => uses == PagesUses;

    /// <summary>A tile filled in from the layout rather than the catalog: a page tile or the Pages tile.</summary>
    public static bool IsLayoutTile(string? uses) => IsJump(uses) || IsPages(uses);

    /// <summary>
    /// The icon a page is shown by: its own, or a house for a home page, a tab for a tab of it
    /// (<paramref name="tab"/>, <see cref="HomeTabs"/>) and an arrow for any other.
    /// </summary>
    public static string IconOf(PageDefinition page, bool tab = false) =>
        !string.IsNullOrWhiteSpace(page.Icon) ? page.Icon
        : page.Style != PageStyle.Home ? Icon
        : tab ? HomeTabs.Icon : HomeIcon;

    /// <summary>The icon a page of <paramref name="layout"/> is shown by, a tab's default if it is a tab.</summary>
    public static string IconOf(PanelLayout layout, PageDefinition page)
    {
        var index = layout.Pages.ToList().FindIndex(p => p.Id == page.Id);
        return IconOf(page, HomeTabs.IsTab(layout.Pages, index));
    }

    /// <summary>The page in <paramref name="layout"/> a tile goes to; null when it is not a page tile or the page is gone.</summary>
    public static PageDefinition? Target(string? uses, PanelLayout layout) =>
        PageOf(uses) is { } id ? layout.Pages.FirstOrDefault(p => p.Id == id) : null;

    /// <summary>
    /// The tile as the panel draws it. A page tile has its page's title and icon and the page to go
    /// to; the Pages tile says it shows the pages. Null when it is neither, or its page is gone.
    /// </summary>
    public static TileDefinition? Resolve(TileDefinition tile, PanelLayout layout)
    {
        if (IsPages(tile.Uses))
            return Plain(tile) with { Label = "Pages", Icon = PagesIcon, ShowsPages = true };
        return Target(tile.Uses, layout) is { } page ? Plain(tile) with { Label = page.Title, Icon = IconOf(layout, page), GoToPage = page.Id } : null;
    }

    static TileDefinition Plain(TileDefinition tile) => tile with
    {
        Accent = Accent, Kind = TileKind.Action, OnText = null, OffText = null, EntityId = null, TapService = null,
        TapEntityId = null, RunsOnPc = false, Confirm = false, GoToPage = null, ShowsPages = false,
    };
}

/// <summary>
/// How a Pages tile bigger than a button lays out its pages: each one a button of
/// <see cref="ItemWidth"/> × <see cref="ItemHeight"/> cells, <see cref="Columns"/> across and
/// <see cref="Rows"/> down, filling across first. With more pages than cells, the last place is
/// "More", which opens the list.
/// </summary>
public sealed record PageStrip(int ItemWidth, int ItemHeight, int Columns, int Rows, int Shown, bool More)
{
    /// <summary>
    /// The biggest buttons that still fit every page; between two shapes of the same size the squarer,
    /// then the one that puts the pages in a line along the tile's long side, so a wide tile reads as a
    /// row of pages and a tall one as a column.
    /// </summary>
    public static PageStrip For(TileSize size, int pages)
    {
        var spans = (int[])[1, 2, 4];
        var best = spans.Where(w => w <= size.Width && size.Width % w == 0)
            .SelectMany(_ => spans.Where(h => h <= size.Height && size.Height % h == 0), (w, h) => (w, h))
            .Where(s => (size.Width / s.w) * (size.Height / s.h) >= pages)
            .OrderByDescending(s => s.w * s.h)
            .ThenBy(s => Math.Abs(s.w - s.h))
            .ThenBy(s => size.Width >= size.Height ? size.Height / s.h : size.Width / s.w)
            .Select(s => (Found: true, s.w, s.h))
            .FirstOrDefault();
        if (best.Found) return new(best.w, best.h, size.Width / best.w, size.Height / best.h, pages, false);
        var cells = size.Width * size.Height;
        return new(1, 1, size.Width, size.Height, cells - 1, true);
    }

    /// <summary>
    /// Which place a cell of the tile (from its top-left) is in, counted across then down: below
    /// <see cref="Shown"/> a page, at <see cref="Shown"/> "More" when there is one; null for an empty place.
    /// </summary>
    public int? At(GridCell cell)
    {
        var place = cell.Row / ItemHeight * Columns + cell.Column / ItemWidth;
        return place < Shown + (More ? 1 : 0) ? place : null;
    }
}
