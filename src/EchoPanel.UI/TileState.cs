using System.ComponentModel;
using System.Runtime.CompilerServices;
using EchoPanel.Core;
using EchoPanel.Core.HomeAssistant;
using EchoPanel.Core.Link;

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

    string? live;

    /// <summary>
    /// What Home Assistant says now, in place of the companion's snapshot: a sensor's reading, or
    /// "Unavailable" for a toggle that can't be worked. Null until the Show hears from Home Assistant.
    /// </summary>
    public string? LiveText
    {
        get => live;
        private set
        {
            if (live == value) return;
            live = value;
            Changed();
            Changed(nameof(State));
        }
    }

    /// <summary>States that mean off, idle or absent; anything else lights a toggle.</summary>
    static readonly HashSet<string> OffStates = new(StringComparer.OrdinalIgnoreCase)
    {
        "", "off", "closed", "idle", "paused", "standby", "locked", "not_home", "docked", "unavailable", "unknown",
    };

    int? brightness;

    /// <summary>A dimmable light's level, 1–100, while it is on; null otherwise.</summary>
    public int? Brightness
    {
        get => brightness;
        private set
        {
            if (brightness == value) return;
            brightness = value;
            Changed();
            Changed(nameof(State));
        }
    }

    /// <summary>The tile's light has a level to set: holding the tile offers a slider.</summary>
    public bool Dimmable { get; private set; }

    /// <summary>Shows the state Home Assistant reports for the tile's entity; null forgets it.</summary>
    public void Show(HaEntity? entity)
    {
        Dimmable = entity?.Dimmable == true;
        Brightness = entity?.Dimmable == true ? entity.BrightnessPercent : null;
        if (entity is null)
        {
            LiveText = null;
            return;
        }
        if (Kind == TileKind.Sensor)
        {
            LiveText = entity.StateText;
            return;
        }
        IsOn = !OffStates.Contains(entity.State);
        LiveText = entity.State is "unavailable" or "unknown" ? entity.StateText : null;
    }

    bool unavailable;

    /// <summary>Can't do anything now (a Zoom control with no meeting): drawn dimmed, and a tap does nothing.</summary>
    public bool Unavailable
    {
        get => unavailable;
        private set
        {
            if (unavailable == value) return;
            unavailable = value;
            Changed();
            Changed(nameof(Opacity));
        }
    }

    public double Opacity => Unavailable ? 0.45 : 1;

    /// <summary>The question to ask before a tap runs it, from the PC's reading ("Leave Stand-up?"); null to ask nothing.</summary>
    public string? Confirm { get; private set; }

    /// <summary>Shows what the companion says about a tile that runs on the PC; null forgets it.</summary>
    public void Show(PcReading? reading)
    {
        Confirm = reading?.Confirm;
        Unavailable = reading is { Available: false };
        if (reading is null)
        {
            LiveText = null;
            return;
        }
        // An action lights for a moment when tapped, not because of what the PC says.
        if (Kind != TileKind.Action) IsOn = reading.On;
        LiveText = reading.Text;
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
    public string State => Kind == TileKind.Sensor ? LiveText ?? Definition.OnText ?? "—"
        : LiveText is { } live ? live
        : IsOn ? Definition.OnText ?? (Kind == TileKind.Action ? "Running" : Brightness is { } level ? $"On · {level}%" : "On")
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

    /// <summary>Replaced in place by the designer when the page's style is the same.</summary>
    public PageDefinition Definition
    {
        get => definition;
        set
        {
            if (definition == value) return;
            definition = value;
            PropertyChanged?.Invoke(this, new(nameof(Definition)));
            PropertyChanged?.Invoke(this, new(nameof(Title)));
            PropertyChanged?.Invoke(this, new(nameof(Icon)));
            PropertyChanged?.Invoke(this, new(nameof(ShowsPageButtons)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Title => Definition.Title;
    public bool IsHome => Definition.Style == PageStyle.Home;

    /// <summary>The icon the page is shown by, its own or a default (<see cref="PageJumps.IconOf"/>).</summary>
    public string Icon => PageJumps.IconOf(Definition);

    /// <summary>The first page, which the others' home button goes back to.</summary>
    public bool IsFirst { get; init; }

    /// <summary>The most buttons beside the clock; with more pages than this, the last opens the list of pages.</summary>
    public const int MaxPageButtons = 4;

    /// <summary>On a home page, the pages its buttons go to: every other page. Empty on other pages.</summary>
    public IReadOnlyList<PageState> ButtonPages { get; private set; } = [];

    /// <summary>Whether a home page draws its column of page buttons: turned on, and there is a page to go to.</summary>
    public bool ShowsPageButtons => IsHome && Definition.PageButtons && ButtonPages.Count > 0;

    IReadOnlyList<TileState> tiles = tiles;

    /// <summary>Replaced in place by the designer when only the tiles change, so the carousel stays where it is.</summary>
    public IReadOnlyList<TileState> Tiles
    {
        get => tiles;
        set
        {
            if (ReferenceEquals(tiles, value)) return;
            tiles = value;
            PropertyChanged?.Invoke(this, new(nameof(Tiles)));
        }
    }

    /// <summary>The pages of a layout, ready to draw; <paramref name="initiallyOn"/> names tiles to show lit.</summary>
    public static IReadOnlyList<PageState> From(PanelLayout layout, IReadOnlySet<string>? initiallyOn = null)
    {
        var pages = layout.Pages
            .Select((p, i) => new PageState(p, p.Tiles
                .Select(t => new TileState(t) { IsOn = initiallyOn?.Contains(t.Id) == true })
                .ToList()) { IsFirst = i == 0 })
            .ToList();
        // The buttons hold the other pages' own states, so a page renamed or given a new icon in the
        // designer shows on the home page's button without a rebuild.
        foreach (var page in pages.Where(p => p.IsHome))
            page.ButtonPages = pages.Where(p => p != page).ToList();
        return pages;
    }
}
