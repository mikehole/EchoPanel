using System.Globalization;

namespace EchoPanel.Core.Weather;

/// <summary>
/// The home page's weather line: an icon and "7° · Light rain from 15:00". Worked out from a report
/// against the time now, so a cached report still reads correctly as the hours pass.
/// </summary>
public sealed record WeatherLine(string Icon, string Text)
{
    /// <summary>How far ahead the line looks for a change.</summary>
    public static readonly TimeSpan LookAhead = TimeSpan.FromHours(12);

    /// <summary>An hour's forecast counts as wet at this chance of precipitation or more (or when no chance is given).</summary>
    public const int WetChance = 40;

    /// <summary>
    /// Dry now: the conditions, or the first wet hour coming ("Light rain from 15:00"). Wet now: the
    /// conditions, and when they stop if that is within <see cref="LookAhead"/> ("Rain until 18:00").
    /// </summary>
    public static WeatherLine For(WeatherReport report, DateTimeOffset now, bool clock24Hour)
    {
        var temperature = $"{(int)Math.Round(report.Temperature, MidpointRounding.AwayFromZero)}°";
        var icon = WeatherCodes.Icon(report.Code, report.IsDay);
        if (WeatherCodes.Text(report.Code) is not { } conditions) return new(icon, temperature);

        // Hours already begun are covered by the current conditions.
        var coming = report.Hours.Where(h => h.Time > now && h.Time <= now + LookAhead).OrderBy(h => h.Time);
        string text;
        if (WeatherCodes.IsWet(report.Code))
        {
            text = coming.FirstOrDefault(h => !IsWet(h)) is { } dry
                ? $"{conditions} until {Clock(dry.Time, clock24Hour)}"
                : conditions;
        }
        else
        {
            text = coming.FirstOrDefault(IsWet) is { } wet && WeatherCodes.Text(wet.Code) is { } wetText
                ? $"{wetText} from {Clock(wet.Time, clock24Hour)}"
                : conditions;
        }
        return new(icon, $"{temperature} · {text}");
    }

    static bool IsWet(WeatherHour hour) =>
        WeatherCodes.IsWet(hour.Code) && (hour.PrecipitationChance is not { } chance || chance >= WetChance);

    /// <summary>"15:00", or "3pm" on a 12-hour clock: the time at the place, which is where the Show is.</summary>
    static string Clock(DateTimeOffset time, bool clock24Hour)
    {
        if (clock24Hour) return time.ToString("HH:mm", CultureInfo.InvariantCulture);
        var hour = time.Hour % 12 == 0 ? 12 : time.Hour % 12;
        var minutes = time.Minute == 0 ? "" : $":{time.Minute:00}";
        return $"{hour}{minutes}{(time.Hour < 12 ? "am" : "pm")}";
    }
}
