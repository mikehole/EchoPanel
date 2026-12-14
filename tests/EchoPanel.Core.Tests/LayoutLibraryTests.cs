namespace EchoPanel.Core.Tests;

public sealed class LayoutLibraryTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("echopanel-library-").FullName;

    public void Dispose() => Directory.Delete(dir, recursive: true);

    static PanelLayout Titled(string title) => new() { Pages = [new PageDefinition { Id = "p", Title = title }] };

    [Fact]
    public void A_show_that_names_no_layout_or_a_deleted_one_uses_the_default()
    {
        var library = LayoutLibrary.Of(Titled("Main")).Add("Bedside", Titled("Bedside"), out var bedside);
        Assert.Equal("Main", library.For(null).Name);
        Assert.Equal("Bedside", library.For(bedside).Name);
        Assert.Equal("Main", library.For("layout-gone").Name);
    }

    [Fact]
    public void The_last_layout_cannot_be_deleted()
    {
        var library = LayoutLibrary.Of(Titled("Main"));
        Assert.Null(library.Delete(library.DefaultId));
    }

    [Fact]
    public void Deleting_the_default_makes_another_the_default()
    {
        var library = LayoutLibrary.Of(Titled("Main")).Add("Bedside", Titled("Bedside"), out var bedside);
        var left = library.Delete(library.DefaultId)!;
        Assert.Equal(bedside, left.DefaultId);
        Assert.Single(left.Layouts);
    }

    [Fact]
    public void Names_stay_distinct()
    {
        var named = LayoutLibrary.Of(Titled("Main")).Add("Main", Titled("x"), out var second);
        Assert.Equal("Main 2", named.Find(second)!.Name);
        Assert.Equal("Main copy", named.Duplicate(named.DefaultId, out var copy)!.Find(copy)!.Name);

        Assert.Null(named.Rename(second, "main"));   // another layout has it, whatever the case
        Assert.Null(named.Rename(second, "   "));
        Assert.Equal("Hall", named.Rename(second, "  Hall ")!.Find(second)!.Name);
        Assert.Equal(LayoutLibrary.MaxNameLength, named.Rename(second, new string('x', 99))!.Find(second)!.Name.Length);
    }

    [Fact]
    public void Any_layout_can_be_made_the_default()
    {
        var library = LayoutLibrary.Of(Titled("Main")).Add("Bedside", Titled("Bedside"), out var bedside);
        Assert.Equal(bedside, library.MakeDefault(bedside)!.DefaultId);
        Assert.Null(library.MakeDefault("layout-gone"));
    }

    [Fact]
    public void A_library_read_from_a_damaged_file_is_made_sound()
    {
        var odd = new LayoutLibrary
        {
            DefaultId = "missing",
            Layouts =
            [
                new NamedLayout { Id = "a", Name = "  ", Layout = Titled("A") },
                new NamedLayout { Id = "a", Name = "Twin", Layout = Titled("A again") },
            ],
        }.Normalised();
        Assert.Equal("a", odd.DefaultId);
        Assert.Equal("Layout", Assert.Single(odd.Layouts).Name);
    }

    [Fact]
    public void The_single_layout_from_before_becomes_Main()
    {
        var legacy = Path.Combine(dir, "layout.json");
        new LayoutStore(legacy).Save(Titled("Old page"));
        var store = new LayoutLibraryStore(Path.Combine(dir, "layouts.json"), legacy);

        var library = store.Load()!;
        Assert.Equal("Main", library.Default.Name);
        Assert.Equal("Old page", library.Default.Layout.Pages[0].Title);

        store.Save(library.Add("Bedside", Titled("Bedside"), out _));
        Assert.Equal(2, store.Load()!.Layouts.Count); // the library wins once it exists
        Assert.True(File.Exists(legacy));             // and the old file is left alone
    }

    [Fact]
    public void Nothing_saved_yet_reads_as_null_and_a_damaged_file_says_so()
    {
        var path = Path.Combine(dir, "layouts.json");
        var store = new LayoutLibraryStore(path, Path.Combine(dir, "layout.json"));
        Assert.Null(store.Load());

        File.WriteAllText(path, "{ not json");
        Assert.Throws<LayoutException>(() => store.Load());

        File.WriteAllText(path, """{"defaultId":"a","layouts":[{"id":"a","name":"A","layout":{"version":99,"pages":[]}}]}""");
        Assert.Contains("version 99", Assert.Throws<LayoutException>(() => store.Load()).Message);
    }

    [Fact]
    public void A_new_install_starts_with_an_empty_home_page_and_adds_nothing_to_the_catalog()
    {
        // The Show's sample (lights, media, scenes) is a demo: copied into a new install, every tile became
        // a widget or action tied to nothing, which had to be deleted one by one.
        var library = LayoutLibrary.Starter();

        var page = Assert.Single(Assert.Single(library.Layouts).Layout.Pages);
        Assert.Equal(PageStyle.Home, page.Style);
        Assert.Empty(page.Tiles);
        Assert.Empty(LayoutRules.Problems(library.Default.Layout));
        Assert.Null(new TileCatalog().Adopt(library));
    }

    [Fact]
    public void A_library_with_no_readable_layouts_becomes_the_empty_start_too()
    {
        var library = new LayoutLibrary { DefaultId = "x", Layouts = [] }.Normalised();

        Assert.Empty(library.Default.Layout.Pages.SelectMany(p => p.Tiles));
    }
}
