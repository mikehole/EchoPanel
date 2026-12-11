namespace EchoPanel.Core.Weather;

/// <summary>The part of the day the Live background shows.</summary>
public enum SkyTime { Night, Dawn, Day, Dusk }

/// <summary>The weather the Live background shows.</summary>
public enum SkyWeather { Clear, Cloudy, Fog, Rain, Snow, Storm }

/// <summary>What the Live background shows: the part of the day and the weather.</summary>
public sealed record SkyConditions(SkyTime Time, SkyWeather Weather)
{
    /// <summary>
    /// The sky at <paramref name="now"/>: the part of the day from the report's sunrise and sunset,
    /// the weather from its code. Without a fresh report the weather is clear and the part of the
    /// day comes from the clock alone.
    /// </summary>
    public static SkyConditions For(WeatherReport? report, DateTimeOffset now)
    {
        var fresh = report is not null && report.IsFresh(now) ? report : null;
        return new(TimeOf(fresh, now), fresh is null ? SkyWeather.Clear : WeatherOf(fresh.Code));
    }

    /// <summary>How long either side of sunrise is dawn, and of sunset dusk.</summary>
    public static readonly TimeSpan Twilight = TimeSpan.FromMinutes(40);

    static SkyTime TimeOf(WeatherReport? report, DateTimeOffset now)
    {
        if (report is { Sunrise: { } rise, Sunset: { } set })
        {
            // The report's sunrise and sunset, moved to today: past midnight a reading from yesterday
            // still gives the morning's within a minute or two.
            var days = (now.ToOffset(rise.Offset).Date - rise.Date).Days;
            rise = rise.AddDays(days);
            set = set.AddDays(days);
            if ((now - rise).Duration() <= Twilight) return SkyTime.Dawn;
            if ((now - set).Duration() <= Twilight) return SkyTime.Dusk;
            return now > rise && now < set ? SkyTime.Day : SkyTime.Night;
        }
        if (report is not null) return report.IsDay ? SkyTime.Day : SkyTime.Night;
        // No reading at all: a rough day by the clock.
        return now.Hour switch
        {
            7 => SkyTime.Dawn,
            >= 8 and < 17 => SkyTime.Day,
            17 => SkyTime.Dusk,
            _ => SkyTime.Night,
        };
    }

    /// <summary>The weather a WMO code (<see cref="WeatherCodes"/>) is drawn as; clear for one it doesn't know.</summary>
    public static SkyWeather WeatherOf(int code) => code switch
    {
        0 or 1 => SkyWeather.Clear,
        2 or 3 => SkyWeather.Cloudy,
        45 or 48 => SkyWeather.Fog,
        >= 71 and <= 77 or 85 or 86 => SkyWeather.Snow,
        >= 95 => SkyWeather.Storm,
        _ when WeatherCodes.IsWet(code) => SkyWeather.Rain,
        _ => SkyWeather.Clear,
    };
}
