using EchoPanel.Core;

namespace EchoPanel.Core.Tests;

public class HomeTabsTests
{
    static PageDefinition Home(string id) => new() { Id = id, Title = id, Style = PageStyle.Home };
    static PageDefinition Grid(string id) => new() { Id = id, Title = id };

    /// <summary>Home, two tabs, then two pages.</summary>
    static readonly PanelLayout Tabbed = new() { Pages = [Home("home"), Home("t1"), Home("t2"), Grid("p1"), Grid("p2")] };

    [Fact]
    public void The_home_style_pages_after_the_first_are_its_tabs()
    {
        Assert.Equal(3, HomeTabs.Count(Tabbed.Pages));
        Assert.False(HomeTabs.IsTab(Tabbed.Pages, 0));
        Assert.True(HomeTabs.IsTab(Tabbed.Pages, 1));
        Assert.True(HomeTabs.IsTab(Tabbed.Pages, 2));
        Assert.False(HomeTabs.IsTab(Tabbed.Pages, 3));
        Assert.Empty(LayoutRules.Problems(Tabbed));
    }

    [Fact]
    public void A_layout_whose_first_page_is_a_grid_has_no_home_and_no_tabs()
    {
        var pages = (PageDefinition[])[Grid("a"), Home("b")];
        Assert.Equal(0, HomeTabs.Count(pages));
        Assert.False(HomeTabs.IsTab(pages, 1));
        Assert.False(HomeTabs.InOrder(pages));
    }

    [Fact]
    public void A_home_page_after_a_grid_page_is_a_problem()
    {
        var layout = Tabbed with { Pages = [.. Tabbed.Pages, Home("late")] };
        Assert.Contains(LayoutRules.Problems(layout), p => p.Contains("'late'"));
    }

    [Fact]
    public void A_tab_is_added_after_the_tab_in_view_or_after_the_last_one()
    {
        var oneTab = Tabbed.DeletePage(2)!;   // home, t1, p1, p2
        var afterHome = oneTab.AddTab(0)!;
        Assert.Equal(PageStyle.Home, afterHome.Pages[1].Style);
        Assert.Equal("New tab", afterHome.Pages[1].Title);
        Assert.Equal(3, HomeTabs.Count(afterHome.Pages));

        var fromAPage = oneTab.AddTab(3)!;
        Assert.Equal("New tab", fromAPage.Pages[2].Title);
        Assert.Equal("p1", fromAPage.Pages[3].Id);
        Assert.Empty(LayoutRules.Problems(fromAPage));
    }

    [Fact]
    public void The_home_page_has_two_tabs_at_most()
    {
        Assert.Equal(3, HomeTabs.Max);
        Assert.False(HomeTabs.HasRoom(Tabbed.Pages));
        Assert.Null(Tabbed.AddTab(0));
        Assert.Null(Tabbed.UpdatePage(3, p => p with { Style = PageStyle.Home }));  // a fourth grid
        Assert.NotNull(Tabbed.DeletePage(2)!.AddTab(0));
    }

    [Fact]
    public void A_home_style_page_past_the_two_tabs_is_a_page_of_its_own_and_a_problem()
    {
        var layout = new PanelLayout { Pages = [Home("home"), Home("t1"), Home("t2"), Home("t3")] };
        Assert.Equal(3, HomeTabs.Count(layout.Pages));
        Assert.False(HomeTabs.IsTab(layout.Pages, 3));
        Assert.Contains(LayoutRules.Problems(layout), p => p.Contains("'t3'"));
    }

    [Fact]
    public void Settling_makes_a_home_style_page_past_the_tabs_a_grid_page_with_its_tiles()
    {
        var tiles = (TileDefinition[])[new() { Id = "x", Label = "X", Icon = "lamp", Column = 4, Row = 2 }];
        var layout = new PanelLayout { Pages = [Home("home"), Home("t1"), Home("t2"), Home("t3") with { Tiles = tiles }, Grid("p1"), Home("late")] };

        var settled = HomeTabs.Settle(layout);

        Assert.Equal([PageStyle.Home, PageStyle.Home, PageStyle.Home, PageStyle.Grid, PageStyle.Grid, PageStyle.Grid], settled.Pages.Select(p => p.Style));
        Assert.Equal(tiles, settled.Pages[3].Tiles);
        Assert.Empty(LayoutRules.Problems(settled));
        Assert.Same(Tabbed, HomeTabs.Settle(Tabbed));
    }

