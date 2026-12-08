using System.Security.Cryptography;
using System.Text.Json;

namespace EchoPanel.Core;

public enum IconKind
{
    /// <summary>Material Design Icons, named as Home Assistant names them: "lightbulb" or "mdi:lightbulb".</summary>
    Mdi,
    /// <summary>A brand's logo from Simple Icons: "si:" and its slug ("si:discord"), drawn in the brand's colour.</summary>
    Brand,
    /// <summary>A picture, such as an app's own icon taken from the PC: "app:" and its id. It travels with the layout.</summary>
    Picture,
}

/// <summary>An icon as a tile, page or catalog entry names it, read into which set it is from and its name there.</summary>
public readonly record struct IconName(IconKind Kind, string Name)
{
    public override string ToString() => Kind switch
    {
        IconKind.Brand => Icons.BrandPrefix + Name,
        IconKind.Picture => Icons.PicturePrefix + Name,
        _ => Name,
    };
}

/// <summary>
/// The icons a tile or page can have. Every icon is a string, so they all fit where an icon always
/// went: a plain name is one of Material Design Icons, as before; "si:" names a brand's logo and
/// "app:" a picture. An older panel draws the last two as its question-mark icon.
/// </summary>
public static class Icons
{
    public const string BrandPrefix = "si:";
    public const string PicturePrefix = "app:";
    const string MdiPrefix = "mdi:";

    public static IconName Parse(string? icon)
    {
        if (string.IsNullOrWhiteSpace(icon)) return new(IconKind.Mdi, "");
        if (icon.StartsWith(BrandPrefix, StringComparison.Ordinal)) return new(IconKind.Brand, icon[BrandPrefix.Length..]);
        if (icon.StartsWith(PicturePrefix, StringComparison.Ordinal)) return new(IconKind.Picture, icon[PicturePrefix.Length..]);
        return new(IconKind.Mdi, icon.StartsWith(MdiPrefix, StringComparison.Ordinal) ? icon[MdiPrefix.Length..] : icon);
    }

    public static string Brand(string slug) => BrandPrefix + slug;
    public static string Picture(string id) => PicturePrefix + id;

    /// <summary>The pictures a layout draws, by id: its tiles' icons and its pages' own.</summary>
    public static IReadOnlySet<string> PicturesIn(PanelLayout layout) =>
        layout.Pages.SelectMany(p => p.Tiles.Select(t => t.Icon).Append(p.Icon))
            .Select(Parse)
            .Where(i => i.Kind == IconKind.Picture && i.Name.Length > 0)
            .Select(i => i.Name)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The layout with the pictures it draws carried in it (<see cref="PanelLayout.Pictures"/>), so a
    /// panel has them without asking. A picture <paramref name="load"/> can't find is left out, and draws
    /// as the question-mark icon.
    /// </summary>
    public static PanelLayout WithPictures(PanelLayout layout, Func<string, byte[]?> load)
    {
        var pictures = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var id in PicturesIn(layout))
            if (load(id) is { Length: > 0 } png) pictures[id] = Convert.ToBase64String(png);
        return layout with { Pictures = pictures.Count == 0 ? null : pictures };
    }
}

/// <summary>A brand's logo in the Simple Icons font: its slug, its character, its colour (RRGGBB) and its name.</summary>
public sealed record Brand(string Slug, string Glyph, string Colour, string Title);

/// <summary>Simple Icons' brands (simpleicons.org, CC0), from the list the font was built with.</summary>
public static class Brands
{
    public const string FontFamily = "SimpleIcons";

    static readonly Lazy<(IReadOnlyList<Brand> All, Dictionary<string, Brand> BySlug)> data = new(Load);

    public static IReadOnlyList<Brand> All => data.Value.All;

    public static Brand? Find(string? slug) => slug is not null && data.Value.BySlug.TryGetValue(slug, out var brand) ? brand : null;

    /// <summary>Reads the list: "slug codepoint colour title" a line, "#" lines left out.</summary>
    public static IReadOnlyList<Brand> Read(TextReader reader)
    {
        var all = new List<Brand>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var parts = line.Split(' ', 4);
            if (parts.Length < 4 || !int.TryParse(parts[1], System.Globalization.NumberStyles.HexNumber, null, out var code)) continue;
            all.Add(new Brand(parts[0], char.ConvertFromUtf32(code), parts[2], parts[3]));
        }
        return all;
    }

    static (IReadOnlyList<Brand>, Dictionary<string, Brand>) Load()
    {
        using var stream = typeof(Brands).Assembly.GetManifestResourceStream("EchoPanel.simple-icons.txt")
            ?? throw new InvalidOperationException("simple-icons.txt is not embedded");
        using var reader = new StreamReader(stream);
        var all = Read(reader);
        return (all, all.ToDictionary(b => b.Slug, StringComparer.Ordinal));
    }
}

/// <summary>A picture kept by the companion, as the chooser lists it: its id and where it came from.</summary>
public sealed record PictureInfo(string Id, string Name, string? Source = null);

/// <summary>
/// The companion's pictures: PNG files named by a hash of their bytes, so one picture added twice is
/// kept once, with a list of their names beside them. A tile names one as "app:" and its id.
/// </summary>
public sealed class PictureStore(string folder)
{
    readonly string index = System.IO.Path.Combine(folder, "pictures.json");
    static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public string Folder => folder;

    public IReadOnlyList<PictureInfo> All()
    {
        try { return JsonSerializer.Deserialize<List<PictureInfo>>(File.ReadAllText(index), Options) ?? []; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return []; }
    }

    public PictureInfo? Find(string id) => All().FirstOrDefault(p => p.Id == id);

    /// <summary>The picture's bytes; null when there is no such picture, or the id is not one of ours.</summary>
    public byte[]? Load(string id)
    {
        if (!IsId(id)) return null;
        try { return File.ReadAllBytes(PathOf(id)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Keeps a PNG under <paramref name="name"/> and returns its id; the same picture again keeps its first name.</summary>
    public string Add(byte[] png, string name, string? source = null)
    {
        var id = IdOf(png);
        Directory.CreateDirectory(folder);
        if (!File.Exists(PathOf(id))) File.WriteAllBytes(PathOf(id), png);
        var all = All().ToList();
        if (all.All(p => p.Id != id))
        {
            all.Add(new PictureInfo(id, name, source));
            File.WriteAllText(index, JsonSerializer.Serialize(all, Options));
        }
        return id;
    }

    /// <summary>The first 16 hex digits of the bytes' SHA-256: short, and only ever letters and digits.</summary>
    public static string IdOf(byte[] png) => Convert.ToHexStringLower(SHA256.HashData(png))[..16];

    static bool IsId(string id) => id.Length == 16 && id.All(char.IsAsciiHexDigitLower);

    string PathOf(string id) => System.IO.Path.Combine(folder, id + ".png");
}
