namespace EchoPanel.Core.HomeAssistant;

public enum ImportMakes { Widget, Action }

/// <summary>A kind of Home Assistant entity an import offers, and what each one becomes.</summary>
/// <param name="Label">What the import screen calls the kind: "Lights".</param>
/// <param name="Tap">For a widget, what tapping it does.</param>
/// <param name="Service">For an action, the service it calls on the entity.</param>
/// <param name="ShownAtFirst">The kind is ticked when the screen opens.</param>
/// <param name="Icon">The icon when nothing better is known.</param>
public sealed record ImportKind(string Domain, string Label, ImportMakes Makes, WidgetTap Tap, string? Service, bool ShownAtFirst, string Icon);

/// <summary>An entity the import screen lists.</summary>
/// <param name="AlreadyAdded">The catalog already has what importing it would make.</param>
public sealed record ImportCandidate(HaEntity Entity, ImportKind Kind, string? Room, bool AlreadyAdded, string Icon);

/// <summary>
/// Import from Home Assistant: which entities to offer, and the widgets and actions they become.
/// The companion's import screen shows <see cref="Candidates"/> and adds the ticked ones with <see cref="Apply"/>.
/// </summary>
public static class HaImport
{
    public static IReadOnlyList<ImportKind> Kinds { get; } =
    [
        new("light", "Lights", ImportMakes.Widget, WidgetTap.Toggle, null, true, "lightbulb"),
        new("switch", "Switches", ImportMakes.Widget, WidgetTap.Toggle, null, true, "toggle-switch"),
        new("fan", "Fans", ImportMakes.Widget, WidgetTap.Toggle, null, true, "fan"),
        new("cover", "Covers", ImportMakes.Widget, WidgetTap.Toggle, null, true, "window-shutter"),
        new("scene", "Scenes", ImportMakes.Action, WidgetTap.Nothing, "scene.turn_on", true, "palette"),
        new("script", "Scripts", ImportMakes.Action, WidgetTap.Nothing, "script.turn_on", true, "script-text"),
        new("input_boolean", "Helpers", ImportMakes.Widget, WidgetTap.Toggle, null, false, "toggle-switch-outline"),
        new("lock", "Locks", ImportMakes.Widget, WidgetTap.Nothing, null, false, "lock"),
        new("sensor", "Sensors", ImportMakes.Widget, WidgetTap.Nothing, null, false, "gauge"),
        new("binary_sensor", "Binary sensors", ImportMakes.Widget, WidgetTap.Nothing, null, false, "checkbox-blank-circle-outline"),
        new("button", "Buttons", ImportMakes.Action, WidgetTap.Nothing, "button.press", false, "gesture-tap-button"),
    ];

    /// <summary>Icons for a device class, by domain, where Home Assistant gives the entity no icon of its own.</summary>
    static readonly Dictionary<(string Domain, string DeviceClass), string> DeviceClassIcons = new()
    {
        [("sensor", "temperature")] = "thermometer",
        [("sensor", "humidity")] = "water-percent",
        [("sensor", "power")] = "flash",
        [("sensor", "energy")] = "lightning-bolt",
        [("sensor", "battery")] = "battery",
        [("sensor", "illuminance")] = "brightness-5",
        [("sensor", "pressure")] = "gauge",
        [("sensor", "carbon_dioxide")] = "molecule-co2",
        [("binary_sensor", "door")] = "door",
        [("binary_sensor", "garage_door")] = "garage",
        [("binary_sensor", "window")] = "window-closed",
        [("binary_sensor", "motion")] = "motion-sensor",
        [("binary_sensor", "occupancy")] = "home-account",
        [("binary_sensor", "presence")] = "home-account",
        [("binary_sensor", "moisture")] = "water-alert",
        [("binary_sensor", "smoke")] = "smoke-detector",
        [("binary_sensor", "plug")] = "power-plug",
        [("cover", "blind")] = "blinds",
        [("cover", "curtain")] = "curtains",
        [("cover", "garage")] = "garage",
        [("cover", "gate")] = "gate",
        [("cover", "shutter")] = "window-shutter",
        [("cover", "door")] = "door",
    };

