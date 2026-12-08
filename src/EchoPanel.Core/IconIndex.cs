namespace EchoPanel.Core;

/// <summary>An icon as the chooser offers it: what a tile stores, the name shown, its categories and the other words it is found by.</summary>
public sealed record IconEntry(string Icon, string Name, IReadOnlyList<string> Categories, IReadOnlyList<string> Words);

/// <summary>
/// Every icon the chooser offers, by category and by search: Material Design Icons with Pictogrammers'
/// categories, brands' logos, and the pictures kept on the PC.
/// </summary>
public sealed class IconIndex
{
    public const string Brands = "Brand logos";
    public const string Uncategorised = "Other";

    readonly IReadOnlyList<IconEntry> entries;

    public IconIndex(IEnumerable<IconEntry> entries)
    {
        this.entries = entries.ToList();
        Categories = this.entries.SelectMany(e => e.Categories.Count == 0 ? [Uncategorised] : e.Categories)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<IconEntry> All => entries;

    /// <summary>Every category, in alphabetical order; icons with none are in <see cref="Uncategorised"/>.</summary>
    public IReadOnlyList<string> Categories { get; }

    public IReadOnlyList<IconEntry> In(string category) =>
        entries.Where(e => category == Uncategorised ? e.Categories.Count == 0 : e.Categories.Contains(category)).ToList();

    /// <summary>
    /// The icons every word of <paramref name="query"/> is found in (the name, other names or
    /// categories), best first: a name starting with the first word, then one containing it, then
    /// the rest; shorter names first within each. A blank query finds nothing.
    /// </summary>
    public IReadOnlyList<IconEntry> Find(string query)
    {
        var words = Split(query);
        if (words.Length == 0) return [];
        return entries
            .Select(e => (Entry: e, Name: Key(e.Name), Others: e.Words.Select(Key).Concat(e.Categories.Select(Key)).ToList()))
            .Where(x => words.All(w => x.Name.Contains(w, StringComparison.Ordinal) || x.Others.Any(r => r.Contains(w, StringComparison.Ordinal))))
            .OrderBy(x => x.Name.StartsWith(words[0], StringComparison.Ordinal) ? 0 : x.Name.Contains(words[0], StringComparison.Ordinal) ? 1 : 2)
            .ThenBy(x => x.Name.Length)
            .ThenBy(x => x.Name, StringComparer.Ordinal)
            .Select(x => x.Entry)
            .ToList();
    }

    /// <summary>Lower case with hyphens as spaces, so "Play pause", "play-pause" and "PlayPause"'s parts all meet.</summary>
    static string Key(string s) => s.Replace('-', ' ').ToLowerInvariant();

    static string[] Split(string query) => query.Trim().ToLowerInvariant().Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Material Design Icons from Pictogrammers' list, reduced: "name|category;category|other names" a line.</summary>
    public static IEnumerable<IconEntry> ReadMdi(TextReader reader)
    {
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var parts = line.Split('|');
            if (parts.Length < 3 || parts[0].Length == 0) continue;
            yield return new IconEntry(parts[0], parts[0],
                parts[1].Split(';', StringSplitOptions.RemoveEmptyEntries),
                parts[2].Split(' ', StringSplitOptions.RemoveEmptyEntries));
        }
    }

    /// <summary>Brands' logos, found by their names and slugs.</summary>
    public static IEnumerable<IconEntry> FromBrands(IEnumerable<Brand> brands) =>
        brands.Select(b => new IconEntry(Icons.Brand(b.Slug), b.Title, [Brands], [b.Slug, "logo", "brand"]));
}
