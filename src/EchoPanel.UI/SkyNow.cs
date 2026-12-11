using EchoPanel.Core.Weather;

namespace EchoPanel.UI;

/// <summary>
/// The sky outside, for the Live background: from the Show's last weather reading and the clock. Like
/// the clock, one for every page. Without a reading (the companion has none) it is a clear sky by the clock.
/// </summary>
public sealed class SkyNow
{
    public static SkyNow Instance { get; } = new();

    WeatherReport? report;

    public SkyConditions Current { get; private set; } = SkyConditions.For(null, DateTimeOffset.Now);

    /// <summary>The sky changed: dawn came, or the weather turned.</summary>
    public event EventHandler? Changed;

    /// <summary>The Show's latest reading, or null when it has none for its place.</summary>
    public void Use(WeatherReport? latest)
    {
        report = latest;
        Refresh();
    }

    /// <summary>Works the sky out again for now; called every minute by whatever shows it.</summary>
    public void Refresh()
    {
        var next = SkyConditions.For(report, DateTimeOffset.Now);
        if (next == Current) return;
        Current = next;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
