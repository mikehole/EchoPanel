using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace EchoPanel.Models;

public enum TileKind
{
    /// <summary>Something that is on or off: a light, a switch, a lock.</summary>
    Toggle,
    /// <summary>Something that is run, not held: a scene or a script. Lights up briefly when tapped.</summary>
    Action,
    /// <summary>A reading: a temperature, a door contact. Tapping it does nothing yet.</summary>
    Sensor,
}

public sealed class Tile : INotifyPropertyChanged
{
    bool isOn;
    string onText = "On";
    string offText = "Off";

    public required string Label { get; init; }
    public required string Icon { get; init; }
    public Color Accent { get; init; } = Theme.Amber;
    public TileKind Kind { get; init; } = TileKind.Toggle;

    public string OnText { get => onText; set { onText = value; Changed(nameof(State)); } }
    public string OffText { get => offText; set { offText = value; Changed(nameof(State)); } }

    public bool IsOn
    {
        get => isOn;
        set
        {
            if (isOn == value) return;
            isOn = value;
            Changed();
            Changed(nameof(State));
            Changed(nameof(Background));
            Changed(nameof(IconColor));
            Changed(nameof(StateColor));
        }
    }

    public string State => Kind == TileKind.Sensor || IsOn ? OnText : OffText;
    public Color Background => IsOn ? Theme.Tint(Accent) : Theme.TileOff;
    public Color IconColor => IsOn || Kind == TileKind.Sensor ? Accent : Theme.TextMuted;
    public Color StateColor => IsOn ? Theme.Soft(Accent) : Theme.TextMuted;

    public event PropertyChangedEventHandler? PropertyChanged;
    void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}

public sealed class PanelPage
{
    public required string Title { get; init; }
    public bool IsHome { get; init; }
    public required IReadOnlyList<Tile> Tiles { get; init; }
}
