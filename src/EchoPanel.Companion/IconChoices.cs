using EchoPanel.UI;

namespace EchoPanel.Companion;

/// <summary>The icons offered when choosing one: a common few before anything is typed, then the search.</summary>
public static class IconChoices
{
    static readonly string[] Common =
    [
        "lightbulb", "lightbulb-group", "lamp", "floor-lamp", "ceiling-light", "led-strip-variant", "desk-lamp", "string-lights",
        "television", "speaker", "music", "play-pause", "skip-next", "volume-high", "cast", "remote-tv",
        "thermometer", "radiator", "fan", "air-conditioner", "water-percent", "snowflake", "fire", "weather-partly-cloudy",
        "lock", "door", "garage", "cctv", "bell", "shield-home", "motion-sensor", "window-shutter",
        "power", "power-plug", "monitor", "laptop", "desktop-tower", "gamepad-variant", "printer", "console",
        "home", "sofa", "bed", "silverware-fork-knife", "washing-machine", "robot-vacuum", "fridge", "coffee",
        "weather-night", "white-balance-sunny", "movie-open", "book-open-variant", "car", "flower", "dog", "gesture-tap",
    ];

    public static IReadOnlyList<string> Find(string query)
    {
        var words = query.Trim().ToLowerInvariant().Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return Common;
        return Mdi.Names
            .Where(n => words.All(n.Contains))
            .OrderBy(n => n.StartsWith(words[0], StringComparison.Ordinal) ? 0 : 1)
            .ThenBy(n => n.Length)
            .Take(160)
            .ToList();
    }
}
