using System.ComponentModel;
using System.Runtime.CompilerServices;
using EchoPanel.Core;

namespace EchoPanel.UI;

/// <summary>A tile as drawn: its definition from the layout plus whether it is on now.</summary>
public sealed class TileState(TileDefinition definition) : INotifyPropertyChanged
{
    bool isOn;

    public TileDefinition Definition { get; } = definition;
    public string Label => Definition.Label;
    public string Icon => Definition.Icon;
    public TileKind Kind => Definition.Kind;
    public Color Accent { get; } = Theme.Accent(definition.Accent);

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

    public string State => Kind == TileKind.Sensor || IsOn ? Definition.OnText ?? "On" : Definition.OffText ?? "Off";
    public Color Background => IsOn ? Theme.Tint(Accent) : Theme.TileOff;
    public Color IconColor => IsOn || Kind == TileKind.Sensor ? Accent : Theme.TextMuted;
    public Color StateColor => IsOn ? Theme.Soft(Accent) : Theme.TextMuted;

    public event PropertyChangedEventHandler? PropertyChanged;
    void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}

/// <summary>A page as drawn.</summary>
public sealed class PageState(PageDefinition definition, IReadOnlyList<TileState> tiles)
{
    public PageDefinition Definition { get; } = definition;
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
