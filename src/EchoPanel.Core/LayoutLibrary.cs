namespace EchoPanel.Core;

/// <summary>A layout with the name the companion knows it by. Shows that use it all draw it.</summary>
public sealed record NamedLayout
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required PanelLayout Layout { get; init; }
}

/// <summary>
/// The companion's layouts. Each Show uses one (<see cref="PanelSettings.LayoutId"/>), and a Show
/// that names none, or names one that has gone, uses the default. There is always at least one.
/// Every edit returns a new library, or null when it would break a rule.
/// </summary>
public sealed record LayoutLibrary
{
    public const int MaxNameLength = 40;
    public const string FirstName = "Main";

    public int Version { get; init; } = 1;
    public required string DefaultId { get; init; }
    public required IReadOnlyList<NamedLayout> Layouts { get; init; }

    /// <summary>A library of one layout, which is the default.</summary>
    public static LayoutLibrary Of(PanelLayout layout, string name = FirstName)
    {
        var id = LayoutRules.NewId("layout", []);
        return new LayoutLibrary { DefaultId = id, Layouts = [new NamedLayout { Id = id, Name = CleanName(name, FirstName), Layout = layout }] };
    }

    /// <summary>
    /// What a new install starts with: one home page (clock and weather) and no tiles, so the catalog starts
    /// empty too. Not <see cref="SampleLayout"/>, the Show's demo, whose tiles would each become a widget or
    /// action tied to nothing.
    /// </summary>
    public static LayoutLibrary Starter() => Of(new PanelLayout
    {
        Pages = [new PageDefinition { Id = "home", Title = "Home", Style = PageStyle.Home, Tiles = [] }],
    });

    public NamedLayout Default => Find(DefaultId) ?? Layouts[0];

    public NamedLayout? Find(string? id) => id is null ? null : Layouts.FirstOrDefault(l => l.Id == id);

    /// <summary>The layout a Show uses: the one it names if that still exists, otherwise the default.</summary>
    public NamedLayout For(string? layoutId) => Find(layoutId) ?? Default;

    /// <summary>The same library made sound, whatever was read: a default that exists, distinct ids, names that aren't blank.</summary>
    public LayoutLibrary Normalised()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var layouts = Layouts
            .Where(l => l is { Id: not null, Layout: not null } && seen.Add(l.Id))
            .Select(l => l with { Name = CleanName(l.Name, "Layout") })
            .ToList();
        if (layouts.Count == 0) return Starter();
        return this with
        {
            Layouts = layouts,
            DefaultId = layouts.Any(l => l.Id == DefaultId) ? DefaultId : layouts[0].Id,
        };
    }

    public LayoutLibrary? Replace(string id, PanelLayout layout) =>
        Find(id) is null ? null : this with { Layouts = Layouts.Select(l => l.Id == id ? l with { Layout = layout } : l).ToList() };

    /// <summary>Adds a layout under a name no other layout has ("Bedside", then "Bedside 2").</summary>
    public LayoutLibrary Add(string name, PanelLayout layout, out string id)
    {
        id = LayoutRules.NewId("layout", Layouts.Select(l => l.Id));
        return this with { Layouts = [.. Layouts, new NamedLayout { Id = id, Name = UniqueName(name), Layout = layout }] };
    }

    public LayoutLibrary? Duplicate(string id, out string newId)
    {
        newId = "";
        if (Find(id) is not { } source) return null;
        return Add($"{source.Name} copy", source.Layout, out newId);
    }

    /// <summary>Renames a layout; null when the name is blank or another layout has it.</summary>
    public LayoutLibrary? Rename(string id, string name)
    {
        var clean = CleanName(name, "");
        if (clean.Length == 0 || Find(id) is null) return null;
        if (Layouts.Any(l => l.Id != id && string.Equals(l.Name, clean, StringComparison.OrdinalIgnoreCase))) return null;
        return this with { Layouts = Layouts.Select(l => l.Id == id ? l with { Name = clean } : l).ToList() };
    }

    public LayoutLibrary? MakeDefault(string id) => Find(id) is null ? null : this with { DefaultId = id };

    /// <summary>
    /// Removes a layout; null for the last one. If it was the default, the first left becomes the
    /// default. Shows that used it fall back to the default through <see cref="For"/>.
    /// </summary>
    public LayoutLibrary? Delete(string id)
    {
        if (Layouts.Count <= 1 || Find(id) is null) return null;
        var left = Layouts.Where(l => l.Id != id).ToList();
        return this with { Layouts = left, DefaultId = DefaultId == id ? left[0].Id : DefaultId };
    }

    string UniqueName(string name)
    {
        var clean = CleanName(name, "Layout");
        bool Taken(string n) => Layouts.Any(l => string.Equals(l.Name, n, StringComparison.OrdinalIgnoreCase));
        if (!Taken(clean)) return clean;
        for (var i = 2; ; i++)
        {
            var suffix = $" {i}";
            var candidate = (clean.Length + suffix.Length > MaxNameLength ? clean[..(MaxNameLength - suffix.Length)].TrimEnd() : clean) + suffix;
            if (!Taken(candidate)) return candidate;
        }
    }

    static string CleanName(string? name, string fallback)
    {
        var clean = new string((name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (clean.Length > MaxNameLength) clean = clean[..MaxNameLength].TrimEnd();
        return clean.Length == 0 ? fallback : clean;
    }
}
