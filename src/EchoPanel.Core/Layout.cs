namespace EchoPanel.Core;

/// <summary>
/// Everything the panel shows: its pages in order, the first being the home page. The companion
/// designs this and pushes it to the panel; the panel draws it. It holds what is shown, never the
/// live state of what a tile controls.
/// </summary>
public sealed record PanelLayout
{
    /// <summary>The layout format. A panel refuses a layout whose version it does not know.</summary>
    public int Version { get; init; } = CurrentVersion;
    public const int CurrentVersion = 1;

    public IReadOnlyList<PageDefinition> Pages { get; init; } = [];

    /// <summary>
    /// The pictures the layout's icons name ("app:" and an id, <see cref="Icons"/>), as base64 PNG by
    /// id, filled in by the companion as it sends the layout. Absent when it draws none.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Pictures { get; init; }

    /// <summary>
    /// The picture behind the pages, one of <see cref="Backdrops"/>; absent for the first,
    /// <see cref="Backdrops.Ocean"/>, as is a name this build doesn't know.
    /// </summary>
    public string? Backdrop { get; init; }
}

/// <summary>The pictures a layout can have behind its pages.</summary>
public static class Backdrops
{
    /// <summary>A deep blue night sky over pale rolling hills, like a calm sea.</summary>
    public const string Ocean = "ocean";
    /// <summary>A plum and amber evening sky over dark hills.</summary>
    public const string Dusk = "dusk";
    /// <summary>A near-black sky with green and teal bands of light.</summary>
    public const string Aurora = "aurora";
    /// <summary>Dark green, with layered wooded hills.</summary>
    public const string Forest = "forest";
    /// <summary>The panel's plain dark background, nothing drawn on it.</summary>
    public const string Plain = "plain";
    /// <summary>The sky outside: day or night, dawn or dusk, and the weather, from the Show's own forecast.</summary>
    public const string Live = "live";

    public static readonly IReadOnlyList<string> All = [Ocean, Live, Dusk, Aurora, Forest, Plain];

    /// <summary>The name to show for <paramref name="backdrop"/>: "Ocean" for none or one this build doesn't know.</summary>
    public static string Name(string? backdrop) => Known(backdrop) switch
    {
        Live => "Live",
        Dusk => "Dusk",
        Aurora => "Aurora",
        Forest => "Forest",
        Plain => "Plain",
        _ => "Ocean",
    };

    /// <summary><paramref name="backdrop"/> if this build draws it, otherwise <see cref="Ocean"/>.</summary>
    public static string Known(string? backdrop) => backdrop is not null && All.Contains(backdrop) ? backdrop : Ocean;
}

public enum PageStyle
{
    /// <summary>The clock on the left, a grid of six tiles' space on the right.</summary>
    Home,
    /// <summary>A title along the top and a grid of eight tiles' space below.</summary>
    Grid,
}

public sealed record PageDefinition
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public PageStyle Style { get; init; } = PageStyle.Grid;

    /// <summary>
    /// The icon the page is shown by, on the tiles that go to it (<see cref="PageJumps"/>); absent, a
    /// house for a home page and an arrow for any other.
    /// </summary>
    public string? Icon { get; init; }

    /// <summary>
    /// On a home page, a column of buttons beside the clock, one for each other page. On unless turned
    /// off, so a layout saved before it has them; ignored on other pages, and by a panel from before it.
    /// </summary>
    public bool PageButtons { get; init; } = true;

    public IReadOnlyList<TileDefinition> Tiles { get; init; } = [];
}

public enum TileKind
{
    /// <summary>Something that is on or off: a light, a switch, a lock.</summary>
    Toggle,
    /// <summary>Something that is run, not held: a scene, a script, a command on the PC.</summary>
    Action,
    /// <summary>A reading: a temperature, a door contact.</summary>
    Sensor,
}

public sealed record TileDefinition
{
    public required string Id { get; init; }

    /// <summary>
    /// The widget or action in the companion's catalog this tile shows (<see cref="TileCatalog"/>).
    /// The companion fills in the label, icon, colour and kind from it before sending the layout, so
    /// the panel draws a tile without knowing the catalog.
    /// </summary>
    public string? Uses { get; init; }
    public required string Label { get; init; }

