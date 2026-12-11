using System.Globalization;
using System.Text.Json;

namespace EchoPanel.Core.Weather;

/// <summary>
/// Forecasts and place search from Open-Meteo (open-meteo.com): no account or key, free for
/// non-commercial use within its daily limits, data under CC BY 4.0, which the companion credits.
/// A Show asks about every 20 minutes, a small fraction of those limits.
/// </summary>
public sealed class OpenMeteo(HttpClient http) : IWeatherSource
{
    public const string Credit = "Weather data by Open-Meteo.com (CC BY 4.0)";

    static readonly Uri ForecastBase = new("https://api.open-meteo.com/v1/forecast");
    static readonly Uri SearchBase = new("https://geocoding-api.open-meteo.com/v1/search");

    /// <summary>
    /// The forecast request: the conditions now and the next twelve hours, in the place's own time zone.
    /// The position is rounded first, so no more than about a kilometre of it is sent.
    /// </summary>
    public static Uri ForecastUri(WeatherPlace place, bool fahrenheit)
    {
        var p = place.Normalised();
        var query = string.Join('&',
            $"latitude={Number(p.Latitude)}",
            $"longitude={Number(p.Longitude)}",
            "current=temperature_2m,weather_code,is_day",
            "hourly=weather_code,precipitation_probability",
            "forecast_hours=13",
            "daily=sunrise,sunset",
            "forecast_days=2",
            "timezone=auto");
        if (fahrenheit) query += "&temperature_unit=fahrenheit";
        return new UriBuilder(ForecastBase) { Query = query }.Uri;
    }

    /// <summary>The place search request: up to <paramref name="count"/> places matching a name.</summary>
    public static Uri SearchUri(string name, int count = 8) =>
        new UriBuilder(SearchBase) { Query = $"name={Uri.EscapeDataString(name.Trim())}&count={count}&language=en&format=json" }.Uri;

    /// <summary>Reads a forecast response. Times are local to the place, given with its UTC offset.</summary>
    public static WeatherReport ParseForecast(string json, bool fahrenheit)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.True)
                throw new WeatherException(root.TryGetProperty("reason", out var r) ? r.GetString() ?? "Open-Meteo refused the request." : "Open-Meteo refused the request.");
            var offset = TimeSpan.FromSeconds(root.TryGetProperty("utc_offset_seconds", out var o) ? o.GetInt32() : 0);
            var current = root.GetProperty("current");

            var hours = new List<WeatherHour>();
            if (root.TryGetProperty("hourly", out var hourly))
            {
                var times = hourly.GetProperty("time");
                var codes = hourly.GetProperty("weather_code");
                hourly.TryGetProperty("precipitation_probability", out var chances);
                for (var i = 0; i < times.GetArrayLength() && i < codes.GetArrayLength(); i++)
                {
                    if (codes[i].ValueKind != JsonValueKind.Number) continue; // a gap in the model's data
                    int? chance = chances.ValueKind == JsonValueKind.Array && i < chances.GetArrayLength() && chances[i].ValueKind == JsonValueKind.Number
                        ? chances[i].GetInt32() : null;
                    hours.Add(new WeatherHour(Time(times[i], offset), codes[i].GetInt32(), chance));
                }
            }

            // Today's sunrise and sunset, the first of the daily ones; left out when missing, as they are
            // near the poles in midsummer and midwinter.
            DateTimeOffset? Daily(string name) =>
                root.TryGetProperty("daily", out var daily) && daily.TryGetProperty(name, out var list)
                && list.ValueKind == JsonValueKind.Array && list.GetArrayLength() > 0 && list[0].ValueKind == JsonValueKind.String
                    ? Time(list[0], offset) : null;

            return new WeatherReport(
                Time(current.GetProperty("time"), offset),
                current.GetProperty("temperature_2m").GetDouble(),
                current.GetProperty("weather_code").GetInt32(),
                current.TryGetProperty("is_day", out var day) ? day.GetInt32() != 0 : true,
                hours,
                fahrenheit)
            {
                Sunrise = Daily("sunrise"),
                Sunset = Daily("sunset"),
            };
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new WeatherException("Open-Meteo's forecast couldn't be read.", e);
        }
    }

    /// <summary>Reads a place search response: "Berlin, State of Berlin, Germany". No match is an empty list.</summary>
    public static IReadOnlyList<WeatherPlace> ParseSearch(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array) return [];
            var places = new List<WeatherPlace>();
            foreach (var r in results.EnumerateArray())
            {
                if (Text(r, "name") is not { } name || !r.TryGetProperty("latitude", out var lat) || !r.TryGetProperty("longitude", out var lon))
                    continue;
                var parts = new List<string> { name };
                if (Text(r, "admin1") is { } region && region != name) parts.Add(region);
                if (Text(r, "country") is { } country && country != name) parts.Add(country);
                places.Add(new WeatherPlace(string.Join(", ", parts), lat.GetDouble(), lon.GetDouble()).Normalised());
            }
            return places;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            throw new WeatherException("Open-Meteo's place search couldn't be read.", e);
        }
    }

    public async Task<WeatherReport> Forecast(WeatherPlace place, bool fahrenheit, CancellationToken ct = default) =>
        ParseForecast(await Get(ForecastUri(place, fahrenheit), ct), fahrenheit);

    public async Task<IReadOnlyList<WeatherPlace>> Search(string name, CancellationToken ct = default) =>
        string.IsNullOrWhiteSpace(name) ? [] : ParseSearch(await Get(SearchUri(name), ct));

    async Task<string> Get(Uri uri, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync(uri, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            // Open-Meteo answers a bad request with 400 and {"error":true,"reason":…}, which the parsers report.
            if (!response.IsSuccessStatusCode && (int)response.StatusCode != 400)
                throw new WeatherException($"Open-Meteo answered {(int)response.StatusCode}.");
            return body;
        }
        catch (HttpRequestException e) { throw new WeatherException("Open-Meteo couldn't be reached.", e); }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested) { throw new WeatherException("Open-Meteo didn't answer in time.", e); }
    }

    static DateTimeOffset Time(JsonElement value, TimeSpan offset) =>
        new(DateTime.ParseExact(value.GetString() ?? "", "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture), offset);

    static string Number(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
}
