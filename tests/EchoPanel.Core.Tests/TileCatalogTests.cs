namespace EchoPanel.Core.Tests;

public sealed class TileCatalogTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("echopanel-catalog-").FullName;

    public void Dispose() => Directory.Delete(dir, recursive: true);

    static PanelLayout With(params TileDefinition[] tiles) =>
        new() { Pages = [new PageDefinition { Id = "home", Title = "Home", Style = PageStyle.Home, Tiles = tiles }] };

    static TileDefinition Using(string id, string uses) => new() { Id = id, Label = "x", Icon = "x", Uses = uses };

    [Fact]
    public void Nothing_defined_is_nothing_to_add()
    {
        Assert.True(new TileCatalog().IsEmpty);
        Assert.False(new TileCatalog().AddAction("Movie night", out _).IsEmpty);
    }

    [Fact]
    public void Names_stay_unique_ignoring_case_and_are_never_blank()
    {
        var catalog = new TileCatalog().AddWidget("Kitchen", out var a).AddAction("kitchen", out var b);
        Assert.Equal("kitchen 2", catalog.NameOf(b));

        catalog = catalog.Replace(catalog.FindAction(b)! with { Name = "KITCHEN" });
        Assert.Equal("KITCHEN 2", catalog.NameOf(b));
        catalog = catalog.Replace(catalog.FindWidget(a)! with { Name = "   " });
        Assert.Equal("Kitchen", catalog.NameOf(a));
    }

    [Fact]
    public void A_widget_is_drawn_from_its_definition_with_the_entitys_reading()
    {
        var catalog = new TileCatalog().AddWidget("Outside", out var id);
        catalog = catalog.Replace(catalog.FindWidget(id)! with { EntityId = "sensor.outside", Icon = "thermometer", Accent = Accents.Coral });

        var drawn = catalog.Resolve(Using("t1", id), e => e == "sensor.outside" ? "4.5 °C" : null)!;
        Assert.Equal(("Outside", "thermometer", Accents.Coral, TileKind.Sensor, "4.5 °C"), (drawn.Label, drawn.Icon, drawn.Accent, drawn.Kind, drawn.OnText));
        Assert.Equal("t1", drawn.Id);
    }

    [Fact]
    public void A_widget_that_toggles_draws_as_a_toggle_and_an_action_as_an_action()
    {
        var catalog = new TileCatalog().AddWidget("Lamp", out var lamp).AddAction("Movie night", out var movie);
        catalog = catalog.Replace(catalog.FindWidget(lamp)! with { EntityId = "light.lamp", Tap = WidgetTap.Toggle });
        Assert.Equal(TileKind.Toggle, catalog.Resolve(Using("t1", lamp), _ => "On")!.Kind);
        Assert.Null(catalog.Resolve(Using("t1", lamp), _ => "On")!.OnText); // on and off come from the tile's state
        Assert.Equal(TileKind.Action, catalog.Resolve(Using("t2", movie))!.Kind);
    }

    [Fact]
    public void A_resolved_tile_says_what_it_follows_and_what_a_tap_runs()
    {
        var catalog = new TileCatalog().AddWidget("Lamp", out var lamp).AddWidget("Lounge", out var lounge)
            .AddWidget("Outside", out var outside).AddAction("Movie night", out var movie);
        catalog = catalog.Replace(catalog.FindWidget(lamp)! with { EntityId = "light.lamp", Tap = WidgetTap.Toggle });
        catalog = catalog.Replace(catalog.FindAction(movie)! with { Service = "scene.turn_on", EntityId = "scene.movie" });
        catalog = catalog.Replace(catalog.FindWidget(lounge)! with { EntityId = "light.lounge", Tap = WidgetTap.RunAction, ActionId = movie });
        catalog = catalog.Replace(catalog.FindWidget(outside)! with { EntityId = "sensor.outside" });

        static (string?, string?, string?) Binding(TileDefinition t) => (t.EntityId, t.TapService, t.TapEntityId);
        Assert.Equal(("light.lamp", "homeassistant.toggle", "light.lamp"), Binding(catalog.Resolve(Using("t1", lamp))!));
        Assert.Equal(("light.lounge", "scene.turn_on", "scene.movie"), Binding(catalog.Resolve(Using("t2", lounge))!));
        Assert.Equal(("sensor.outside", null, null), Binding(catalog.Resolve(Using("t3", outside))!));
        Assert.Equal((null, "scene.turn_on", "scene.movie"), Binding(catalog.Resolve(Using("t4", movie))!));

        // A toggle linked to nothing has nothing to run.
        var unlinked = new TileCatalog().AddWidget("Spare", out var spare);
        unlinked = unlinked.Replace(unlinked.FindWidget(spare)! with { Tap = WidgetTap.Toggle });
        Assert.Equal((null, null, null), Binding(unlinked.Resolve(Using("t5", spare))!));
    }

    [Fact]
    public void A_tile_using_nothing_that_exists_is_left_off_what_the_Show_draws()
    {
        var catalog = new TileCatalog().AddWidget("Lamp", out var lamp);
        var drawn = catalog.Resolve(With(Using("t1", lamp), Using("t2", "widget-gone")));
        Assert.Equal(["t1"], drawn.Pages[0].Tiles.Select(t => t.Id));
    }

    [Fact]
    public void A_tap_can_only_run_an_action_that_exists()
    {
        var catalog = new TileCatalog().AddWidget("Lounge", out var lounge).AddAction("Movie night", out var movie);
        catalog = catalog.Replace(catalog.FindWidget(lounge)! with { Tap = WidgetTap.RunAction, ActionId = "action-gone" });
        Assert.Equal(WidgetTap.Nothing, catalog.FindWidget(lounge)!.Tap);

        catalog = catalog.Replace(catalog.FindWidget(lounge)! with { Tap = WidgetTap.RunAction, ActionId = movie });
        Assert.Equal(movie, catalog.FindWidget(lounge)!.ActionId);

        // Deleting the action leaves the widget doing nothing rather than pointing at nothing.
        catalog = catalog.Delete(movie);
        Assert.Equal((WidgetTap.Nothing, (string?)null), (catalog.FindWidget(lounge)!.Tap, catalog.FindWidget(lounge)!.ActionId));
    }

    [Fact]
    public void Deleting_takes_its_tiles_off_every_layout()
    {
        var catalog = new TileCatalog().AddWidget("Lamp", out var lamp).AddWidget("Fan", out var fan);
        var library = LayoutLibrary.Of(With(Using("t1", lamp), Using("t2", fan)))
            .Add("Bedside", With(Using("t3", lamp)), out _);
        Assert.Equal(2, TileCatalog.TilesUsing(library, lamp));

        var left = TileCatalog.WithoutTilesUsing(library, lamp);
        Assert.Equal(0, TileCatalog.TilesUsing(left, lamp));
        Assert.Equal(["t2"], left.Layouts.SelectMany(l => l.Layout.Pages).SelectMany(p => p.Tiles).Select(t => t.Id));
    }

    [Fact]
    public void Tiles_from_before_the_catalog_become_widgets_and_actions_and_alike_ones_share()
    {
        var library = LayoutLibrary.Of(With(
            new TileDefinition { Id = "t1", Label = "Lounge", Icon = "lightbulb" },
            new TileDefinition { Id = "t2", Label = "lounge ", Icon = "lightbulb" },
            new TileDefinition { Id = "t3", Label = "Heating", Icon = "thermometer", Kind = TileKind.Sensor, Accent = Accents.Coral },
            new TileDefinition { Id = "t4", Label = "Bedtime", Icon = "weather-night", Kind = TileKind.Action }));

        var (catalog, adopted) = new TileCatalog().Adopt(library)!.Value;
        Assert.Equal(["Lounge", "Heating"], catalog.Widgets.Select(w => w.Name));
        Assert.Equal(["Bedtime"], catalog.Actions.Select(a => a.Name));
        Assert.Equal(WidgetTap.Toggle, catalog.Widgets[0].Tap);
        Assert.Equal((WidgetTap.Nothing, Accents.Coral), (catalog.Widgets[1].Tap, catalog.Widgets[1].Accent));
        Assert.All(catalog.Widgets, w => Assert.Null(w.EntityId)); // linked to nothing yet

        var tiles = adopted.Layouts[0].Layout.Pages[0].Tiles;
        Assert.Equal(tiles[0].Uses, tiles[1].Uses);
        Assert.All(tiles, t => Assert.True(catalog.Contains(t.Uses)));
        Assert.Null(catalog.Adopt(adopted)); // nothing left to adopt
    }

    [Fact]
    public void The_catalog_survives_a_save_and_load()
    {
        var catalog = new TileCatalog().AddWidget("Lamp", out var lamp).AddAction("Movie night", out var movie);
        catalog = catalog.Replace(catalog.FindWidget(lamp)! with { EntityId = "light.lamp", Tap = WidgetTap.RunAction, ActionId = movie });
        catalog = catalog.Replace(catalog.FindAction(movie)! with { Service = "scene.turn_on", EntityId = "scene.movie_night" });
        catalog = catalog.AddShortcut("Spotify", out var spotify);
        catalog = catalog.Replace(catalog.FindShortcut(spotify)! with
        {
            Target = Pc.PcApps.TargetOf("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify"), SwitchTo = true, Icon = "app:0123456789abcdef",
        });

        var store = new TileCatalogStore(Path.Combine(dir, "tiles.json"));
        Assert.Null(store.Load());
        store.Save(catalog);
        var loaded = store.Load()!;
        Assert.Equal(catalog.Widgets, loaded.Widgets);
        Assert.Equal(catalog.Actions, loaded.Actions);
        Assert.Equal(catalog.Shortcuts, loaded.Shortcuts);
    }

    [Fact]
    public void A_catalog_from_a_newer_build_is_refused_rather_than_misread()
    {
        var path = Path.Combine(dir, "tiles.json");
        File.WriteAllText(path, $$"""{"version":{{TileCatalog.CurrentVersion + 1}},"widgets":[]}""");
        Assert.Throws<LayoutException>(() => new TileCatalogStore(path).Load());
    }

    [Fact]
    public void A_catalog_from_an_older_build_is_read_as_it_is_for_upgrading()
    {
        var path = Path.Combine(dir, "tiles.json");
        File.WriteAllText(path, """{"version":1,"widgets":[]}""");
        Assert.Equal(1, new TileCatalogStore(path).Load()!.Version);
    }
    [Fact]
    public void A_prompt_is_drawn_as_an_action_that_asks_first_and_carries_its_text()
    {
        var catalog = new TileCatalog().AddPrompt("Joke", out var id);
        catalog = catalog.Replace(catalog.FindPrompt(id)! with { Text = "  Tell me a joke  " });
        var drawn = catalog.Resolve(Using("t1", id))!;
        Assert.Equal((TileKind.Action, true, "Tell me a joke", (string?)null), (drawn.Kind, drawn.Confirm, drawn.Prompt, drawn.TapService));
    }

    [Fact]
    public void A_prompt_with_no_text_says_so_and_sends_nothing()
    {
        var catalog = new TileCatalog().AddPrompt("Empty", out var id);
        var drawn = catalog.Resolve(Using("t1", id))!;
        Assert.Null(drawn.Prompt);
        Assert.False(drawn.Confirm);   // nothing to ask about: a tap only shows it landed
        Assert.Equal("No prompt yet", drawn.OffText);
    }

    [Fact]
    public void Only_a_prompt_tile_carries_a_prompt()
    {
        var catalog = new TileCatalog().AddAction("Lamp", out var id);
        Assert.Null(catalog.Resolve(Using("t1", id) with { Prompt = "stale" })!.Prompt);
    }

    [Fact]
    public void A_prompt_is_capped_and_its_name_kept_unique()
    {
        var catalog = new TileCatalog().AddAction("Joke", out _).AddPrompt("joke", out var id);
        catalog = catalog.Replace(catalog.FindPrompt(id)! with { Text = new string('x', 2500) });
        Assert.Equal("joke 2", catalog.NameOf(id));
        Assert.Equal(PromptDefinition.MaxTextLength, catalog.FindPrompt(id)!.Text!.Length);
        Assert.False(catalog.IsEmpty);
        Assert.Null(catalog.Delete(id).FindPrompt(id));
    }

    [Fact]
    public void Prompts_are_saved_and_a_catalog_from_before_them_reads_with_none()
    {
        var catalog = new TileCatalog().AddPrompt("Joke", out var id);
        catalog = catalog.Replace(catalog.FindPrompt(id)! with { Text = "Tell me a joke\nabout \"cats\"" });
        var store = new TileCatalogStore(Path.Combine(dir, "tiles.json"));
        store.Save(catalog);
        Assert.Equal(catalog.Prompts, store.Load()!.Prompts);

        var older = Path.Combine(dir, "older.json");
        File.WriteAllText(older, """{"version":2,"widgets":[]}""");
        Assert.Empty(new TileCatalogStore(older).Load()!.Prompts);
    }
}
