using System.Text.Json;
using EchoPanel.Core.HomeAssistant;

namespace EchoPanel.Core.Tests;

public sealed class HaImportTests
{
    static readonly HashSet<string> IconSet = ["ceiling-light", "thermometer", "gauge", "lightbulb", "palette", "door"];
    static bool Has(string icon) => IconSet.Contains(icon);

    static HaEntity E(string id, string? name = null, string state = "on", string? icon = null, string? deviceClass = null, bool restored = false) =>
        new(id, state, name, null, Icon: icon, DeviceClass: deviceClass, Restored: restored);

    static IReadOnlyList<ImportCandidate> List(IEnumerable<HaEntity> states, IReadOnlyDictionary<string, HaRegistryEntry>? registry = null, TileCatalog? catalog = null) =>
        HaImport.Candidates(states, registry, catalog ?? new TileCatalog(), Has);

    static IReadOnlyDictionary<string, HaRegistryEntry> Registry(string entities, string devices = "[]", string areas = "[]")
    {
        using var e = JsonDocument.Parse(entities);
        using var d = JsonDocument.Parse(devices);
        using var a = JsonDocument.Parse(areas);
        return HaRegistry.Read(e.RootElement, d.RootElement, a.RootElement);
    }

    [Fact]
    public void Each_kind_becomes_what_the_spec_says()
    {
        var found = List([E("light.a"), E("lock.a"), E("scene.a"), E("button.a")]).ToDictionary(c => c.Entity.EntityId);

        Assert.Equal((ImportMakes.Widget, WidgetTap.Toggle), (found["light.a"].Kind.Makes, found["light.a"].Kind.Tap));
        Assert.Equal((ImportMakes.Widget, WidgetTap.Nothing), (found["lock.a"].Kind.Makes, found["lock.a"].Kind.Tap));
        Assert.Equal((ImportMakes.Action, "scene.turn_on"), (found["scene.a"].Kind.Makes, found["scene.a"].Kind.Service));
        Assert.Equal((ImportMakes.Action, "button.press"), (found["button.a"].Kind.Makes, found["button.a"].Kind.Service));
        Assert.Equal(["light", "switch", "fan", "cover", "scene", "script"], HaImport.Kinds.Where(k => k.ShownAtFirst).Select(k => k.Domain));
        Assert.Equal(11, HaImport.Kinds.Count);
    }

    [Fact]
    public void Other_domains_are_not_listed() =>
        Assert.Empty(List([E("device_tracker.p"), E("update.x"), E("sun.sun")]));

    [Fact]
    public void The_companions_own_reply_script_is_not_listed() =>
        Assert.Equal(["script.movie"], List([E("script.echopanel_reply"), E("script.movie")]).Select(c => c.Entity.EntityId));

    [Fact]
    public void Hidden_disabled_and_housekeeping_entities_are_not_listed()
    {
        var registry = Registry("""
            [
              {"entity_id":"light.hidden","hidden_by":"user","disabled_by":null,"entity_category":null},
              {"entity_id":"light.disabled","hidden_by":null,"disabled_by":"integration","entity_category":null},
              {"entity_id":"switch.firmware","hidden_by":null,"disabled_by":null,"entity_category":"diagnostic"},
              {"entity_id":"light.ok","hidden_by":null,"disabled_by":null,"entity_category":null}
            ]
            """);

        var listed = List([E("light.hidden"), E("light.disabled"), E("switch.firmware"), E("light.ok")], registry);

        Assert.Equal(["light.ok"], listed.Select(c => c.Entity.EntityId));
    }

    [Fact]
    public void Entities_of_home_assistants_own_services_are_not_listed()
    {
        var registry = Registry(
            """
            [
              {"entity_id":"sensor.backup_last_attempted_automatic_backup","device_id":"backup"},
              {"entity_id":"sensor.lamp_power","device_id":"plug"}
            ]
            """,
            """[{"id":"backup","entry_type":"service","area_id":null},{"id":"plug","entry_type":null,"area_id":null}]""");

        var listed = List([E("sensor.backup_last_attempted_automatic_backup"), E("sensor.lamp_power")], registry);

        Assert.Equal(["sensor.lamp_power"], listed.Select(c => c.Entity.EntityId));
    }

    [Fact]
    public void Leftovers_are_not_listed_but_unavailable_ones_are()
    {
        var listed = List([E("light.gone", restored: true, state: "unavailable"), E("light.wall", state: "unavailable")]);

        Assert.Equal(["light.wall"], listed.Select(c => c.Entity.EntityId));
    }

