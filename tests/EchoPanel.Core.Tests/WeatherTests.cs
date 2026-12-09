using System.Globalization;
using System.Net;
using System.Text.Json;
using EchoPanel.Core.Weather;

namespace EchoPanel.Core.Tests;

public class WeatherTests
{
    // A real answer to ForecastUri's request (Berlin, 2026-12-09), so the parser is held to Open-Meteo's actual shape.
    const string Berlin = """
        {"latitude":52.512604,"longitude":13.419517,"generationtime_ms":0.077,"utc_offset_seconds":3600,"timezone":"Europe/Berlin",
         "timezone_abbreviation":"GMT+1","elevation":38.0,
         "current_units":{"time":"iso8601","interval":"seconds","temperature_2m":"°C","weather_code":"wmo code","is_day":""},
         "current":{"time":"2026-12-09T08:00","interval":900,"temperature_2m":3.3,"weather_code":61,"is_day":0},
         "hourly_units":{"time":"iso8601","weather_code":"wmo code","precipitation_probability":"%"},
         "hourly":{"time":["2026-12-09T08:00","2026-12-09T09:00","2026-12-09T10:00"],
                   "weather_code":[61,61,3],"precipitation_probability":[73,100,10]}}
        """;

    static readonly TimeSpan Utc1 = TimeSpan.FromHours(1);
    static DateTimeOffset At(int hour, int minute = 0) => new(2026, 12, 9, hour, minute, 0, Utc1);

    static WeatherReport Report(int code, params (int Hour, int Code, int? Chance)[] hours) =>
        new(At(9), 7.4, code, IsDay: true, hours.Select(h => new WeatherHour(At(h.Hour), h.Code, h.Chance)).ToList());

