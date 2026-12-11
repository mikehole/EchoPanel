namespace EchoPanel.Core.Weather;

/// <summary>One hour of forecast, starting at <paramref name="Time"/>. <paramref name="PrecipitationChance"/> is in percent, when known.</summary>
public sealed record WeatherHour(DateTimeOffset Time, int Code, int? PrecipitationChance = null);

/// <summary>
/// A forecast as fetched: the conditions at <paramref name="Time"/> and the hours after it. Temperatures
/// are in the unit that was asked for (<paramref name="Fahrenheit"/>).
/// </summary>
public sealed record WeatherReport(
    DateTimeOffset Time, double Temperature, int Code, bool IsDay, IReadOnlyList<WeatherHour> Hours, bool Fahrenheit = false)
{
    /// <summary>When the sun rises on the report's day, in the place's time; null when not given (a reading kept from before).</summary>
    public DateTimeOffset? Sunrise { get; init; }

    /// <summary>When the sun sets on the report's day, in the place's time; null when not given.</summary>
    public DateTimeOffset? Sunset { get; init; }

    /// <summary>How long a report is shown for if no newer one can be fetched. After that the line is hidden rather than wrong.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(3);

    public bool IsFresh(DateTimeOffset now) => now - Time < MaxAge;
}

/// <summary>A forecast service could not be reached or answered with something unreadable.</summary>
public sealed class WeatherException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Where forecasts come from. <see cref="OpenMeteo"/> is the one in use; MET Norway would fit here as well.</summary>
public interface IWeatherSource
{
    Task<WeatherReport> Forecast(WeatherPlace place, bool fahrenheit, CancellationToken ct = default);
    Task<IReadOnlyList<WeatherPlace>> Search(string name, CancellationToken ct = default);
}