    [Fact]
    public void Only_a_layout_with_a_home_page_takes_a_tab()
    {
        var grids = new PanelLayout { Pages = [Grid("a")] };
        Assert.Null(grids.AddTab(0));
    }

    [Fact]
    public void A_new_page_never_lands_among_the_tabs()
    {
        var added = Tabbed.AddPage(0);
        Assert.Equal("New page", added.Pages[3].Title);
        Assert.Equal(3, HomeTabs.Count(added.Pages));
        Assert.Empty(LayoutRules.Problems(added));
    }

    [Fact]
    public void Tabs_move_among_tabs_and_pages_among_pages()
    {
        Assert.Equal("t2", Tabbed.MovePage(2, -1)!.Pages[1].Id);
        Assert.Equal("p2", Tabbed.MovePage(4, -1)!.Pages[3].Id);
        Assert.Null(Tabbed.MovePage(1, -1));  // over the home page
        Assert.Null(Tabbed.MovePage(2, 1));   // out among the pages
        Assert.Null(Tabbed.MovePage(3, -1));  // in among the tabs
    }

    [Fact]
    public void A_page_straight_after_the_tabs_can_become_a_tab_and_the_last_tab_a_page()
    {
        var oneTab = Tabbed.DeletePage(2)!;   // home, t1, p1, p2
        var tab = oneTab.UpdatePage(2, p => p with { Style = PageStyle.Home })!;
        Assert.Equal(3, HomeTabs.Count(tab.Pages));

        var page = Tabbed.UpdatePage(2, p => p with { Style = PageStyle.Grid })!;
        Assert.Equal(2, HomeTabs.Count(page.Pages));
    }

    [Fact]
    public void Nothing_is_left_stranded_as_a_second_home_page()
    {
        Assert.Null(Tabbed.UpdatePage(4, p => p with { Style = PageStyle.Home }));  // after a page
        Assert.Null(Tabbed.UpdatePage(1, p => p with { Style = PageStyle.Grid }));  // a tab still after it
        Assert.Null(Tabbed.UpdatePage(0, p => p with { Style = PageStyle.Grid }));  // its tabs need it
    }

    [Fact]
    public void Deleting_the_home_page_makes_its_first_tab_the_home_page()
    {
        var left = Tabbed.DeletePage(0)!;
        Assert.Equal("t1", left.Pages[0].Id);
        Assert.Equal(2, HomeTabs.Count(left.Pages));
        Assert.Empty(LayoutRules.Problems(left));
    }

    [Fact]
    public void A_tab_with_no_icon_of_its_own_shows_a_tab_and_the_home_page_a_house()
    {
        Assert.Equal(PageJumps.HomeIcon, PageJumps.IconOf(Tabbed, Tabbed.Pages[0]));
        Assert.Equal(HomeTabs.Icon, PageJumps.IconOf(Tabbed, Tabbed.Pages[1]));
        Assert.Equal(PageJumps.Icon, PageJumps.IconOf(Tabbed, Tabbed.Pages[3]));
        Assert.Equal("sofa", PageJumps.IconOf(Tabbed, Tabbed.Pages[1] with { Icon = "sofa" }));
    }

    [Fact]
    public void A_tile_that_goes_to_a_tab_shows_the_tabs_icon()
    {
        var tile = new TileDefinition { Id = "go", Label = "", Icon = "", Uses = PageJumps.UsesFor("t1") };
        Assert.Equal(HomeTabs.Icon, PageJumps.Resolve(tile, Tabbed)!.Icon);
    }
}