    [Fact]
    public void Forecast_is_read_with_the_places_own_offset()
    {
        var r = OpenMeteo.ParseForecast(Berlin, fahrenheit: false);
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 8, 0, 0, Utc1), r.Time);
        Assert.Equal(3.3, r.Temperature);
        Assert.Equal(61, r.Code);
        Assert.False(r.IsDay);
        Assert.Equal([61, 61, 3], r.Hours.Select(h => h.Code));
        Assert.Equal([73, 100, 10], r.Hours.Select(h => h.PrecipitationChance));
        Assert.Equal(At(10), r.Hours[2].Time);
    }

    [Fact]
    public void Gaps_in_the_hourly_data_are_skipped_and_a_missing_chance_is_null()
    {
        var json = """
            {"utc_offset_seconds":0,"current":{"time":"2026-12-09T08:00","temperature_2m":1,"weather_code":0,"is_day":1},
             "hourly":{"time":["2026-12-09T08:00","2026-12-09T09:00"],"weather_code":[null,2]}}
            """;
        var r = OpenMeteo.ParseForecast(json, fahrenheit: true);
        Assert.True(r.Fahrenheit);
        var hour = Assert.Single(r.Hours);
        Assert.Equal(2, hour.Code);
        Assert.Null(hour.PrecipitationChance);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"error":true,"reason":"Latitude must be in range of -90 to 90°."}""")]
    public void An_unreadable_or_refused_forecast_is_a_weather_exception(string json) =>
        Assert.Throws<WeatherException>(() => OpenMeteo.ParseForecast(json, false));

    [Fact]
    public void Search_results_are_named_with_region_and_country_and_rounded()
    {
        var json = """
            {"results":[
              {"name":"Berlin","latitude":52.52437,"longitude":13.41053,"country":"Germany","admin1":"State of Berlin"},
              {"name":"Berlin","latitude":44.46867,"longitude":-71.18508,"country":"United States","admin1":"New Hampshire"},
              {"name":"Monaco","latitude":43.73,"longitude":7.42,"country":"Monaco","admin1":"Monaco"},
              {"latitude":1,"longitude":2}
            ]}
            """;
        var places = OpenMeteo.ParseSearch(json);
        Assert.Equal(3, places.Count);
        Assert.Equal(new WeatherPlace("Berlin, State of Berlin, Germany", 52.52, 13.41), places[0]);
        Assert.Equal(new WeatherPlace("Berlin, New Hampshire, United States", 44.47, -71.19), places[1]);
        Assert.Equal("Monaco", places[2].Name);
    }

    [Fact]
    public void No_match_is_an_empty_list() =>
        Assert.Empty(OpenMeteo.ParseSearch("""{"generationtime_ms":0.1}"""));

    [Fact]
    public void The_request_sends_the_position_rounded_and_in_invariant_form()
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE"); // writes 52,52
            var uri = OpenMeteo.ForecastUri(new WeatherPlace("Berlin", 52.524371, 13.410529), fahrenheit: true);
            Assert.Equal("api.open-meteo.com", uri.Host);
            Assert.Equal("https", uri.Scheme);
            Assert.Contains("latitude=52.52&longitude=13.41&", uri.Query);
            Assert.Contains("temperature_unit=fahrenheit", uri.Query);
            Assert.DoesNotContain("fahrenheit", OpenMeteo.ForecastUri(new WeatherPlace("x", 1, 2), false).Query);
        }
        finally { CultureInfo.CurrentCulture = old; }
    }

    [Fact]
    public void The_search_name_is_escaped() =>
        Assert.Contains("name=S%C3%A3o%20Paulo%20%26%20co", OpenMeteo.SearchUri(" São Paulo & co ").AbsoluteUri);

    [Fact]
    public async Task A_server_error_and_an_unreachable_service_are_weather_exceptions()
    {
        var down = new OpenMeteo(new HttpClient(new Answer(HttpStatusCode.ServiceUnavailable, "")));
        await Assert.ThrowsAsync<WeatherException>(() => down.Forecast(new WeatherPlace("x", 1, 2), false));
        var refused = new OpenMeteo(new HttpClient(new Answer(HttpStatusCode.BadRequest, """{"error":true,"reason":"no"}""")));
        await Assert.ThrowsAsync<WeatherException>(() => refused.Forecast(new WeatherPlace("x", 1, 2), false));
        var unreachable = new OpenMeteo(new HttpClient(new Answer(null, "")));
        await Assert.ThrowsAsync<WeatherException>(() => unreachable.Search("Berlin"));
        var ok = new OpenMeteo(new HttpClient(new Answer(HttpStatusCode.OK, Berlin)));
        Assert.Equal(61, (await ok.Forecast(new WeatherPlace("x", 1, 2), false)).Code);
        Assert.Empty(await ok.Search("   "));
    }

    [Fact]
    public void Places_are_kept_to_about_a_kilometre_and_in_range()
    {
        var p = new WeatherPlace("\u0007  Somewhere  ", 123.456, double.NaN).Normalised();
        Assert.Equal(new WeatherPlace("Somewhere", 90, 0), p);
        Assert.Equal("Unnamed place", new WeatherPlace(" ", 1, 1).Normalised().Name);
        Assert.Equal(WeatherPlace.MaxNameLength, new WeatherPlace(new string('x', 200), 1, 1).Normalised().Name.Length);
    }

    [Fact]
    public void Every_code_has_text_and_an_icon_and_only_falling_weather_is_wet()
    {
        foreach (var code in WeatherCodes.Known)
        {
            Assert.False(string.IsNullOrEmpty(WeatherCodes.Text(code)));
            Assert.StartsWith("weather-", WeatherCodes.Icon(code, true));
            Assert.StartsWith("weather-", WeatherCodes.Icon(code, false));
        }
        Assert.Equal("weather-sunny", WeatherCodes.Icon(0, isDay: true));
        Assert.Equal("weather-night", WeatherCodes.Icon(0, isDay: false));
        Assert.False(WeatherCodes.IsWet(45)); // fog
        Assert.True(WeatherCodes.IsWet(51));
        Assert.True(WeatherCodes.IsWet(95));
        Assert.False(WeatherCodes.IsWet(52)); // not a WMO code
        Assert.Null(WeatherCodes.Text(52));
        Assert.Equal("thermometer", WeatherCodes.Icon(52, true));
    }

    [Fact]
    public void Dry_now_with_rain_coming_says_when_it_starts()
    {
        var r = Report(2, (9, 2, 0), (10, 3, 10), (11, 61, 80), (12, 63, 90));
        Assert.Equal(new WeatherLine("weather-partly-cloudy", "7° · Light rain from 11:00"), WeatherLine.For(r, At(9, 20), clock24Hour: true));
        Assert.Equal("7° · Light rain from 11am", WeatherLine.For(r, At(9, 20), clock24Hour: false).Text);
    }

    [Fact]
    public void A_low_chance_of_rain_does_not_count_and_no_rain_shows_the_conditions()
    {
        Assert.Equal("7° · Partly cloudy", WeatherLine.For(Report(2, (10, 61, 20)), At(9), true).Text);
        Assert.Equal("7° · Showers from 10:00", WeatherLine.For(Report(2, (10, 81, null)), At(9), true).Text);
    }

    [Fact]
    public void Wet_now_says_when_it_stops_or_just_the_conditions()
    {
        Assert.Equal("7° · Rain until 14:00", WeatherLine.For(Report(63, (10, 63, 90), (14, 3, 5)), At(9), true).Text);
        Assert.Equal("7° · Rain until 2pm", WeatherLine.For(Report(63, (10, 63, 90), (14, 3, 5)), At(9), false).Text);
        Assert.Equal("7° · Rain", WeatherLine.For(Report(63, (10, 63, 90), (11, 61, 70)), At(9), true).Text);
    }

    [Fact]
    public void Hours_already_begun_or_beyond_twelve_hours_are_ignored()
    {
        var r = Report(0, (9, 61, 90), (22, 61, 90));
        Assert.Equal("7° · Clear", WeatherLine.For(r, At(9, 30), true).Text);
        Assert.Equal("7° · Light rain from 22:00", WeatherLine.For(r, At(10, 30), true).Text);
    }

    [Fact]
    public void Temperatures_round_half_away_from_zero_and_never_read_minus_zero()
    {
        Assert.Equal("-3°", WeatherLine.For(Report(0) with { Temperature = -2.5 }, At(9), true).Text[..3]);
        Assert.StartsWith("0° ", WeatherLine.For(Report(0) with { Temperature = -0.4 }, At(9), true).Text);
        Assert.Equal(new WeatherLine("thermometer", "7°"), WeatherLine.For(Report(52), At(9), true));
    }

    [Fact]
    public void A_report_is_shown_for_three_hours()
    {
        var r = Report(0);
        Assert.True(r.IsFresh(At(11, 59)));
        Assert.False(r.IsFresh(At(12)));
    }

    [Fact]
    public void Settings_carry_the_place_rounded_and_round_trip()
    {
        var s = new PanelSettings { Weather = new WeatherPlace("Berlin", 52.524371, 13.41), Fahrenheit = true }.Normalised();
        Assert.Equal(new WeatherPlace("Berlin", 52.52, 13.41), s.Weather);
        Assert.Equal(s, JsonSerializer.Deserialize<PanelSettings>(JsonSerializer.Serialize(s, LayoutJson.Options), LayoutJson.Options));
        Assert.Null(JsonSerializer.Deserialize<PanelSettings>("""{"name":"Old"}""", LayoutJson.Options)!.Weather);
    }

    [Fact]
    public void A_report_round_trips_for_the_Shows_cache()
    {
        var r = OpenMeteo.ParseForecast(Berlin, false);
        var back = JsonSerializer.Deserialize<WeatherReport>(JsonSerializer.Serialize(r, LayoutJson.Options), LayoutJson.Options)!;
        Assert.Equal(r with { Hours = [] }, back with { Hours = [] });
        Assert.Equal(r.Hours, back.Hours);
    }

    sealed class Answer(HttpStatusCode? status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            status is { } s
                ? Task.FromResult(new HttpResponseMessage(s) { Content = new StringContent(body) })
                : throw new HttpRequestException("no route");
    }
}
