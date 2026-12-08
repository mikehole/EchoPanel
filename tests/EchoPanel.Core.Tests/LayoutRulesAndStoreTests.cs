using EchoPanel.Core;

namespace EchoPanel.Core.Tests;

public class LayoutRulesTests
{
    [Fact]
    public void The_sample_layout_has_no_problems() => Assert.Empty(LayoutRules.Problems(SampleLayout.Create()));

    [Fact]
    public void A_page_with_more_tiles_than_it_shows_is_a_problem()
    {
        var tiles = Enumerable.Range(0, 7).Select(i => new TileDefinition { Id = $"t{i}", Label = "T", Icon = "lamp" }).ToList();
        var layout = new PanelLayout { Pages = [new PageDefinition { Id = "home", Title = "Home", Style = PageStyle.Home, Tiles = tiles }] };

        Assert.Contains(LayoutRules.Problems(layout), p => p.Contains("1 doesn't fit"));
    }

    [Fact]
    public void Big_tiles_count_by_the_cells_they_cover()
    {
        var tiles = Enumerable.Range(0, 3).Select(i => new TileDefinition { Id = $"t{i}", Label = "T", Icon = "lamp", Width = 4, Height = 4 }).ToList();
        var layout = new PanelLayout { Pages = [new PageDefinition { Id = "p", Title = "P", Tiles = tiles }] };

        Assert.Contains(LayoutRules.Problems(layout), p => p.Contains("1 doesn't fit"));
        Assert.Empty(LayoutRules.Problems(layout with { Pages = [layout.Pages[0] with { Tiles = tiles[..2] }] }));
    }

    [Fact]
    public void A_home_page_anywhere_but_first_is_a_problem()
    {
        var layout = new PanelLayout
        {
            Pages =
            [
                new PageDefinition { Id = "a", Title = "A" },
                new PageDefinition { Id = "b", Title = "B", Style = PageStyle.Home },
            ],
        };

        Assert.Contains(LayoutRules.Problems(layout), p => p.Contains("isn't first"));
    }

    [Fact]
    public void An_id_used_twice_is_a_problem_across_pages_and_tiles()
    {
        var layout = new PanelLayout
        {
            Pages = [new PageDefinition { Id = "x", Title = "X", Tiles = [new TileDefinition { Id = "x", Label = "T", Icon = "lamp" }] }],
        };

        Assert.Contains(LayoutRules.Problems(layout), p => p.Contains("'x' is used twice"));
    }

    [Fact]
    public void A_new_id_avoids_every_taken_id()
    {
        var taken = Enumerable.Range(0, 1000).Select(_ => LayoutRules.NewId("tile", [])).ToHashSet();
        var id = LayoutRules.NewId("tile", taken);

        Assert.DoesNotContain(id, taken);
        Assert.StartsWith("tile-", id);
        Assert.Equal("tile-".Length + 6, id.Length);
    }

    [Theory]
    [InlineData(PageStyle.Home, 6, 4)]
    [InlineData(PageStyle.Grid, 8, 4)]
    public void Each_page_style_has_the_grid_it_draws(PageStyle style, int columns, int rows) =>
        Assert.Equal((columns, rows), PageGrid.Size(style));
}

public sealed class LayoutStoreTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "echopanel-tests-" + Guid.NewGuid().ToString("N"));
    LayoutStore Store => new(Path.Combine(dir, "sub", "layout.json"));

    public void Dispose() { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }

    [Fact]
    public void Nothing_saved_loads_as_null() => Assert.Null(Store.Load());

    [Fact]
    public void A_saved_layout_loads_back_and_leaves_no_temporary_file()
    {
        Store.Save(SampleLayout.Create());

        Assert.Equal(SampleLayout.Create().Pages.Count, Store.Load()!.Pages.Count);
        Assert.False(File.Exists(Store.Path + ".tmp"));
    }

    [Fact]
    public void A_file_that_isnt_a_layout_is_refused_with_its_path()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Store.Path)!);
        File.WriteAllText(Store.Path, "not json");

        var e = Assert.Throws<LayoutException>(() => Store.Load());
        Assert.Contains(Store.Path, e.Message);
    }
}
