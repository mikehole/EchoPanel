namespace EchoPanel.Core;

/// <summary>What a layout may hold, decided once here so the designer and the panel agree.</summary>
public static class LayoutRules
{
    /// <summary>How many tiles a page of this style can show: the home page's 3×2, a grid page's 4×2.</summary>
    public static int Capacity(PageStyle style) => style == PageStyle.Home ? 6 : 8;

    /// <summary>Only the first page can be the home page; it is the one the panel returns to.</summary>
    public static bool MayBeHome(int pageIndex) => pageIndex == 0;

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
        for (var i = 0; i < layout.Pages.Count; i++)
        {
            var page = layout.Pages[i];
            if (!ids.Add(page.Id)) problems.Add($"Page id '{page.Id}' is used twice.");
            if (page.Style == PageStyle.Home && !MayBeHome(i)) problems.Add($"'{page.Title}' is a home page but isn't first.");
            if (page.Tiles.Count > Capacity(page.Style))
                problems.Add($"'{page.Title}' has {page.Tiles.Count} tiles; a {page.Style.ToString().ToLowerInvariant()} page shows {Capacity(page.Style)}.");
            foreach (var tile in page.Tiles)
                if (!ids.Add(tile.Id)) problems.Add($"Tile id '{tile.Id}' is used twice.");
        }
        return problems;
    }
}
