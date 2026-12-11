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

    /// <summary>Shows where a prompt tile's job has got to: its state line, lit while it matters; null forgets it.</summary>
    public void ShowJob(string? text, bool lit)
    {
        IsOn = lit;
        LiveText = text;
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
            Changed(nameof(StripOutline));
        }
    }

    public Color Outline => IsSelected ? Theme.Text : Theme.GlassEdge;

    /// <summary>A tile drawn as page buttons: each button has its own edge, so the tile is outlined only when picked.</summary>
    public Color StripOutline => IsSelected ? Theme.Text : Colors.Transparent;

    /// <summary>A sensor with no reading yet shows a dash rather than claiming to be on.</summary>
    public string State => Kind == TileKind.Sensor ? LiveText ?? Definition.OnText ?? "—"
        : LiveText is { } live ? live
        : IsOn ? Definition.OnText ?? (Kind == TileKind.Action ? "Running" : Brightness is { } level ? $"On · {level}%" : "On")
        : Definition.OffText ?? (Kind == TileKind.Action ? "Tap to run" : "Off");
    /// <summary>
    /// A toggle is in its colour while on and in a dimmer version of it while off. Anything else (an
    /// action, a reading) has nothing to be off, so it is always in its colour, a little stronger while
    /// it is running.
    /// </summary>
    bool Dimmed => Kind == TileKind.Toggle && !IsOn;

    // Glass over the backdrop: clear when off, coloured by the accent when lit.
    public Color Background => Dimmed ? Theme.Glass : Theme.GlassTint(Accent, Kind != TileKind.Toggle && IsOn ? 0.30f : 0.22f);
    public Color IconColor => Dimmed ? Theme.Tint(Accent, 0.5f) : Accent;
    public Color StateColor => Dimmed ? Theme.Tint(Accent, 0.6f) : Theme.Soft(Accent);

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
            PropertyChanged?.Invoke(this, new(nameof(ShowsRail)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Title => Definition.Title;
    public bool IsHome => Definition.Style == PageStyle.Home;

    /// <summary>
    /// A tab of the home page (<see cref="HomeTabs"/>): drawn beside the home page's clock, in its
    /// <see cref="Tabs"/>, rather than as a page of its own.
    /// </summary>
    public bool IsTab { get; init; }

    /// <summary>The icon the page is shown by, its own or a default (<see cref="PageJumps.IconOf(PageDefinition, bool)"/>).</summary>
    public string Icon => PageJumps.IconOf(Definition, IsTab);

    /// <summary>The first page, which the others' home button goes back to.</summary>
    public bool IsFirst { get; init; }

    /// <summary>
    /// The most buttons the column beside the clock holds, as many as fit its height: the tabs first,
    /// then the pages, the last place opening the list of pages when there are more than fit.
    /// </summary>
    public const int MaxRailButtons = 6;

    /// <summary>
    /// On the home page, its grids, in order: its own and then each tab's. A list of one, the home page
    /// alone, when it has no tabs; empty on every other page.
    /// </summary>
    public IReadOnlyList<PageState> Tabs { get; private set; } = [];

    public bool HasTabs => Tabs.Count > 1;

    int currentTab;

    /// <summary>
    /// On the home page, which of its <see cref="Tabs"/> is in view beside the clock: set by a tap on
    /// its button or a swipe, and by the panel going back home.
    /// </summary>
    public int CurrentTab
    {
        get => currentTab;
        set
        {
            value = Math.Clamp(value, 0, Math.Max(0, Tabs.Count - 1));
            if (currentTab == value) return;
            currentTab = value;
            PropertyChanged?.Invoke(this, new(nameof(CurrentTab)));
        }
    }

    /// <summary>On a home page, the pages its buttons go to: every page but it and its tabs. Empty on other pages.</summary>
    public IReadOnlyList<PageState> ButtonPages { get; private set; } = [];

    /// <summary>Whether a home page draws buttons for the other pages: turned on, and there is a page to go to.</summary>
    public bool ShowsPageButtons => IsHome && !IsTab && Definition.PageButtons && ButtonPages.Count > 0;

    /// <summary>Whether a home page draws its column of buttons by the clock: for its tabs, its pages, or both.</summary>
    public bool ShowsRail => HasTabs || ShowsPageButtons;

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

    /// <summary>
    /// The pages of a layout, ready to draw, in the layout's order, tabs included
    /// (<see cref="IsTab"/>); <paramref name="initiallyOn"/> names tiles to show lit.
    /// </summary>
    public static IReadOnlyList<PageState> From(PanelLayout layout, IReadOnlySet<string>? initiallyOn = null)
    {
        layout = HomeTabs.Settle(layout); // a home-style page past the tabs is drawn as a grid page
        var homes = HomeTabs.Count(layout.Pages);
        var pages = layout.Pages
            .Select((p, i) => new PageState(p, p.Tiles
                .Select(t => new TileState(t) { IsOn = initiallyOn?.Contains(t.Id) == true })
                .ToList()) { IsFirst = i == 0, IsTab = i > 0 && i < homes })
            .ToList();
        if (homes > 0) pages[0].Tabs = pages.Take(homes).ToList();
        // The buttons hold the other pages' own states, so a page renamed or given a new icon in the
        // designer shows on the home page's button without a rebuild.
        foreach (var page in pages.Where(p => p.IsHome && !p.IsTab))
            page.ButtonPages = pages.Where(p => p != page && !p.IsTab).ToList();
        return pages;
    }
}
