using EchoPanel.Core.Weather;

namespace EchoPanel.Core;

/// <summary>
/// One panel's own settings, kept by the companion with the panel's pairing and sent to the panel
/// alongside its layout.
/// </summary>
public sealed record PanelSettings
{
    public const string DefaultName = "Echo Show";
    public const int MaxNameLength = 40;
    public const int MinBrightness = 5;

    /// <summary>The choices the designer offers for <see cref="ReturnHomeSeconds"/>; 0 is never.</summary>
    public static readonly IReadOnlyList<int> ReturnHomeChoices = [0, 30, 60, 120, 300, 600];

    /// <summary>Shown on the home page and in the companion's list of panels.</summary>
    public string Name { get; init; } = DefaultName;

    /// <summary>How long the panel waits on another page before sliding home; 0 never does.</summary>
    public int ReturnHomeSeconds { get; init; } = 120;

    /// <summary>Screen brightness in percent.</summary>
    public int Brightness { get; init; } = 100;

    /// <summary>Between <see cref="NightFrom"/> and <see cref="NightTo"/> the screen is at <see cref="NightBrightness"/>.</summary>
    public bool NightDimming { get; init; }
    public int NightBrightness { get; init; } = 15;
    public TimeOnly NightFrom { get; init; } = new(22, 0);
    public TimeOnly NightTo { get; init; } = new(7, 0);

    public bool Clock24Hour { get; init; } = true;

    /// <summary>
    /// Which of the companion's layouts the Show draws (<see cref="LayoutLibrary"/>); null, or one
    /// that has since been deleted, means the default. The companion acts on it; the panel ignores it.
    /// </summary>
    public string? LayoutId { get; init; }

    /// <summary>
    /// Where the home page's weather is for; null shows no weather. The Show fetches it itself from
    /// Open-Meteo, so it keeps working with the PC off. A panel from before weather ignores it.
    /// </summary>
    public WeatherPlace? Weather { get; init; }

    /// <summary>Temperatures in °F rather than °C.</summary>
    public bool Fahrenheit { get; init; }

    /// <summary>The same settings with every value in range, whatever was sent or saved.</summary>
    public PanelSettings Normalised()
    {
        var name = new string((Name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (name.Length > MaxNameLength) name = name[..MaxNameLength].TrimEnd();
        return this with
        {
            Name = name.Length == 0 ? DefaultName : name,
            ReturnHomeSeconds = Math.Clamp(ReturnHomeSeconds, 0, 3600),
            Brightness = Math.Clamp(Brightness, MinBrightness, 100),
            NightBrightness = Math.Clamp(NightBrightness, 1, 100),
            Weather = Weather?.Normalised(),
        };
    }

    /// <summary>Whether <paramref name="now"/> is in the night window, which may run past midnight.</summary>
    public bool IsNight(TimeOnly now)
    {
        if (!NightDimming || NightFrom == NightTo) return false;
        return NightFrom < NightTo
            ? now >= NightFrom && now < NightTo
            : now >= NightFrom || now < NightTo;
    }

    /// <summary>The brightness the screen should have at <paramref name="now"/>, in percent.</summary>
    public int BrightnessAt(TimeOnly now) => IsNight(now) ? NightBrightness : Brightness;

    public TimeSpan? ReturnHomeAfter => ReturnHomeSeconds <= 0 ? null : TimeSpan.FromSeconds(ReturnHomeSeconds);
}
