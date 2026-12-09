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
        Assert.Null(Sample.UpdatePage(2, p => p with { Style = PageStyle.Home })); // after a grid page: not a tab
    }

    [Fact]
    public void A_page_never_holds_more_than_its_grid()
    {
        // Lights has eight tiles; a home page's grid holds six.
        var grid = Sample with { Pages = [Sample.Pages[1]] };
        Assert.Null(grid.UpdatePage(0, p => p with { Style = PageStyle.Home }));
        Assert.Null(grid.AddTile(0, out _));
        Assert.Null(Sample.AddTile(0, out _)); // the sample home page is full too
    }

    [Fact]
    public void Tiles_are_added_and_deleted()
    {
        // Settled first: a layout from before tiles had places is packed in order on its first edit.
        var settled = Sample.UpdatePage(1, p => p)!;
        var layout = settled.DeleteTile(1, settled.Pages[1].Tiles[0].Id);
        Assert.Equal(7, layout.Pages[1].Tiles.Count);

        layout = layout.AddTile(1, out var id)!;
        var added = layout.Pages[1].Tiles.Single(t => t.Id == id);
        Assert.Equal((0, 0), (added.Column, added.Row)); // the cell the deleted tile left free
        Assert.Empty(LayoutRules.Problems(layout));
    }

    [Fact]
    public void A_tile_edit_changes_only_that_tile()
    {
        var id = Sample.Pages[1].Tiles[2].Id;
        var layout = Sample.UpdateTile(1, id, t => t with { Accent = Accents.Teal, Icon = "fan" });
        Assert.Equal("fan", layout.Pages[1].Tiles[2].Icon);
        Assert.Equal(Sample.Pages[1].Tiles[3], layout.Pages[1].Tiles[3] with { Column = null, Row = null });
    }

    static PanelLayout Empty(PageStyle style = PageStyle.Grid) =>
        new() { Pages = [new PageDefinition { Id = "p", Title = "P", Style = style }] };

    /// <summary>The page drawn as text, a row per line: each cell the first letter of what its tile uses, "." when free.</summary>
    static string Drawn(PanelLayout layout, int page = 0)
    {
        var p = layout.Pages[page];
        var (columns, rows) = PageGrid.Size(p.Style);
        var placed = PageGrid.Place(p);
        return string.Join("/", Enumerable.Range(0, rows).Select(r => new string(Enumerable.Range(0, columns)
            .Select(c => placed.FirstOrDefault(x => x.Covers(new GridCell(c, r))) is { Tile: { } t } ? t.Uses![0] : '.').ToArray())));
    }

    /// <summary>A grid page with a tile for each letter, added in order.</summary>
    static PanelLayout With(string letters, PageStyle style = PageStyle.Grid)
    {
        var layout = Empty(style);
        foreach (var letter in letters) layout = layout.AddTile(0, out _, letter.ToString())!;
        return layout;
    }

    static string Id(PanelLayout layout, string uses) => layout.Pages[0].Tiles.Single(t => t.Uses == uses).Id;

    // A grid page is 8 × 4 cells, a cell a button's space; a tile covers 2 × 2.

    [Fact]
    public void New_tiles_are_tile_sized_on_the_cell_asked_for_or_the_first_free_place()
    {
        var layout = Empty().AddTile(0, out _, "a")!.AddTile(0, out _, "b")!;
        Assert.Equal("aabb..../aabb..../......../........", Drawn(layout));
        // It goes exactly where it is dropped, kept on the grid.
        Assert.Equal("aabb..../aabb..../.....cc./.....cc.", Drawn(layout.AddTile(0, out _, "c", at: new GridCell(5, 3))!));
        Assert.Equal("aabb.cc./aabb.cc./......../........", Drawn(layout.AddTile(0, out _, "c", at: new GridCell(5, 0))!));
        // Dropped on a tile, it goes in the first free place.
        Assert.Equal("aabbcc../aabbcc../......../........", Drawn(layout.AddTile(0, out _, "c", at: new GridCell(1, 0))!));
        Assert.Equal("aabb..../aabb..../......cc/......cc", Drawn(layout.AddTile(0, out _, "c", at: new GridCell(40, 9))!)); // kept on the grid
    }

    [Fact]
    public void Where_only_a_button_fits_a_new_tile_is_a_button()
    {
        var layout = With("abcdefgh");
        Assert.Equal("aabbccdd/aabbccdd/eeffgghh/eeffgghh", Drawn(layout));
        Assert.Null(layout.AddTile(0, out _, "i"));

        layout = layout.ResizeTile(0, Id(layout, "a"), TileSize.Button)!;
        Assert.Equal("a.bbccdd/..bbccdd/eeffgghh/eeffgghh", Drawn(layout));
        layout = layout.AddTile(0, out var i, "i")!;
        Assert.Equal("aibbccdd/..bbccdd/eeffgghh/eeffgghh", Drawn(layout));
        Assert.Equal(TileSize.Button, PageGrid.SizeOf(layout.Pages[0].Tiles.Single(t => t.Id == i)));
        // Dropped on a free cell where a tile won't fit, a button goes on that very cell.
        Assert.Equal("aibbccdd/.jbbccdd/eeffgghh/eeffgghh", Drawn(layout.AddTile(0, out _, "j", at: new GridCell(1, 1))!));
    }

    [Fact]
    public void Four_buttons_fill_a_tiles_space()
    {
        var layout = With("a");
        layout = layout.ResizeTile(0, Id(layout, "a"), TileSize.Button)!;
        foreach (var (letter, cell) in new[] { ("b", new GridCell(1, 0)), ("c", new GridCell(0, 1)), ("d", new GridCell(1, 1)) })
        {
            layout = layout.AddTile(0, out var id, letter, at: new GridCell(6, 2))!;   // a tile, then shrunk and moved
            layout = layout.ResizeTile(0, id, TileSize.Button)!.MoveTileTo(0, id, cell)!;
        }
        Assert.Equal("ab....../cd....../......../........", Drawn(layout));
    }

    [Fact]
    public void A_tile_moves_to_a_free_place_or_swaps_with_the_one_there()
    {
        var layout = With("abc");
        Assert.Equal("..bbcc../..bbcc../.....aa./.....aa.", Drawn(layout.MoveTileTo(0, Id(layout, "a"), new GridCell(5, 3))!));
        Assert.Equal("ccbbaa../ccbbaa../......../........", Drawn(layout.MoveTileTo(0, Id(layout, "a"), new GridCell(4, 0))!));
        Assert.Equal("bbaacc../bbaacc../......../........", Drawn(layout.MoveTileTo(0, Id(layout, "b"), new GridCell(0, 0))!));
        Assert.Equal("..bbccaa/..bbccaa/......../........", Drawn(layout.MoveTileTo(0, Id(layout, "a"), new GridCell(40, 0))!)); // kept on the grid
        Assert.Null(layout.MoveTileTo(0, Id(layout, "a"), new GridCell(0, 0)));   // already there
        Assert.Null(layout.MoveTileTo(0, "nope", new GridCell(1, 1)));
    }

    [Fact]
    public void A_tile_swapped_with_a_button_lines_up_where_the_button_was()
    {
        var layout = With("ab");
        layout = layout.ResizeTile(0, Id(layout, "b"), TileSize.Button)!.MoveTileTo(0, Id(layout, "b"), new GridCell(3, 1))!;
        Assert.Equal("aa....../aa.b..../......../........", Drawn(layout));
        Assert.Equal("b.aa..../..aa..../......../........", Drawn(layout.MoveTileTo(0, Id(layout, "b"), new GridCell(0, 0))!));
    }

    [Fact]
    public void A_big_tile_moved_onto_others_sends_them_where_it_was_or_to_free_places()
    {
        var layout = With("abc");
        layout = layout.ResizeTile(0, Id(layout, "a"), TileSize.Large)!;
        Assert.Equal("aaaaccbb/aaaaccbb/aaaa..../aaaa....", Drawn(layout));   // b, covered, took the first free place
        // c goes where a was; b, which can't go there too, to the next free place.
        Assert.Equal("ccbbaaaa/ccbbaaaa/....aaaa/....aaaa", Drawn(layout.MoveTileTo(0, Id(layout, "a"), new GridCell(4, 0))!));
        Assert.Equal("ccbbaaaa/ccbbaaaa/....aaaa/....aaaa", Drawn(layout.MoveTileTo(0, Id(layout, "a"), new GridCell(7, 3))!)); // can't hang off the edge
    }

    [Fact]
    public void A_tile_grows_right_and_down_moving_what_it_covers()
    {
        var layout = With("abc");
        Assert.Equal("aabbbbcc/aabbbbcc/......../........", Drawn(layout.ResizeTile(0, Id(layout, "b"), TileSize.Wide)!));
        Assert.Equal("aabbcc../aabbcc../..bb..../..bb....", Drawn(layout.ResizeTile(0, Id(layout, "b"), TileSize.Tall)!));
        Assert.Equal("aabbcc../aa..cc../......../........", Drawn(layout.ResizeTile(0, Id(layout, "b"), TileSize.Short)!));
        Assert.Null(layout.ResizeTile(0, Id(layout, "b"), TileSize.Tile));   // already a tile

        var edge = layout.MoveTileTo(0, Id(layout, "a"), new GridCell(6, 2))!;
        Assert.Equal("..bbcc../..bbcc../......aa/......aa", Drawn(edge));
        Assert.Equal("ccbbaaaa/ccbbaaaa/....aaaa/....aaaa", Drawn(edge.ResizeTile(0, Id(layout, "a"), TileSize.Large)!)); // back from the corner
    }

    [Fact]
    public void A_tile_can_go_between_the_tiles_so_one_sits_in_the_middle()
    {
        var layout = With("abc");
        layout = layout.MoveTileTo(0, Id(layout, "c"), new GridCell(6, 0))!;
        Assert.Equal("aabb..cc/aabb..cc/......../........", Drawn(layout));
        Assert.Equal("aa.bb.cc/aa.bb.cc/......../........", Drawn(layout.MoveTileTo(0, Id(layout, "b"), new GridCell(3, 0))!));
        Assert.Equal("aa....cc/aa.bb.cc/...bb.../........", Drawn(layout.MoveTileTo(0, Id(layout, "b"), new GridCell(3, 1))!));
    }

    [Fact]
    public void A_button_grown_to_a_tile_grows_from_where_it_is()
    {
        var layout = With("ab");
        layout = layout.ResizeTile(0, Id(layout, "b"), TileSize.Button)!.MoveTileTo(0, Id(layout, "b"), new GridCell(3, 1))!;
        Assert.Equal("aa....../aa.bb.../...bb.../........", Drawn(layout.ResizeTile(0, Id(layout, "b"), TileSize.Tile)!));
    }

    [Fact]
    public void A_tile_only_grows_when_there_is_room()
    {
        var full = With("abcdef", PageStyle.Home);   // the home page's grid: 6 × 4, three tiles by two
        Assert.Equal("aabbcc/aabbcc/ddeeff/ddeeff", Drawn(full));
        Assert.Null(full.ResizeTile(0, Id(full, "a"), TileSize.Wide));

        var five = With("abcde", PageStyle.Home);
        Assert.Equal("aaaacc/aaaacc/ddeebb/ddeebb", Drawn(five.ResizeTile(0, Id(five, "a"), TileSize.Wide)!));
    }

    [Fact]
    public void Saved_tiles_are_in_reading_order_with_their_places_written_in()
    {
        var layout = With("ab");
        layout = layout.MoveTileTo(0, Id(layout, "a"), new GridCell(0, 2))!;
        Assert.Equal(["b", "a"], layout.Pages[0].Tiles.Select(t => t.Uses!));
        Assert.All(layout.Pages[0].Tiles, t => Assert.NotNull(t.Column));
    }

    [Fact]
    public void A_layout_from_before_tiles_had_places_draws_as_it_did()
    {
        const string json = """{"version":1,"pages":[{"id":"p","title":"P","style":"grid","tiles":[{"id":"t1","label":"A","icon":"lamp","uses":"a"},{"id":"t2","label":"B","icon":"lamp","uses":"b"},{"id":"t3","label":"C","icon":"lamp","uses":"c"},{"id":"t4","label":"D","icon":"lamp","uses":"d"},{"id":"t5","label":"E","icon":"lamp","uses":"e"}]}]}""";
        var layout = LayoutJson.Deserialize(json);
        Assert.Equal("aabbccdd/aabbccdd/ee....../ee......", Drawn(layout));

        // Written back, a tile carries its place but no size, so an older panel reads it as before.
        var written = LayoutJson.Serialize(layout.UpdatePage(0, p => p)!);
        Assert.Contains("\"column\":0,\"row\":2", written);
        Assert.DoesNotContain("width", written);
    }
}
