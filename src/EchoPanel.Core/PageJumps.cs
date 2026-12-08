namespace EchoPanel.Core;

/// <summary>
/// Tiles that take the panel to another page of its layout. Unlike everything in the catalog a page
/// belongs to the layout, so such a tile names the page itself in <see cref="TileDefinition.Uses"/>
/// ("page:" and the page's id) and is filled in from the layout rather than from the catalog. It works
/// on the panel alone, with no PC and no Home Assistant.
/// </summary>
public static class PageJumps
{
    const string Prefix = "page:";

    public const string Icon = "arrow-right-circle";
    public const string Accent = Accents.Teal;

    /// <summary>What a tile that goes to <paramref name="pageId"/> uses.</summary>
    public static string UsesFor(string pageId) => Prefix + pageId;

    /// <summary>The page a tile goes to, from what it uses; null when it is not a page tile.</summary>
    public static string? PageOf(string? uses) =>
        uses is not null && uses.StartsWith(Prefix, StringComparison.Ordinal) && uses.Length > Prefix.Length ? uses[Prefix.Length..] : null;

    public static bool IsJump(string? uses) => PageOf(uses) is not null;

    /// <summary>The page in <paramref name="layout"/> a tile goes to; null when it is not a page tile or the page is gone.</summary>
    public static PageDefinition? Target(string? uses, PanelLayout layout) =>
        PageOf(uses) is { } id ? layout.Pages.FirstOrDefault(p => p.Id == id) : null;

    /// <summary>
    /// The tile as the panel draws it: the page's title, an arrow, and the page to go to. Null when it
    /// is not a page tile, or its page is no longer in the layout.
    /// </summary>
    public static TileDefinition? Resolve(TileDefinition tile, PanelLayout layout) =>
        Target(tile.Uses, layout) is { } page
            ? tile with
            {
                Label = page.Title, Icon = Icon, Accent = Accent, Kind = TileKind.Action, OnText = null, OffText = null,
                EntityId = null, TapService = null, TapEntityId = null, RunsOnPc = false, Confirm = false, GoToPage = page.Id,
            }
            : null;
}
