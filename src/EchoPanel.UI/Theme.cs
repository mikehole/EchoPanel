using EchoPanel.Core;

namespace EchoPanel.UI;

/// <summary>The "calm dark" palette: easy on the eyes at night, lit tiles glow in their own colour.</summary>
public static class Theme
{
    public static readonly Color Background = Color.FromArgb("#0F1317");
    public static readonly Color TileOff = Color.FromArgb("#1A2027");
    public static readonly Color Text = Color.FromArgb("#E8EDF2");
    public static readonly Color TextSecondary = Color.FromArgb("#9AA4AE");
    public static readonly Color TextMuted = Color.FromArgb("#7D8893");
    public static readonly Color DotOff = Color.FromArgb("#33404C");

    public static readonly Color Amber = Color.FromArgb("#F2C14E");
    public static readonly Color Coral = Color.FromArgb("#EF8A5A");
    public static readonly Color Blue = Color.FromArgb("#7AA7FF");
    public static readonly Color Teal = Color.FromArgb("#5DCAA5");
    public static readonly Color Violet = Color.FromArgb("#B9A7F5");
    public static readonly Color Pink = Color.FromArgb("#ED93B1");

    /// <summary>The colour of a layout's accent name; amber for a name this build doesn't know.</summary>
    public static Color Accent(string? name) => name switch
    {
        Accents.Coral => Coral,
        Accents.Blue => Blue,
        Accents.Teal => Teal,
        Accents.Violet => Violet,
        Accents.Pink => Pink,
        _ => Amber,
    };

    /// <summary>The accent laid over the background at a low strength: the fill of a lit tile.</summary>
    public static Color Tint(Color accent, float strength = 0.16f) => new(
        Background.Red + (accent.Red - Background.Red) * strength,
        Background.Green + (accent.Green - Background.Green) * strength,
        Background.Blue + (accent.Blue - Background.Blue) * strength);

    /// <summary>
    /// A pane of frosted glass over the panel's backdrop: what an unlit tile or button is drawn with,
    /// so the backdrop shows through it.
    /// </summary>
    public static readonly Color Glass = Color.FromRgba(255, 255, 255, 0.08);

    /// <summary>The thin light edge of a pane of glass.</summary>
    public static readonly Color GlassEdge = Color.FromRgba(255, 255, 255, 0.10);

    /// <summary>
    /// A lit tile or button over the backdrop: the accent laid over the dark background as before, then
    /// let a little of the backdrop through. Clear accent glass turned khaki over the blue and hid its
    /// state line, so a lit pane is mostly solid and stands out from the clear unlit ones.
    /// </summary>
    public static Color GlassTint(Color accent, float strength = 0.26f) => Tint(accent, strength).WithAlpha(0.86f);

    /// <summary>The accent dimmed a little, for the state line under a lit tile's name.</summary>
    public static Color Soft(Color accent) => Tint(accent, 0.8f);
}
