using EchoPanel.Core;

namespace EchoPanel.Core.Tests;

public class LayoutEditsTests
{
    static readonly PanelLayout Sample = SampleLayout.Create();

    [Fact]
    public void Edits_leave_the_original_alone()
    {
        var before = LayoutJson.Serialize(Sample);
        _ = Sample.AddPage(0);
        _ = Sample.DeletePage(1);
        _ = Sample.UpdateTile(1, Sample.Pages[1].Tiles[0].Id, t => t with { Label = "Changed" });
        Assert.Equal(before, LayoutJson.Serialize(Sample));
    }

    [Fact]
    public void A_new_page_goes_after_the_current_one_and_never_before_home()
    {
        var after = Sample.AddPage(1);
        Assert.Equal("New page", after.Pages[2].Title);
        Assert.Equal(PageStyle.Grid, after.Pages[2].Style);

        var beforeHome = Sample.AddPage(-1);
        Assert.Equal("home", beforeHome.Pages[0].Id);
        Assert.Empty(LayoutRules.Problems(beforeHome));
    }

    [Fact]
    public void The_last_page_cannot_be_deleted()
    {
        var one = Sample with { Pages = [Sample.Pages[1]] };
        Assert.Null(one.DeletePage(0));
        Assert.Equal(Sample.Pages.Count - 1, Sample.DeletePage(2)!.Pages.Count);
    }

    [Fact]
    public void The_home_page_stays_first()
    {
        Assert.Null(Sample.MovePage(0, 1));
        Assert.Null(Sample.MovePage(1, -1));
        Assert.Equal("media", Sample.MovePage(2, -1)!.Pages[1].Id);
        Assert.Null(Sample.UpdatePage(1, p => p with { Style = PageStyle.Home }));
    }

    [Fact]
    public void A_page_never_holds_more_than_it_shows()
    {
        // Lights has eight tiles; a home page shows six.
        var grid = Sample with { Pages = [Sample.Pages[1]] };
        Assert.Null(grid.UpdatePage(0, p => p with { Style = PageStyle.Home }));
        Assert.Null(grid.AddTile(0, out _));
        Assert.Null(Sample.AddTile(0, out _)); // the sample home page is full too
    }

    [Fact]
    public void Tiles_are_added_moved_and_deleted()
    {
        var layout = Sample.DeleteTile(1, Sample.Pages[1].Tiles[0].Id);
        Assert.Equal(7, layout.Pages[1].Tiles.Count);

        layout = layout.AddTile(1, out var id)!;
        Assert.Equal(id, layout.Pages[1].Tiles[^1].Id);
        Assert.Empty(LayoutRules.Problems(layout));

        layout = layout.MoveTile(1, id, -7)!;
        Assert.Equal(id, layout.Pages[1].Tiles[0].Id);
        Assert.Null(layout.MoveTile(1, id, -1));
    }

    [Fact]
    public void A_tile_edit_changes_only_that_tile()
    {
        var id = Sample.Pages[1].Tiles[2].Id;
        var layout = Sample.UpdateTile(1, id, t => t with { Accent = Accents.Teal, Icon = "fan" });
        Assert.Equal("fan", layout.Pages[1].Tiles[2].Icon);
        Assert.Equal(Sample.Pages[1].Tiles[3], layout.Pages[1].Tiles[3]);
    }

    [Fact]
    public void A_tile_dropped_on_another_goes_where_that_one_was()
    {
        var layout = new PanelLayout { Pages = [new PageDefinition { Id = "p", Title = "P", Style = PageStyle.Grid }] };
        layout = layout.AddTile(0, out var a, "x")!.AddTile(0, out var b, "y")!.AddTile(0, out var c, "z")!;
        string Order(PanelLayout l) => string.Join(",", l.Pages[0].Tiles.Select(t => t.Uses));

        Assert.Equal("x,y,z", Order(layout));
        Assert.Equal("w,x,y,z", Order(layout.AddTile(0, out _, "w", at: 0)!));
        Assert.Equal("x,w,y,z", Order(layout.AddTile(0, out _, "w", at: 1)!));
        Assert.Equal("x,y,z,w", Order(layout.AddTile(0, out _, "w", at: 99)!));
        Assert.Equal("w,x,y,z", Order(layout.AddTile(0, out _, "w", at: -3)!));

        Assert.Equal("z,x,y", Order(layout.MoveTileTo(0, c, 0)!));
        Assert.Equal("y,z,x", Order(layout.MoveTileTo(0, a, 2)!));
        Assert.Equal("y,z,x", Order(layout.MoveTileTo(0, a, 40)!));
        Assert.Null(layout.MoveTileTo(0, b, 1));
        Assert.Null(layout.MoveTileTo(0, "nope", 0));
    }
}