    /// <summary>
    /// The grid column of the tile's top-left cell, from 0 (<see cref="PageGrid"/>; a cell is a button's
    /// space, a tile 2 × 2 of them). With <see cref="Row"/>, absent on a layout made before tiles had
    /// places: such a tile takes the first free place, in order.
    /// </summary>
    public int? Column { get; init; }

    /// <summary>The grid row of the tile's top-left cell, from 0.</summary>
    public int? Row { get; init; }

    /// <summary>
    /// How many cells wide the tile is: 1 for a button, 2 for a tile, 4 for a wide or large one.
    /// Absent means 2, a tile as it always was, so an older panel, which reads neither this nor the
    /// place, draws the same thing.
    /// </summary>
    public int? Width { get; init; }

    /// <summary>How many cells tall the tile is, 1, 2 or 4; absent means 2.</summary>
    public int? Height { get; init; }

    /// <summary>A Material Design Icons name as Home Assistant writes it: "mdi:lightbulb" or "lightbulb".</summary>
    public required string Icon { get; init; }

    /// <summary>One of the theme's accent names (<see cref="Accents"/>); an unknown name draws as amber.</summary>
    public string Accent { get; init; } = Accents.Amber;

    public TileKind Kind { get; init; } = TileKind.Toggle;

    /// <summary>The state line when on (a sensor's reading); "On" when absent.</summary>
    public string? OnText { get; init; }

    /// <summary>The state line when off; "Off" when absent.</summary>
    public string? OffText { get; init; }

    /// <summary>
    /// The Home Assistant entity whose state the tile shows, filled in by the companion from the
    /// widget; a panel that can reach Home Assistant follows it.
    /// </summary>
    public string? EntityId { get; init; }

    /// <summary>The service a tap runs ("homeassistant.toggle", "scene.turn_on"), on <see cref="TapEntityId"/>.</summary>
    public string? TapService { get; init; }

    public string? TapEntityId { get; init; }

    /// <summary>
    /// A tap is carried out by the companion on the PC (Zoom): the panel asks it to run what the tile
    /// <see cref="Uses"/>, and the companion knows what that means. Its state comes in the companion's readings.
    /// </summary>
    public bool RunsOnPc { get; init; }

    /// <summary>The panel asks yes or no before running it (leaving a meeting).</summary>
    public bool Confirm { get; init; }

    /// <summary>
    /// A tap takes the panel to the page with this id instead of running anything (<see cref="PageJumps"/>).
    /// An older panel, which doesn't read it, draws the tile and does nothing when it is tapped.
    /// </summary>
    public string? GoToPage { get; init; }

    /// <summary>
    /// The tile shows the layout's pages (<see cref="PageJumps"/>): as a button, a tap opens a list of
    /// them; at any bigger size it draws them as buttons itself. An older panel draws a tile that does nothing.
    /// </summary>
    public bool ShowsPages { get; init; }

    /// <summary>
    /// A tap listens with the Show's microphone and does this with what was said (<see cref="Voice.VoiceParts"/>).
    /// An older panel, which doesn't read it, draws the tile and does nothing when it is tapped.
    /// </summary>
    public Voice.VoicePart? Voice { get; init; }

    /// <summary>
    /// A tap asks first, then sends this to the OpenClaw agent through Home Assistant, and the agent's
    /// answer comes back to the Show (<see cref="PromptDefinition"/>). An older panel, which doesn't
    /// read it, draws the tile and does nothing when it is tapped.
    /// </summary>
    public string? Prompt { get; init; }
}

/// <summary>The accent names a tile may use. The panel's theme decides the colour of each.</summary>
public static class Accents
{
    public const string Amber = "amber";
    public const string Coral = "coral";
    public const string Blue = "blue";
    public const string Teal = "teal";
    public const string Violet = "violet";
    public const string Pink = "pink";

    public static readonly IReadOnlyList<string> All = [Amber, Coral, Blue, Teal, Violet, Pink];
}
