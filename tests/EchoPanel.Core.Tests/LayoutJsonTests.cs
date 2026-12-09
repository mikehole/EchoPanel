using EchoPanel.Core;

namespace EchoPanel.Core.Tests;

public class LayoutJsonTests
{
    [Fact]
    public void The_sample_layout_survives_a_round_trip()
    {
        var sample = SampleLayout.Create();
        var back = LayoutJson.Deserialize(LayoutJson.Serialize(sample));

        Assert.Equal(sample.Pages.Count, back.Pages.Count);
        for (var p = 0; p < sample.Pages.Count; p++)
        {
            Assert.Equal(sample.Pages[p] with { Tiles = [] }, back.Pages[p] with { Tiles = [] });
            Assert.Equal(sample.Pages[p].Tiles, back.Pages[p].Tiles);
        }
    }

    [Fact]
    public void Names_are_camelCase_and_enums_are_words()
    {
        var json = LayoutJson.Serialize(new PanelLayout
        {
            Pages = [new PageDefinition { Id = "home", Title = "Home", Style = PageStyle.Home,
                Tiles = [new TileDefinition { Id = "t", Label = "Lamp", Icon = "mdi:lamp", Kind = TileKind.Sensor, OnText = "On" }] }],
        });

        Assert.Contains("\"version\":1", json);
        Assert.Contains("\"style\":\"home\"", json);
        Assert.Contains("\"kind\":\"sensor\"", json);
        Assert.Contains("\"onText\":\"On\"", json);
        Assert.DoesNotContain("offText", json); // absent stays absent rather than null
    }

    [Fact]
    public void Page_buttons_are_on_unless_turned_off_and_round_trip()
    {
        var old = LayoutJson.Deserialize("""{"version":1,"pages":[{"id":"home","title":"Home","style":"home"}]}""");
        Assert.True(old.Pages[0].PageButtons);

        var off = new PanelLayout { Pages = [new PageDefinition { Id = "home", Title = "Home", Style = PageStyle.Home, PageButtons = false }] };
        var json = LayoutJson.Serialize(off);
        Assert.Contains("\"pageButtons\":false", json);
        Assert.False(LayoutJson.Deserialize(json).Pages[0].PageButtons);
    }

    [Fact]
    public void Fields_this_build_does_not_know_are_ignored()
    {
        const string json = """
            {"version":1,"theme":"future","pages":[{"id":"p","title":"P","style":"grid","layoutHint":3,
             "tiles":[{"id":"t","label":"L","icon":"lamp","kind":"toggle","haEntity":"light.lamp"}]}]}
            """;

        var layout = LayoutJson.Deserialize(json);

        Assert.Equal("L", Assert.Single(Assert.Single(layout.Pages).Tiles).Label);
    }

    [Theory]
    [InlineData("""{"version":2,"pages":[]}""")]
    [InlineData("""{"version":0,"pages":[]}""")]
    public void A_version_this_build_does_not_know_is_refused(string json)
    {
        Assert.Throws<LayoutException>(() => LayoutJson.Deserialize(json));
    }

    [Fact]
    public void Defaults_apply_when_a_field_is_absent()
    {
        var tile = Assert.Single(Assert.Single(LayoutJson.Deserialize(
            """{"version":1,"pages":[{"id":"p","title":"P","tiles":[{"id":"t","label":"L","icon":"lamp"}]}]}""").Pages).Tiles);

        Assert.Equal(TileKind.Toggle, tile.Kind);
        Assert.Equal(Accents.Amber, tile.Accent);
        Assert.Null(tile.OnText);
    }

    [Fact]
    public void Every_sample_tile_id_is_unique_and_uses_a_known_accent()
    {
        var tiles = SampleLayout.Create().Pages.SelectMany(p => p.Tiles).ToList();

        Assert.Equal(tiles.Count, tiles.Select(t => t.Id).Distinct().Count());
        Assert.All(tiles, t => Assert.Contains(t.Accent, Accents.All));
        Assert.All(SampleLayout.InitiallyOn, id => Assert.Contains(tiles, t => t.Id == id));
    }
}
