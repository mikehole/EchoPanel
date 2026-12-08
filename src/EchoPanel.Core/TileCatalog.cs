using System.Text.Json.Serialization;

namespace EchoPanel.Core;

/// <summary>What a widget does when its tile is tapped.</summary>
public enum WidgetTap
{
    Nothing,
    /// <summary>Calls the entity's own domain's toggle service.</summary>
    Toggle,
    /// <summary>Runs one of the catalog's actions (<see cref="WidgetDefinition.ActionId"/>).</summary>
    RunAction,
}

/// <summary>Where a widget's state comes from.</summary>
public enum WidgetSource
{
    HomeAssistant,
    /// <summary>The Zoom app on the companion's PC (<see cref="WidgetDefinition.Zoom"/> says which part).</summary>
    Zoom,
}

/// <summary>The part of a Zoom meeting a widget shows; toggling it mutes, starts video, raises a hand or shares.</summary>
public enum ZoomPart { Microphone, Camera, Hand, Sharing, Meeting }

/// <summary>What an action does.</summary>
public enum ActionKind
{
    /// <summary>Calls a Home Assistant service (<see cref="ActionDefinition.Service"/>).</summary>
    HomeAssistant,
    /// <summary>Joins the Zoom meeting at <see cref="ActionDefinition.MeetingLink"/> on the PC.</summary>
    ZoomJoin,
    /// <summary>Leaves the Zoom meeting on the PC, once the Show has asked.</summary>
    ZoomLeave,
}

/// <summary>Shows one thing, a Home Assistant entity or a part of Zoom, and can do something when tapped.</summary>
public sealed record WidgetDefinition
{
    public required string Id { get; init; }
    public required string Name { get; init; }

    public WidgetSource Source { get; init; } = WidgetSource.HomeAssistant;

    /// <summary>The entity it shows, such as "light.kitchen", when it shows Home Assistant; null until one is chosen.</summary>
    public string? EntityId { get; init; }

    /// <summary>The part of Zoom it shows, when it shows Zoom.</summary>
    public ZoomPart Zoom { get; init; } = ZoomPart.Microphone;

    public WidgetTap Tap { get; init; } = WidgetTap.Nothing;
    public string? ActionId { get; init; }

    public string Icon { get; init; } = "gesture-tap";
    public string Accent { get; init; } = Accents.Amber;
}

/// <summary>
/// Does one thing: calls a Home Assistant service on an entity, such as scene.turn_on on
/// scene.movie_night, or joins or leaves a Zoom meeting on the PC.
/// </summary>
public sealed record ActionDefinition
{
    public required string Id { get; init; }
    public required string Name { get; init; }

    public ActionKind Does { get; init; } = ActionKind.HomeAssistant;

    /// <summary>The Zoom meeting's link, for <see cref="ActionKind.ZoomJoin"/>; it stays on the PC, passcode and all.</summary>
    public string? MeetingLink { get; init; }

    /// <summary>The service as domain.service, such as "scene.turn_on"; null until one is chosen.</summary>
    public string? Service { get; init; }

    /// <summary>The entity the service acts on; null until one is chosen.</summary>
    public string? EntityId { get; init; }

    public string Icon { get; init; } = "gesture-tap-button";
    public string Accent { get; init; } = Accents.Violet;
}

/// <summary>
/// The widgets and actions tiles are made from. A tile in a layout names one of them
/// (<see cref="TileDefinition.Uses"/>) and takes its name, icon and colour from it, so changing one
/// changes every tile that uses it, in every layout. With nothing here there is nothing to put on a page.
/// </summary>
public sealed record TileCatalog
{
    public int Version { get; init; } = CurrentVersion;
    public const int CurrentVersion = 1;
    public const int MaxNameLength = 40;

    public IReadOnlyList<WidgetDefinition> Widgets { get; init; } = [];
    public IReadOnlyList<ActionDefinition> Actions { get; init; } = [];

    [JsonIgnore]
    public bool IsEmpty => Widgets.Count == 0 && Actions.Count == 0;

    IEnumerable<string> Ids => Widgets.Select(w => w.Id).Concat(Actions.Select(a => a.Id));
    IEnumerable<string> Names => Widgets.Select(w => w.Name).Concat(Actions.Select(a => a.Name));

    public WidgetDefinition? FindWidget(string? id) => Widgets.FirstOrDefault(w => w.Id == id);
    public ActionDefinition? FindAction(string? id) => Actions.FirstOrDefault(a => a.Id == id);
    public bool Contains(string? id) => FindWidget(id) is not null || FindAction(id) is not null;

    /// <summary>The name of the widget or action with this id, or null.</summary>
    public string? NameOf(string? id) => FindWidget(id)?.Name ?? FindAction(id)?.Name;