    [Fact]
    public void Room_is_the_entitys_area_else_its_devices()
    {
        var registry = Registry(
            """
            [
              {"entity_id":"light.k","area_id":"kitchen","device_id":"d1"},
              {"entity_id":"light.l","area_id":null,"device_id":"d2"},
              {"entity_id":"light.n","area_id":null,"device_id":null}
            ]
            """,
            """[{"id":"d1","area_id":"lounge"},{"id":"d2","area_id":"lounge"}]""",
            """[{"area_id":"kitchen","name":"Kitchen"},{"area_id":"lounge","name":"Lounge"}]""");

        var rooms = List([E("light.k"), E("light.l"), E("light.n")], registry).ToDictionary(c => c.Entity.EntityId, c => c.Room);

        Assert.Equal("Kitchen", rooms["light.k"]);
        Assert.Equal("Lounge", rooms["light.l"]);
        Assert.Null(rooms["light.n"]);
    }

    [Fact]
    public void Without_registries_everything_of_the_kind_is_listed_with_no_room()
    {
        var c = Assert.Single(List([E("light.k")], registry: null));
        Assert.Null(c.Room);
    }

    [Fact]
    public void Already_added_means_the_same_thing_the_import_would_make()
    {
        var withWidget = new TileCatalog { Widgets = [new WidgetDefinition { Id = "w", Name = "K", EntityId = "light.k" }] };
        var withAction = new TileCatalog { Actions = [new ActionDefinition { Id = "a", Name = "K on", Service = "light.turn_on", EntityId = "light.k" }] };

        Assert.True(Assert.Single(List([E("light.k")], catalog: withWidget)).AlreadyAdded);
        Assert.False(Assert.Single(List([E("light.k")], catalog: withAction)).AlreadyAdded);
    }

    [Fact]
    public void Icon_falls_back_when_the_set_lacks_it()
    {
        var light = HaImport.Kinds.First(k => k.Domain == "light");
        var sensor = HaImport.Kinds.First(k => k.Domain == "sensor");

        Assert.Equal("ceiling-light", HaImport.IconFor(E("light.k", icon: "mdi:ceiling-light"), light, Has));
        Assert.Equal("thermometer", HaImport.IconFor(E("sensor.t", icon: "hass:lightbulb", deviceClass: "temperature"), sensor, Has));
        Assert.Equal("thermometer", HaImport.IconFor(E("sensor.t", icon: "mdi:not-real", deviceClass: "temperature"), sensor, Has));
        Assert.Equal("gauge", HaImport.IconFor(E("sensor.x", icon: "mdi:not-real"), sensor, Has));
    }

    [Fact]
    public void Apply_makes_widgets_and_actions_wired_as_listed()
    {
        var chosen = List([E("light.k", "Kitchen"), E("scene.m", "Movie night")]);

        var (catalog, widgets, actions) = HaImport.Apply(new TileCatalog(), chosen);

        var w = Assert.Single(catalog.Widgets);
        Assert.Equal(("light.k", WidgetTap.Toggle, "Kitchen"), (w.EntityId, w.Tap, w.Name));
        var a = Assert.Single(catalog.Actions);
        Assert.Equal(("scene.turn_on", "scene.m", "Movie night"), (a.Service, a.EntityId, a.Name));
        Assert.Equal((1, 1), (widgets, actions));
    }

    [Fact]
    public void Apply_skips_what_the_catalog_already_has()
    {
        var chosen = List([E("light.k", "Kitchen"), E("light.h", "Hall")]);
        var since = new TileCatalog { Widgets = [new WidgetDefinition { Id = "w", Name = "Kitchen", EntityId = "light.k" }] };

        var (catalog, widgets, _) = HaImport.Apply(since, chosen);

        Assert.Single(catalog.Widgets, x => x.EntityId == "light.k");
        Assert.Equal(1, widgets);
    }

    [Fact]
    public void Same_names_import_as_distinct_names()
    {
        var (catalog, _, _) = HaImport.Apply(new TileCatalog(), List([E("light.a", "Ceiling light"), E("light.b", "Ceiling light")]));

        Assert.Equal(2, catalog.Widgets.Select(w => w.Name).Distinct().Count());
    }

    [Fact]
    public void Summary_reads_naturally()
    {
        Assert.Equal("Added 18 widgets and 7 actions", HaImport.Summary(18, 7));
        Assert.Equal("Added 1 widget", HaImport.Summary(1, 0));
        Assert.Equal("Added 3 actions", HaImport.Summary(0, 3));
    }
}
