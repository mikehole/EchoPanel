using System.Text.Json;
using EchoPanel.Core;
using EchoPanel.Core.Weather;
using EchoPanel.UI;

namespace EchoPanel.Panel;

/// <summary>
/// The Show's own weather, fetched from Open-Meteo for the place in its settings, so it needs neither
/// the PC nor Home Assistant. The last reading is kept, so after a restart or with the internet down
/// the line still shows while the reading is fresh (<see cref="WeatherReport.MaxAge"/>), then hides.
/// </summary>
sealed class WeatherFeed
{
    const string CacheKey = "weather.last";
    static readonly TimeSpan Every = TimeSpan.FromMinutes(20);
    static readonly TimeSpan Retry = TimeSpan.FromMinutes(5);

    sealed record Cached(WeatherPlace Place, bool Fahrenheit, WeatherReport Report);

    readonly OpenMeteo source = new(new HttpClient { Timeout = TimeSpan.FromSeconds(20) });
    WeatherPlace? place;
    bool fahrenheit;
    bool clock24Hour = true;
    Cached? last = Load();
    DateTimeOffset nextFetch = DateTimeOffset.MinValue;
    bool fetching;

    /// <summary>Redraws every minute, so "from 15:00" passes on time, and fetches when one is due.</summary>
    public void Start(IDispatcher dispatcher) =>
        dispatcher.StartTimer(TimeSpan.FromMinutes(1), () => { Tick(); return true; });

    public void Use(PanelSettings settings)
    {
        if (settings.Weather != place || settings.Fahrenheit != fahrenheit) nextFetch = DateTimeOffset.MinValue;
        place = settings.Weather;
        fahrenheit = settings.Fahrenheit;
        clock24Hour = settings.Clock24Hour;
        Tick();
    }

    void Tick()
    {
        Show();
        if (place is { } p && !fetching && DateTimeOffset.Now >= nextFetch) _ = Fetch(p, fahrenheit);
    }

    void Show()
    {
        var now = DateTimeOffset.Now;
        var report = place is not null && last is { } c && c.Place == place && c.Fahrenheit == fahrenheit && c.Report.IsFresh(now)
            ? c.Report : null;
        WeatherNow.Instance.Show(report is null ? null : WeatherLine.For(report, now, clock24Hour));
        SkyNow.Instance.Use(report); // the Live background
    }

    async Task Fetch(WeatherPlace forPlace, bool forFahrenheit)
    {
        fetching = true;
        DateTimeOffset next;
        try
        {
            last = new(forPlace, forFahrenheit, await source.Forecast(forPlace, forFahrenheit));
            Save(last);
            next = DateTimeOffset.Now + Every;
        }
        catch (WeatherException) { next = DateTimeOffset.Now + Retry; }
        catch (Exception) { next = DateTimeOffset.Now + Retry; } // never let the weather take the panel down
        MainThread.BeginInvokeOnMainThread(() =>
        {
            fetching = false;
            // The place may have changed while this was being fetched: then fetch again now.
            nextFetch = forPlace == place && forFahrenheit == fahrenheit ? next : DateTimeOffset.MinValue;
            Tick();
        });
    }

    static Cached? Load()
    {
        try
        {
            return Preferences.Get(CacheKey, null) is { } json ? JsonSerializer.Deserialize<Cached>(json, LayoutJson.Options) : null;
        }
        catch (JsonException) { return null; }
    }

    static void Save(Cached cached) => Preferences.Set(CacheKey, JsonSerializer.Serialize(cached, LayoutJson.Options));
}