    /// <summary>A name like <paramref name="wanted"/> that nothing here has yet, ignoring case: "Lounge", then "Lounge 2".</summary>
    public string UniqueName(string wanted, string? except = null)
    {
        var name = Clean(wanted) is { Length: > 0 } clean ? clean : "New";
        var taken = Widgets.Where(w => w.Id != except).Select(w => w.Name)
            .Concat(Actions.Where(a => a.Id != except).Select(a => a.Name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!taken.Contains(name)) return name;
        for (var n = 2; ; n++)
        {
            var suffix = $" {n}";
            var candidate = (name.Length + suffix.Length > MaxNameLength ? name[..(MaxNameLength - suffix.Length)] : name) + suffix;
            if (!taken.Contains(candidate)) return candidate;
        }
    }

    static string Clean(string name)
    {
        var trimmed = name.Trim();
        return trimmed.Length > MaxNameLength ? trimmed[..MaxNameLength].TrimEnd() : trimmed;
    }

    public TileCatalog AddWidget(string name, out string id)
    {
        id = LayoutRules.NewId("widget", Ids);
        return this with { Widgets = [.. Widgets, new WidgetDefinition { Id = id, Name = UniqueName(name) }] };
    }

    public TileCatalog AddAction(string name, out string id)
    {
        id = LayoutRules.NewId("action", Ids);
        return this with { Actions = [.. Actions, new ActionDefinition { Id = id, Name = UniqueName(name) }] };
    }

    /// <summary>
    /// Replaces a widget. Its name is kept unique and never blank: a blank one keeps the old name. A
    /// tap that runs an action naming no action that exists falls back to doing nothing.
    /// </summary>
    public TileCatalog Replace(WidgetDefinition widget)
    {
        var old = FindWidget(widget.Id) ?? throw new ArgumentException($"No widget '{widget.Id}'.", nameof(widget));
        var name = string.IsNullOrWhiteSpace(widget.Name) ? old.Name : UniqueName(widget.Name, except: widget.Id);
        var tapsAnAction = widget.Tap == WidgetTap.RunAction && FindAction(widget.ActionId) is not null;
        widget = widget with
        {
            Name = name,
            Tap = widget.Tap == WidgetTap.RunAction && !tapsAnAction ? WidgetTap.Nothing : widget.Tap,
            ActionId = tapsAnAction ? widget.ActionId : null,
        };
        return this with { Widgets = Widgets.Select(w => w.Id == widget.Id ? widget : w).ToList() };
    }

    public TileCatalog Replace(ActionDefinition action)
    {
        var old = FindAction(action.Id) ?? throw new ArgumentException($"No action '{action.Id}'.", nameof(action));
        var name = string.IsNullOrWhiteSpace(action.Name) ? old.Name : UniqueName(action.Name, except: action.Id);
        return this with { Actions = Actions.Select(a => a.Id == action.Id ? action with { Name = name } : a).ToList() };
    }

    /// <summary>Removes a widget or action. A widget whose tap ran a deleted action goes back to doing nothing.</summary>
    public TileCatalog Delete(string id) => this with
    {
        Widgets = Widgets.Where(w => w.Id != id)
            .Select(w => w.ActionId == id ? w with { Tap = WidgetTap.Nothing, ActionId = null } : w)
            .ToList(),
        Actions = Actions.Where(a => a.Id != id).ToList(),
    };

    /// <summary>
    /// The tile a layout entry draws as, from the widget or action it uses; null when it uses nothing
    /// that exists. <paramref name="stateText"/> gives an entity's current state as text, where known.
    /// </summary>
    public TileDefinition? Resolve(TileDefinition tile, Func<string, string?>? stateText = null)
    {
        if (FindWidget(tile.Uses) is { } widget)
        {
            var zoom = widget.Source == WidgetSource.Zoom;
            var entityId = zoom ? null : widget.EntityId;
            var reading = entityId is { } entity ? stateText?.Invoke(entity) : null;
            var runs = widget.Tap == WidgetTap.RunAction ? FindAction(widget.ActionId) : null;
            var runsHa = runs is { Does: ActionKind.HomeAssistant };
            return tile with
            {
                EntityId = entityId,
                TapService = widget.Tap switch
                {
                    WidgetTap.Toggle when entityId is not null => "homeassistant.toggle",
                    WidgetTap.RunAction when runsHa => runs!.Service,
                    _ => null,
                },
                TapEntityId = widget.Tap switch
                {
                    WidgetTap.Toggle => entityId,
                    WidgetTap.RunAction when runsHa => runs!.EntityId,
                    _ => null,
                },
                // A meeting has no toggle: leaving is an action, which asks first.
                RunsOnPc = (zoom && widget.Tap == WidgetTap.Toggle && widget.Zoom != ZoomPart.Meeting) || (runs is not null && !runsHa),
                Confirm = runs is { Does: ActionKind.ZoomLeave },
                Label = widget.Name,
                Icon = widget.Icon,
                Accent = widget.Accent,
                Kind = widget.Tap switch
                {
                    WidgetTap.Toggle => TileKind.Toggle,
                    _ => TileKind.Sensor,
                },
                OnText = widget.Tap == WidgetTap.Toggle ? null : reading,
                OffText = null,
            };
        }
        if (FindAction(tile.Uses) is { } action)
        {
            var ha = action.Does == ActionKind.HomeAssistant;
            return tile with
            {
                Label = action.Name, Icon = action.Icon, Accent = action.Accent, Kind = TileKind.Action, OnText = null, OffText = null,
                EntityId = null, TapService = ha ? action.Service : null, TapEntityId = ha ? action.EntityId : null,
                RunsOnPc = !ha, Confirm = action.Does == ActionKind.ZoomLeave,
            };
        }
        return null;
    }

    /// <summary>A layout as the Show draws it: every tile filled in from what it uses, and tiles using nothing that exists left out.</summary>
    public PanelLayout Resolve(PanelLayout layout, Func<string, string?>? stateText = null) => layout with
    {
        Pages = layout.Pages
            .Select(p => p with { Tiles = p.Tiles.Select(t => Resolve(t, stateText)).OfType<TileDefinition>().ToList() })
            .ToList(),
    };

    /// <summary>Every layout resolved (<see cref="Resolve(PanelLayout, Func{string, string?}?)"/>).</summary>
    public LayoutLibrary Resolve(LayoutLibrary library) => library with
    {
        Layouts = library.Layouts.Select(l => l with { Layout = Resolve(l.Layout) }).ToList(),
    };

    /// <summary>How many tiles use the widget or action, across every layout.</summary>
    public static int TilesUsing(LayoutLibrary library, string id) =>
        library.Layouts.Sum(l => l.Layout.Pages.Sum(p => p.Tiles.Count(t => t.Uses == id)));

    /// <summary>Every layout with the tiles that use <paramref name="id"/> taken off.</summary>
    public static LayoutLibrary WithoutTilesUsing(LayoutLibrary library, string id) => library with
    {
        Layouts = library.Layouts
            .Select(l => l with { Layout = l.Layout with { Pages = l.Layout.Pages.Select(p => p with { Tiles = p.Tiles.Where(t => t.Uses != id).ToList() }).ToList() } })
            .ToList(),
    };

    /// <summary>
    /// Tiles from before the catalog draw what they hold themselves. Each becomes a widget, or an
    /// action for an action tile, linked to nothing in Home Assistant yet; tiles that look the same
    /// share one. Returns null when every tile already uses something.
    /// </summary>
    public (TileCatalog Catalog, LayoutLibrary Library)? Adopt(LayoutLibrary library)
    {
        if (library.Layouts.All(l => l.Layout.Pages.All(p => p.Tiles.All(t => t.Uses is not null)))) return null;

        var catalog = this;
        var made = new Dictionary<(string, string, string, bool), string>();
        string For(TileDefinition tile)
        {
            var isAction = tile.Kind == TileKind.Action;
            var key = (tile.Label.Trim().ToLowerInvariant(), tile.Icon, tile.Accent, isAction);
            if (made.TryGetValue(key, out var existing)) return existing;
            string id;
            if (isAction)
            {
                catalog = catalog.AddAction(tile.Label, out id);
                var added = catalog.FindAction(id)!;
                catalog = catalog with { Actions = catalog.Actions.Select(a => a.Id == id ? added with { Icon = tile.Icon, Accent = tile.Accent } : a).ToList() };
            }
            else
            {
                catalog = catalog.AddWidget(tile.Label, out id);
                var added = catalog.FindWidget(id)!;
                var tap = tile.Kind == TileKind.Toggle ? WidgetTap.Toggle : WidgetTap.Nothing;
                catalog = catalog with { Widgets = catalog.Widgets.Select(w => w.Id == id ? added with { Icon = tile.Icon, Accent = tile.Accent, Tap = tap } : w).ToList() };
            }
            made[key] = id;
            return id;
        }

        var adopted = library with
        {
            Layouts = library.Layouts
                .Select(l => l with
                {
                    Layout = l.Layout with
                    {
                        Pages = l.Layout.Pages
                            .Select(p => p with { Tiles = p.Tiles.Select(t => t.Uses is not null ? t : t with { Uses = For(t) }).ToList() })
                            .ToList(),
                    },
                })
                .ToList(),
        };
        return (catalog, adopted);
    }
}
