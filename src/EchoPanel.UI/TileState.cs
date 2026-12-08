using System.ComponentModel;
using System.Runtime.CompilerServices;
using EchoPanel.Core;

namespace EchoPanel.UI;

/// <summary>A tile as drawn: its definition from the layout plus whether it is on now.</summary>
public sealed class TileState(TileDefinition definition) : INotifyPropertyChanged
{
    bool isOn;
    TileDefinition definition = definition;

    /// <summary>Replaced in place by the designer as a tile is edited, so the preview follows without being rebuilt.</summary>
    public TileDefinition Definition
    {
        get => definition;
        set
        {
            if (definition == value) return;
            definition = value;
            foreach (var name in (string[])[nameof(Definition), nameof(Label), nameof(Icon), nameof(Kind), nameof(Accent),
                                            nameof(State), nameof(Background), nameof(IconColor), nameof(StateColor)])
                Changed(name);
        }
    }

    public string Id => Definition.Id;
    public string Label => Definition.Label;
    public string Icon => Definition.Icon;
    public TileKind Kind => Definition.Kind;
    public Color Accent => Theme.Accent(Definition.Accent);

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

    bool isSelected;

    /// <summary>Picked in the designer: drawn with an outline. Never set on the panel itself.</summary>
    public bool IsSelected
    {
        get => isSelected;
        set
        {
            if (isSelected == value) return;
            isSelected = value;
            Changed();
            Changed(nameof(Outline));
        }
    }

    public Color Outline => IsSelected ? Theme.Text : Colors.Transparent;

    /// <summary>A sensor with no reading yet shows a dash rather than claiming to be on.</summary>
    public string State => Kind == TileKind.Sensor ? Definition.OnText ?? "—"
        : IsOn ? Definition.OnText ?? (Kind == TileKind.Action ? "Running" : "On")
        : Definition.OffText ?? (Kind == TileKind.Action ? "Tap to run" : "Off");
    public Color Background => IsOn ? Theme.Tint(Accent) : Theme.TileOff;
    public Color IconColor => IsOn || Kind == TileKind.Sensor ? Accent : Theme.TextMuted;
    public Color StateColor => IsOn ? Theme.Soft(Accent) : Theme.TextMuted;

    public event PropertyChangedEventHandler? PropertyChanged;
    void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}

/// <summary>A page as drawn.</summary>
public sealed class PageState(PageDefinition definition, IReadOnlyList<TileState> tiles) : INotifyPropertyChanged
{
    PageDefinition definition = definition;

    /// <summary>Replaced in place by the designer when only the title changes.</summary>
    public PageDefinition Definition
    {
        get => definition;
        set
        {
            if (definition == value) return;
            definition = value;
            PropertyChanged?.Invoke(this, new(nameof(Definition)));
            PropertyChanged?.Invoke(this, new(nameof(Title)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Title => Definition.Title;
    public bool IsHome => Definition.Style == PageStyle.Home;
    public IReadOnlyList<TileState> Tiles { get; } = tiles;

    /// <summary>The pages of a layout, ready to draw; <paramref name="initiallyOn"/> names tiles to show lit.</summary>
    public static IReadOnlyList<PageState> From(PanelLayout layout, IReadOnlySet<string>? initiallyOn = null) =>
        layout.Pages
            .Select(p => new PageState(p, p.Tiles
                .Select(t => new TileState(t) { IsOn = initiallyOn?.Contains(t.Id) == true })
                .ToList()))
            .ToList();
}
