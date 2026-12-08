namespace EchoPanel.Core.Tests;

public class IconsTests
{
    [Theory]
    [InlineData("lightbulb", IconKind.Mdi, "lightbulb")]
    [InlineData("mdi:lightbulb", IconKind.Mdi, "lightbulb")]
    [InlineData("si:discord", IconKind.Brand, "discord")]
    [InlineData("app:0123456789abcdef", IconKind.Picture, "0123456789abcdef")]
    [InlineData("", IconKind.Mdi, "")]
    [InlineData(null, IconKind.Mdi, "")]
    public void An_icon_names_its_set_and_its_name_there(string? icon, IconKind kind, string name)
    {
        Assert.Equal(new IconName(kind, name), Icons.Parse(icon));
    }

    [Theory]
    [InlineData("si:zoom")]
    [InlineData("app:0123456789abcdef")]
    [InlineData("television")]
    public void An_icon_read_and_written_again_is_the_same(string icon) => Assert.Equal(icon, Icons.Parse(icon).ToString());

    [Fact]
    public void Every_brand_has_a_character_in_the_fonts_private_area_and_a_colour()
    {
        Assert.True(Brands.All.Count > 3000);
        Assert.All(Brands.All, b =>
        {
            Assert.Matches("^[0-9A-F]{6}$", b.Colour);
            Assert.InRange(char.ConvertToUtf32(b.Glyph, 0), 0xE000, 0xF8FF);
        });
        Assert.Equal(Brands.All.Count, Brands.All.Select(b => b.Slug).Distinct().Count());
        Assert.Equal(("Discord", "5865F2"), (Brands.Find("discord")!.Title, Brands.Find("discord")!.Colour));
        Assert.Null(Brands.Find("no-such-brand"));
    }

    [Fact]
    public void A_brand_list_line_is_slug_codepoint_colour_then_the_rest_is_the_title()
    {
        var brands = Brands.Read(new StringReader("# comment\n\nzoom F78F 0B5CFF Zoom Video\nbroken line\n"));
        Assert.Equal(new Brand("zoom", "\uF78F", "0B5CFF", "Zoom Video"), Assert.Single(brands));
    }

    static PanelLayout Layout(params string[] icons) => new()
    {
        Pages =
        [
            new PageDefinition { Id = "a", Title = "A", Icon = "app:aaaaaaaaaaaaaaaa",
                Tiles = icons.Select((icon, i) => new TileDefinition { Id = $"t{i}", Label = "", Icon = icon }).ToList() },
        ],
    };

    [Fact]
    public void A_layout_carries_the_pictures_it_draws_and_only_those()
    {
        var layout = Layout("lightbulb", "app:bbbbbbbbbbbbbbbb", "si:discord", "app:bbbbbbbbbbbbbbbb", "app:cccccccccccccccc");
        var stored = new Dictionary<string, byte[]> { ["aaaaaaaaaaaaaaaa"] = [1, 2], ["bbbbbbbbbbbbbbbb"] = [3], ["dddddddddddddddd"] = [4] };

        var sent = Icons.WithPictures(layout, id => stored.GetValueOrDefault(id));

        Assert.Equal(["aaaaaaaaaaaaaaaa", "bbbbbbbbbbbbbbbb"], sent.Pictures!.Keys);   // the missing one is left out
        Assert.Equal(Convert.ToBase64String([1, 2]), sent.Pictures["aaaaaaaaaaaaaaaa"]);
        Assert.Equal(sent.Pictures, LayoutJson.Deserialize(LayoutJson.Serialize(sent)).Pictures);
        Assert.Null(Icons.WithPictures(Layout("lightbulb") with { Pages = [new PageDefinition { Id = "b", Title = "B" }] }, _ => null).Pictures);
        Assert.DoesNotContain("pictures", LayoutJson.Serialize(SampleLayout.Create()));
    }

    [Fact]
    public void The_picture_store_keeps_a_picture_once_by_its_hash_and_refuses_other_names()
    {
        var folder = Path.Combine(Path.GetTempPath(), "echopanel-pictures-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new PictureStore(folder);
            byte[] png = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];
            var id = store.Add(png, "Discord", @"C:\Apps\Discord.lnk");

            Assert.Equal(id, store.Add(png, "Another name"));
            Assert.Equal(PictureStore.IdOf(png), id);
            Assert.Matches("^[0-9a-f]{16}$", id);
            Assert.Equal(png, store.Load(id));
            Assert.Equal(new PictureInfo(id, "Discord", @"C:\Apps\Discord.lnk"), Assert.Single(store.All()));
            Assert.Null(store.Load("../pictures"));
            Assert.Null(store.Load("0123456789abcdef"));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }
}

public class IconIndexTests
{
    static readonly IconIndex Index = new(IconIndex.ReadMdi(new StringReader("""
        # comment
        play-pause|Audio;Video / Movie|
        play|Audio|start
        television|Home Automation;Device / Tech|tv
        lightbulb|Home Automation|bulb light
        abacus||
        """)).Concat(IconIndex.FromBrands([new Brand("playstation", "", "003791", "PlayStation"), new Brand("discord", "", "5865F2", "Discord")])));

    [Fact]
    public void Categories_are_alphabetical_with_the_uncategorised_in_other()
    {
        Assert.Equal(["Audio", IconIndex.Brands, "Device / Tech", "Home Automation", IconIndex.Uncategorised, "Video / Movie"], Index.Categories);
        Assert.Equal(["abacus"], Index.In(IconIndex.Uncategorised).Select(e => e.Icon));
        Assert.Equal(["si:playstation", "si:discord"], Index.In(IconIndex.Brands).Select(e => e.Icon));
    }

    [Theory]
    [InlineData("play", "play,play-pause,si:playstation")]       // starting with it, shortest first
    [InlineData("PLAY pause", "play-pause")]
    [InlineData("tv", "television")]                              // another name
    [InlineData("automation light", "lightbulb")]                 // a category and another name
    [InlineData("discord", "si:discord")]
    [InlineData("logo", "si:discord,si:playstation")]
    [InlineData("  ", "")]
    [InlineData("nothing-like-it", "")]
    public void A_search_finds_every_word_and_puts_the_closest_names_first(string query, string expected)
    {
        Assert.Equal(expected, string.Join(",", Index.Find(query).Select(e => e.Icon)));
    }

    [Fact]
    public void The_shipped_list_has_every_icon_once_with_most_categorised()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "EchoPanel.Companion", "Resources", "Icons", "mdi-tags.txt");
        var all = IconIndex.ReadMdi(new StringReader(File.ReadAllText(path))).ToList();
        Assert.True(all.Count > 7000);
        Assert.Equal(all.Count, all.Select(e => e.Icon).Distinct().Count());
        Assert.Contains(all, e => e.Icon == "lightbulb" && e.Categories.Contains("Home Automation"));
    }
}
