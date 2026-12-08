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

    /// <summary>The accent dimmed a little, for the state line under a lit tile's name.</summary>
    public static Color Soft(Color accent) => Tint(accent, 0.8f);
}
