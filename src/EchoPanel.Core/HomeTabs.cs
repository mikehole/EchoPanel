namespace EchoPanel.Core;

/// <summary>
/// The home page's tabs. The home page is the first page; any home-style pages straight after it are
/// its tabs: each a 6 × 4 grid of its own that slides up and down beside the same clock, picked from
/// the column of buttons by the clock, while every page after them is a page of its own, swiped to
/// sideways. A tab needs no field of its own, so a panel from before tabs draws one as another home
/// page in the row of pages, and its tiles are all still there.
/// </summary>
public static class HomeTabs
{
    /// <summary>The icon of a tab that hasn't chosen one.</summary>
    public const string Icon = "tab";

    /// <summary>
    /// The most grids beside the clock, the home page's own counting as the first: the home page and two
    /// tabs. A home-style page past them is not a tab but a second home page, as one after a grid page is.
    /// </summary>
    public const int Max = 3;

    /// <summary>
    /// How many of the first pages are the home page and its tabs: the home-style pages from the
    /// first on, at most <see cref="Max"/>. 1 for a home page with no tabs; 0 when the first page isn't a
    /// home page.
    /// </summary>
    public static int Count(IReadOnlyList<PageDefinition> pages)
    {
        var count = 0;
        while (count < pages.Count && count < Max && pages[count].Style == PageStyle.Home) count++;
        return count;
    }

    /// <summary>Whether the home page has room for another tab: it is a home page, with fewer than <see cref="Max"/> grids.</summary>
    public static bool HasRoom(IReadOnlyList<PageDefinition> pages)
    {
        var count = Count(pages);
        return count > 0 && count < Max;
    }

    /// <summary>Whether the page at <paramref name="index"/> is a tab of the home page: home-style, after it.</summary>
    public static bool IsTab(IReadOnlyList<PageDefinition> pages, int index) => index > 0 && index < Count(pages);

    /// <summary>
    /// Whether every home-style page is the home page or one of its tabs: none comes after a page of
    /// another style, where it would be a second home page in the row of pages.
    /// </summary>
    public static bool InOrder(IReadOnlyList<PageDefinition> pages) =>
        pages.Skip(Count(pages)).All(p => p.Style != PageStyle.Home);

    /// <summary>
    /// The layout with every home-style page that is neither the home page nor one of its tabs made a
    /// grid page, as a layout saved with more tabs than <see cref="Max"/> has: drawn as a second home
    /// page it would bring a clock of its own and a house among the page buttons. Its tiles all fit,
    /// since a grid page's grid is the home page's and two columns more. The same layout when there is
    /// nothing to change.
    /// </summary>
    public static PanelLayout Settle(PanelLayout layout)
    {
        if (InOrder(layout.Pages)) return layout;
        var homes = Count(layout.Pages);
        return layout with
        {
            Pages = layout.Pages.Select((p, i) => i >= homes && p.Style == PageStyle.Home ? p with { Style = PageStyle.Grid } : p).ToList(),
        };
    }
}
