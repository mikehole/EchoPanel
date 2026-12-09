namespace EchoPanel.Core.Weather;

/// <summary>
/// Where a Show's weather is for: a name to show in the companion and a position. Positions are kept
/// to two decimal places (about a kilometre), which is all a forecast needs and all that leaves the Show.
/// </summary>
public sealed record WeatherPlace(string Name, double Latitude, double Longitude)
{
    public const int MaxNameLength = 80;

    /// <summary>The same place with a clean name and the position rounded and in range.</summary>
    public WeatherPlace Normalised()
    {
        var name = new string((Name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (name.Length > MaxNameLength) name = name[..MaxNameLength].TrimEnd();
        return new(
            name.Length == 0 ? "Unnamed place" : name,
            Math.Round(Math.Clamp(Finite(Latitude), -90, 90), 2),
            Math.Round(Math.Clamp(Finite(Longitude), -180, 180), 2));
    }

    static double Finite(double value) => double.IsFinite(value) ? value : 0;
}
