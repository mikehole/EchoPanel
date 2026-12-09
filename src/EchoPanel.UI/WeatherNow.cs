using System.ComponentModel;
using EchoPanel.Core.Weather;

namespace EchoPanel.UI;

/// <summary>The home page's weather line. Like the clock, one for every page; hidden until there is a line to show.</summary>
public sealed class WeatherNow : INotifyPropertyChanged
{
    public static WeatherNow Instance { get; } = new();

    public string Glyph { get; private set; } = "";
    public string Text { get; private set; } = "";
    public bool IsVisible { get; private set; }

    /// <summary>Shows a line, or hides it with null.</summary>
    public void Show(WeatherLine? line)
    {
        var glyph = line is null ? "" : Mdi.Glyph(line.Icon);
        var text = line?.Text ?? "";
        if (glyph == Glyph && text == Text && IsVisible == (line is not null)) return;
        Glyph = glyph;
        Text = text;
        IsVisible = line is not null;
        PropertyChanged?.Invoke(this, new(nameof(Glyph)));
        PropertyChanged?.Invoke(this, new(nameof(Text)));
        PropertyChanged?.Invoke(this, new(nameof(IsVisible)));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
