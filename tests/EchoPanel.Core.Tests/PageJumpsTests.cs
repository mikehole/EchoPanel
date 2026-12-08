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

    [Fact]
    public void A_page_tile_shows_its_pages_icon_or_a_house_or_an_arrow()
    {
        var layout = Layout();
        layout = layout with { Pages = [layout.Pages[0], layout.Pages[1] with { Icon = "music" }, layout.Pages[2]] };
        TileDefinition To(string page) => new() { Id = "t", Uses = PageJumps.UsesFor(page), Label = "", Icon = "" };

        Assert.Equal("music", PageJumps.Resolve(To("media"), layout)!.Icon);
        Assert.Equal(PageJumps.HomeIcon, PageJumps.Resolve(To("home"), layout)!.Icon);
        Assert.Equal(PageJumps.Icon, PageJumps.Resolve(To("lights"), layout)!.Icon);
        Assert.Equal(PageJumps.Icon, PageJumps.IconOf(layout.Pages[2] with { Icon = "  " }));
    }

    [Fact]
    public void The_pages_tile_shows_the_pages_and_runs_nothing()
    {
        var layout = Layout();
        layout = layout with { Pages = [layout.Pages[0], layout.Pages[1], layout.Pages[2] with { Tiles = [new TileDefinition { Id = "p", Uses = PageJumps.PagesUses, Label = "x", Icon = "x" }] }] };

        var tile = Assert.Single(new TileCatalog().Resolve(layout).Pages[2].Tiles);

        Assert.True(tile.ShowsPages);
        Assert.Equal(("Pages", PageJumps.PagesIcon, TileKind.Action), (tile.Label, tile.Icon, tile.Kind));
        Assert.Null(tile.GoToPage);
        Assert.Null(tile.TapService);
        Assert.False(tile.RunsOnPc);
        Assert.True(LayoutJson.Deserialize(LayoutJson.Serialize(new TileCatalog().Resolve(layout))).Pages[2].Tiles[0].ShowsPages);
    }

    [Fact]
    public void A_pages_icon_survives_the_trip_and_an_older_layout_has_none()
    {
        var layout = Layout() with { Pages = [Layout().Pages[0] with { Icon = "home-heart" }] };

        Assert.Equal("home-heart", LayoutJson.Deserialize(LayoutJson.Serialize(layout)).Pages[0].Icon);
        Assert.Null(LayoutJson.Deserialize("""{"version":1,"pages":[{"id":"a","title":"A"}]}""").Pages[0].Icon);
    }

    [Theory]
    // size, pages → item width × height, columns × rows, shown, more
    [InlineData(2, 2, 4, 1, 1, 2, 2, 4, false)]
    [InlineData(2, 2, 2, 1, 2, 2, 1, 2, false)]  // two tall halves side by side
    [InlineData(2, 2, 5, 1, 1, 2, 2, 3, true)]
    [InlineData(4, 2, 4, 1, 2, 4, 1, 4, false)]  // a wide tile: a row of four
    [InlineData(2, 4, 4, 2, 1, 1, 4, 4, false)]  // a tall tile: a column of four
    [InlineData(4, 4, 4, 2, 2, 2, 2, 4, false)]
    [InlineData(4, 2, 5, 1, 1, 4, 2, 5, false)]
    [InlineData(4, 2, 9, 1, 1, 4, 2, 7, true)]
    [InlineData(4, 4, 1, 4, 4, 1, 1, 1, false)]
    public void A_pages_strip_gives_its_pages_the_biggest_buttons_that_fit(int width, int height, int pages,
        int itemWidth, int itemHeight, int columns, int rows, int shown, bool more)
    {
        Assert.Equal(new PageStrip(itemWidth, itemHeight, columns, rows, shown, more), PageStrip.For(new TileSize(width, height), pages));
    }

    [Fact]
    public void A_tap_on_a_strip_lands_on_the_page_under_it()
    {
        var row = PageStrip.For(TileSize.Wide, 4);   // four pages a cell wide and two tall
        Assert.Equal([0, 1, 2, 3, 0, 3], new[] { new GridCell(0, 0), new(1, 0), new(2, 1), new(3, 0), new(0, 1), new(3, 1) }.Select(c => row.At(c)!.Value));

        var some = PageStrip.For(TileSize.Wide, 5);  // eight places, five used
        Assert.Equal(4, some.At(new GridCell(0, 1)));
        Assert.Null(some.At(new GridCell(1, 1)));

        var full = PageStrip.For(TileSize.Tile, 6);  // three pages and More
        Assert.Equal(3, full.At(new GridCell(1, 1)));
        Assert.True(full.More);
    }
}
