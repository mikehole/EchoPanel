namespace EchoPanel.Core.Weather;

/// <summary>
/// WMO weather interpretation codes (WMO 4677, as Open-Meteo reports them in <c>weather_code</c>):
/// what each is called on the Show and which Material Design icon draws it.
/// </summary>
public static class WeatherCodes
{
    sealed record Entry(string Text, string Day, string Night);

    static readonly Dictionary<int, Entry> Table = new()
    {
        [0] = new("Clear", "weather-sunny", "weather-night"),
        [1] = new("Mostly clear", "weather-partly-cloudy", "weather-night-partly-cloudy"),
        [2] = new("Partly cloudy", "weather-partly-cloudy", "weather-night-partly-cloudy"),
        [3] = new("Cloudy", "weather-cloudy", "weather-cloudy"),
        [45] = new("Fog", "weather-fog", "weather-fog"),
        [48] = new("Freezing fog", "weather-fog", "weather-fog"),
        [51] = new("Light drizzle", "weather-rainy", "weather-rainy"),
        [53] = new("Drizzle", "weather-rainy", "weather-rainy"),
        [55] = new("Heavy drizzle", "weather-rainy", "weather-rainy"),
        [56] = new("Freezing drizzle", "weather-snowy-rainy", "weather-snowy-rainy"),
        [57] = new("Freezing drizzle", "weather-snowy-rainy", "weather-snowy-rainy"),
        [61] = new("Light rain", "weather-rainy", "weather-rainy"),
        [63] = new("Rain", "weather-rainy", "weather-rainy"),
        [65] = new("Heavy rain", "weather-pouring", "weather-pouring"),
        [66] = new("Freezing rain", "weather-snowy-rainy", "weather-snowy-rainy"),
        [67] = new("Freezing rain", "weather-snowy-rainy", "weather-snowy-rainy"),
        [71] = new("Light snow", "weather-snowy", "weather-snowy"),
        [73] = new("Snow", "weather-snowy", "weather-snowy"),
        [75] = new("Heavy snow", "weather-snowy-heavy", "weather-snowy-heavy"),
        [77] = new("Snow grains", "weather-snowy", "weather-snowy"),
        [80] = new("Light showers", "weather-partly-rainy", "weather-rainy"),
        [81] = new("Showers", "weather-partly-rainy", "weather-rainy"),
        [82] = new("Heavy showers", "weather-pouring", "weather-pouring"),
        [85] = new("Snow showers", "weather-partly-snowy", "weather-snowy"),
        [86] = new("Heavy snow showers", "weather-snowy-heavy", "weather-snowy-heavy"),
        [95] = new("Thunderstorms", "weather-lightning-rainy", "weather-lightning-rainy"),
        [96] = new("Thunderstorms with hail", "weather-hail", "weather-hail"),
        [99] = new("Thunderstorms with hail", "weather-hail", "weather-hail"),
    };

    /// <summary>Every code this table knows, for tests.</summary>
    public static IEnumerable<int> Known => Table.Keys;

    /// <summary>"Light rain"; null for a code that is not in WMO 4677's list.</summary>
    public static string? Text(int code) => Table.TryGetValue(code, out var e) ? e.Text : null;

    /// <summary>The MDI icon name, with the night version where the sky shows; a thermometer for an unknown code.</summary>
    public static string Icon(int code, bool isDay) =>
        Table.TryGetValue(code, out var e) ? isDay ? e.Day : e.Night : "thermometer";

    /// <summary>Whether anything falls: drizzle, rain, snow, showers or thunderstorms (51 and up). Fog does not count.</summary>
    public static bool IsWet(int code) => code >= 51 && Table.ContainsKey(code);
}
