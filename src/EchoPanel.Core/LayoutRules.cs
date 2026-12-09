namespace EchoPanel.Core;

/// <summary>What a layout may hold, decided once here so the designer and the panel agree.</summary>
public static class LayoutRules
{
    /// <summary>
    /// Whether the page at <paramref name="pageIndex"/> may be home-style: the first page, the one the
    /// panel returns to, or a tab of it, which comes straight after it or another tab (<see cref="HomeTabs"/>).
    /// </summary>
    public static bool MayBeHome(IReadOnlyList<PageDefinition> pages, int pageIndex) =>
        pageIndex == 0 || HomeTabs.Count(pages) >= pageIndex;

    /// <summary>A new id that no page or tile in the layout has yet, such as "tile-3f9a2c".</summary>
    public static string NewId(string prefix, IEnumerable<string> taken)
    {
        var used = taken.ToHashSet(StringComparer.Ordinal);
        string id;
        do id = $"{prefix}-{Guid.NewGuid():N}"[..(prefix.Length + 7)];
        while (used.Contains(id));
        return id;
    }

    /// <summary>The problems with a layout, none when the panel can draw it as designed.</summary>
    public static IReadOnlyList<string> Problems(PanelLayout layout)
    {
        var problems = new List<string>();
        if (layout.Pages.Count == 0) problems.Add("The layout has no pages.");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var homes = HomeTabs.Count(layout.Pages);
        for (var i = 0; i < layout.Pages.Count; i++)
        {
            var page = layout.Pages[i];
            if (!ids.Add(page.Id)) problems.Add($"Page id '{page.Id}' is used twice.");
            if (page.Style == PageStyle.Home && i >= homes)
                problems.Add($"'{page.Title}' is a home page but isn't first, or one of the {HomeTabs.Max - 1} tabs straight after the home page.");
            var left = page.Tiles.Count - PageGrid.Place(page).Count;
            if (left > 0)
                problems.Add($"'{page.Title}' has more tiles than its grid holds: {left} {(left == 1 ? "doesn't" : "don't")} fit.");
            foreach (var tile in page.Tiles)
                if (!ids.Add(tile.Id)) problems.Add($"Tile id '{tile.Id}' is used twice.");
        }
        return problems;
    }
}