    static readonly Dictionary<string, ImportKind> ByDomain = Kinds.ToDictionary(k => k.Domain, StringComparer.Ordinal);

    /// <summary>
    /// Every entity of a kind the import offers, sorted by name, except leftovers, the companion's own reply script and, when the registries
    /// could be read (<paramref name="registry"/> not null), hidden, disabled and housekeeping entities.
    /// </summary>
    public static IReadOnlyList<ImportCandidate> Candidates(IEnumerable<HaEntity> states, IReadOnlyDictionary<string, HaRegistryEntry>? registry,
        TileCatalog catalog, Func<string, bool> hasIcon)
    {
        var widgets = catalog.Widgets.Select(w => w.EntityId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var actions = catalog.Actions.Select(a => a.EntityId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var list = new List<ImportCandidate>();
        foreach (var entity in states)
        {
            if (entity.Restored || entity.EntityId == Prompts.PromptReply.Service || !ByDomain.TryGetValue(entity.Domain, out var kind)) continue;
            var facts = registry?.GetValueOrDefault(entity.EntityId);
            if (facts is { Excluded: true }) continue;
            var added = (kind.Makes == ImportMakes.Widget ? widgets : actions).Contains(entity.EntityId);
            list.Add(new ImportCandidate(entity, kind, facts?.Room, added, IconFor(entity, kind, hasIcon)));
        }
        return list.OrderBy(c => c.Entity.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.Entity.EntityId, StringComparer.Ordinal).ToList();
    }

    /// <summary>The entity's own icon if the icon set has it, else its device class's, else the kind's.</summary>
    public static string IconFor(HaEntity entity, ImportKind kind, Func<string, bool> hasIcon)
    {
        if (entity.Icon is { } own && own.StartsWith("mdi:", StringComparison.Ordinal) && own[4..] is { Length: > 0 } name && hasIcon(name))
            return name;
        if (entity.DeviceClass is { } deviceClass && DeviceClassIcons.TryGetValue((kind.Domain, deviceClass), out var byClass) && hasIcon(byClass))
            return byClass;
        return kind.Icon;
    }

    /// <summary>
    /// <paramref name="catalog"/> with a widget or action for each of <paramref name="chosen"/> it doesn't
    /// already have (checked again here, as the catalog may have changed since they were listed), and how many of each were added.
    /// </summary>
    public static (TileCatalog Catalog, int Widgets, int Actions) Apply(TileCatalog catalog, IEnumerable<ImportCandidate> chosen)
    {
        int widgets = 0, actions = 0;
        foreach (var c in chosen)
        {
            var id = c.Entity.EntityId;
            if (c.Kind.Makes == ImportMakes.Widget)
            {
                if (catalog.Widgets.Any(w => w.EntityId == id)) continue;
                catalog = catalog.AddWidget(c.Entity.Name, out var made);
                catalog = catalog with { Widgets = catalog.Widgets.Select(w => w.Id == made ? w with { EntityId = id, Tap = c.Kind.Tap, Icon = c.Icon } : w).ToList() };
                widgets++;
            }
            else
            {
                if (catalog.Actions.Any(a => a.EntityId == id)) continue;
                catalog = catalog.AddAction(c.Entity.Name, out var made);
                catalog = catalog with { Actions = catalog.Actions.Select(a => a.Id == made ? a with { EntityId = id, Service = c.Kind.Service, Icon = c.Icon } : a).ToList() };
                actions++;
            }
        }
        return (catalog, widgets, actions);
    }

    /// <summary>"Added 18 widgets and 7 actions", leaving out a part that is zero.</summary>
    public static string Summary(int widgets, int actions)
    {
        var parts = new List<string>();
        if (widgets > 0) parts.Add(widgets == 1 ? "1 widget" : $"{widgets} widgets");
        if (actions > 0) parts.Add(actions == 1 ? "1 action" : $"{actions} actions");
        return parts.Count == 0 ? "Nothing was added" : "Added " + string.Join(" and ", parts);
    }
}
