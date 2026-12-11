using EchoPanel.Core.Weather;

namespace EchoPanel.Core.Tests;

public class LiveSkyTests
{
    static readonly TimeSpan Utc1 = TimeSpan.FromHours(1);
    static DateTimeOffset At(int hour, int minute = 0, int day = 9) => new(2026, 12, day, hour, minute, 0, Utc1);

    // Berlin's sun on 2026-12-09: up at 08:04, down at 15:53.
    static WeatherReport Report(int code = 0, bool isDay = true, DateTimeOffset? time = null, bool sun = true) =>
        new(time ?? At(9), 3, code, isDay, [])
        {
            Sunrise = sun ? At(8, 4) : null,
            Sunset = sun ? At(15, 53) : null,
        };

    [Theory]
    [InlineData(6, 0, SkyTime.Night)]
    [InlineData(7, 30, SkyTime.Dawn)]  // 34 minutes before sunrise
    [InlineData(8, 40, SkyTime.Dawn)]  // 36 minutes after
    [InlineData(12, 0, SkyTime.Day)]
    [InlineData(15, 20, SkyTime.Dusk)]
    [InlineData(16, 30, SkyTime.Dusk)]
    [InlineData(16, 40, SkyTime.Night)]
    public void The_part_of_the_day_follows_the_sunrise_and_sunset(int hour, int minute, SkyTime expected) =>
        Assert.Equal(expected, SkyConditions.For(Report(time: At(hour, minute)), At(hour, minute)).Time);

    [Fact]
    public void Past_midnight_yesterdays_sun_still_gives_the_morning()
    {
        var yesterday = Report(time: At(23, 30));
        var morning = new DateTimeOffset(2026, 12, 10, 7, 50, 0, Utc1);
        Assert.Equal(SkyTime.Dawn, SkyConditions.For(yesterday, morning).Time);
    }

    [Fact]
    public void Without_sunrise_and_sunset_the_reading_says_day_or_night()
    {
        Assert.Equal(SkyTime.Night, SkyConditions.For(Report(isDay: false, sun: false), At(9)).Time);
        Assert.Equal(SkyTime.Day, SkyConditions.For(Report(isDay: true, sun: false), At(9)).Time);
    }

    [Fact]
    public void Without_a_fresh_reading_the_sky_is_clear_and_the_day_comes_from_the_clock()
    {
        var stale = Report(code: 63, time: At(1)); // rain, read 8 hours before
        Assert.Equal(new SkyConditions(SkyTime.Day, SkyWeather.Clear), SkyConditions.For(stale, At(9)));
        Assert.Equal(new SkyConditions(SkyTime.Night, SkyWeather.Clear), SkyConditions.For(null, At(22)));
        Assert.Equal(SkyTime.Dawn, SkyConditions.For(null, At(7, 15)).Time);
        Assert.Equal(SkyTime.Dusk, SkyConditions.For(null, At(17, 15)).Time);
    }

    [Theory]
    [InlineData(0, SkyWeather.Clear)]
    [InlineData(1, SkyWeather.Clear)]
    [InlineData(3, SkyWeather.Cloudy)]
    [InlineData(45, SkyWeather.Fog)]
    [InlineData(53, SkyWeather.Rain)]
    [InlineData(66, SkyWeather.Rain)]
    [InlineData(81, SkyWeather.Rain)]
    [InlineData(73, SkyWeather.Snow)]
    [InlineData(86, SkyWeather.Snow)]
    [InlineData(95, SkyWeather.Storm)]
    [InlineData(99, SkyWeather.Storm)]
    [InlineData(42, SkyWeather.Clear)] // not a WMO code
    public void Weather_codes_are_drawn_as_the_weather_they_name(int code, SkyWeather expected) =>
        Assert.Equal(expected, SkyConditions.WeatherOf(code));

    [Fact]
    public void Every_known_code_is_drawn_as_something()
    {
        foreach (var code in WeatherCodes.Known)
            Assert.True(Enum.IsDefined(SkyConditions.WeatherOf(code)));
    }

    [Fact]
    public void Sunrise_and_sunset_are_read_from_the_forecast_and_absent_when_not_given()
    {
        var json = """
            {"utc_offset_seconds":3600,"current":{"time":"2026-12-09T08:00","temperature_2m":1,"weather_code":0,"is_day":1},
             "daily":{"time":["2026-12-09","2026-12-10"],"sunrise":["2026-12-09T08:04","2026-12-10T08:05"],"sunset":["2026-12-09T15:53","2026-12-10T15:53"]}}
            """;
        var r = OpenMeteo.ParseForecast(json, false);
        Assert.Equal(At(8, 4), r.Sunrise);
        Assert.Equal(At(15, 53), r.Sunset);

        var none = OpenMeteo.ParseForecast("""{"utc_offset_seconds":0,"current":{"time":"2026-12-09T08:00","temperature_2m":1,"weather_code":0}}""", false);
        Assert.Null(none.Sunrise);
        Assert.Null(none.Sunset);
    }

    [Fact]
    public void The_request_asks_for_todays_sunrise_and_sunset() =>
        Assert.Contains("daily=sunrise,sunset", OpenMeteo.ForecastUri(new WeatherPlace("x", 1, 2), false).Query);

    [Fact]
    public void Live_is_a_background_a_layout_can_name() =>
        Assert.Equal(Backdrops.Live, Backdrops.Known("live"));
}
