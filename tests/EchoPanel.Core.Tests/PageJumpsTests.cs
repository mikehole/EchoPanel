namespace EchoPanel.Core.Tests;

public class PageJumpsTests
{
    static PanelLayout Layout() => new()
    {
        Pages =
        [
            new PageDefinition { Id = "home", Title = "Home", Style = PageStyle.Home,
                Tiles = [new TileDefinition { Id = "go-media", Uses = PageJumps.UsesFor("media"), Label = "old", Icon = "x" }] },
            new PageDefinition { Id = "media", Title = "Media",
                Tiles = [new TileDefinition { Id = "go-home", Uses = PageJumps.UsesFor("home"), Label = "old", Icon = "x" }] },
            new PageDefinition { Id = "lights", Title = "Lights" },
        ],
    };

    [Theory]
    [InlineData("page:media", "media")]
    [InlineData("page:page-2", "page-2")]
    [InlineData("page:", null)]
    [InlineData("pc.cut", null)]
    [InlineData("widget-1", null)]
    [InlineData(null, null)]
    public void Only_uses_that_name_a_page_are_page_tiles(string? uses, string? page)
    {
        Assert.Equal(page, PageJumps.PageOf(uses));
        Assert.Equal(page is not null, PageJumps.IsJump(uses));
    }

    [Fact]
    public void A_page_tile_is_labelled_with_its_page_and_goes_there_on_the_panel_alone()
    {
        var tile = PageJumps.Resolve(Layout().Pages[0].Tiles[0], Layout())!;

        Assert.Equal(("Media", PageJumps.Icon, TileKind.Action, "media"), (tile.Label, tile.Icon, tile.Kind, tile.GoToPage));
        Assert.False(tile.RunsOnPc);
        Assert.Null(tile.TapService);
        Assert.False(tile.Confirm);
    }

    [Fact]
    public void The_show_gets_page_tiles_filled_in_and_drops_one_whose_page_is_gone()
    {
        var layout = Layout();
        layout = layout with { Pages = [.. layout.Pages.Take(2), layout.Pages[2] with { Tiles = [new TileDefinition { Id = "go-nowhere", Uses = "page:gone", Label = "x", Icon = "x" }] }] };

        var drawn = new TileCatalog().Resolve(layout);

        Assert.Equal("media", Assert.Single(drawn.Pages[0].Tiles).GoToPage);
        Assert.Equal("Home", Assert.Single(drawn.Pages[1].Tiles).Label);
        Assert.Empty(drawn.Pages[2].Tiles);
    }

    [Fact]
    public void Deleting_a_page_takes_the_tiles_that_went_to_it()
    {
        var layout = Layout().DeletePage(1)!;

        Assert.Equal(["home", "lights"], layout.Pages.Select(p => p.Id));
        Assert.Empty(layout.Pages[0].Tiles);
    }

    [Fact]
    public void A_page_tile_survives_the_trip_to_the_show_and_an_ordinary_tile_carries_no_page()
    {
        var drawn = new TileCatalog().Resolve(Layout());
        var json = LayoutJson.Serialize(drawn);
        var back = LayoutJson.Deserialize(json);

        Assert.Equal("media", back.Pages[0].Tiles[0].GoToPage);
        Assert.DoesNotContain("goToPage", LayoutJson.Serialize(SampleLayout.Create()));
    }
}
