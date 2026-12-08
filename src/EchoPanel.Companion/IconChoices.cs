using System.Collections.ObjectModel;
using EchoPanel.Core;
using EchoPanel.Core.Pc;
using EchoPanel.UI;

namespace EchoPanel.Companion;

/// <summary>An icon in the chooser: what is stored when it is picked, and its name for the tooltip.</summary>
public sealed record IconChoice(string Icon, string Name);

/// <summary>An app on the PC: its icon (drawn, kept once picked), its name, and what a shortcut opens for it.</summary>
public sealed record PcAppChoice(string Icon, string Name, string Target);

/// <summary>
/// What the icon chooser offers: a common few, every Material Design icon by Pictogrammers'
/// categories, brands' logos, the pictures kept on this PC, and the apps in its Start menu.
/// </summary>
public static class IconChoices
{
    public const string Suggested = "Suggested";
    public const string Pictures = "Your pictures";
    public const string Apps = "Apps on this PC";
    public const string All = "All icons";

    static readonly string[] Common =
    [
        "lightbulb", "lightbulb-group", "lamp", "floor-lamp", "ceiling-light", "led-strip-variant", "desk-lamp", "string-lights",
        "television", "speaker", "music", "play-pause", "skip-next", "volume-high", "cast", "remote-tv",
        "thermometer", "radiator", "fan", "air-conditioner", "water-percent", "snowflake", "fire", "weather-partly-cloudy",
        "lock", "door", "garage", "cctv", "bell", "shield-home", "motion-sensor", "window-shutter",
        "power", "power-plug", "monitor", "laptop", "desktop-tower", "gamepad-variant", "printer", "console",
        "home", "sofa", "bed", "silverware-fork-knife", "washing-machine", "robot-vacuum", "fridge", "coffee",
        "weather-night", "white-balance-sunny", "movie-open", "book-open-variant", "car", "flower", "dog", "gesture-tap",
    ];

    static readonly Lazy<IconIndex> index = new(() =>
    {
        using var stream = typeof(IconChoices).Assembly.GetManifestResourceStream("EchoPanel.mdi-tags.txt")
            ?? throw new InvalidOperationException("mdi-tags.txt is not embedded");
        using var reader = new StreamReader(stream);
        var inFont = Mdi.Names.ToHashSet(StringComparer.Ordinal);   // the list is the font's own version, but be sure
        return new IconIndex(IconIndex.ReadMdi(reader).Where(e => inFont.Contains(e.Icon)).ToList().Concat(IconIndex.FromBrands(Brands.All)));
    });

    public static IconIndex Index => index.Value;

    /// <summary>Every category, in the order the chooser lists them: its own first, then Pictogrammers'.</summary>
    public static IReadOnlyList<string> Categories =>
        [Suggested, Pictures, Apps, IconIndex.Brands, All, .. Index.Categories.Where(c => c != IconIndex.Brands)];

    static IReadOnlyList<IconChoice> StoredPictures() =>
        CompanionHost.Instance.PictureStore.All().Select(p => new IconChoice(Icons.Picture(p.Id), p.Name)).ToList();

    /// <summary>The icons of a category; not <see cref="Apps"/>, which is found as it is shown (<see cref="AppIcons"/>).</summary>
    public static IReadOnlyList<IconChoice> In(string category) => category switch
    {
        Suggested => Common.Select(i => new IconChoice(i, i)).ToList(),
        Pictures => StoredPictures(),
        All => Index.All.Where(e => !e.Icon.StartsWith(Icons.BrandPrefix, StringComparison.Ordinal)).Select(Choice).ToList(),
        _ => Index.In(category).Select(Choice).ToList(),
    };

    /// <summary>Everything a search finds: kept pictures by name, then icons and logos.</summary>
    public static IReadOnlyList<IconChoice> Find(string query)
    {
        var words = query.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var pictures = StoredPictures().Where(p => words.Length > 0 && words.All(w => p.Name.Contains(w, StringComparison.OrdinalIgnoreCase)));
        return [.. pictures, .. Index.Find(query).Select(Choice)];
    }

    static IconChoice Choice(IconEntry e) => new(e.Icon, e.Name);

    /// <summary>An icon's name for people: a brand's or picture's own name, or the icon's.</summary>
    public static string NameOf(string? icon)
    {
        var name = Icons.Parse(icon);
        return name.Kind switch
        {
            IconKind.Brand => Brands.Find(name.Name)?.Title ?? name.Name,
            IconKind.Picture => CompanionHost.Instance.PictureStore.Find(name.Name)?.Name ?? "a picture",
            _ => name.Name,
        };
    }

    // ---- The apps Start lists: their icons are drawn once, the first time they are asked for, and kept
    // only when one is picked

    /// <summary>An app's icon drawn but not yet kept: kept when it is picked.</summary>
    sealed record Drawn(byte[] Png, string Name, string Target);

    static readonly Dictionary<string, Drawn> drawn = new(StringComparer.Ordinal);   // by picture id
    static readonly ObservableCollection<IconChoice> appIcons = [];
    static readonly ObservableCollection<PcAppChoice> apps = [];
    static Task? finding;

    /// <summary>The apps' icons, filling in as they are drawn.</summary>
    public static ObservableCollection<IconChoice> AppIcons(IDispatcher dispatcher)
    {
        Find(dispatcher);
        return appIcons;
    }

    /// <summary>The apps, with their icons, filling in as the icons are drawn.</summary>
    public static ObservableCollection<PcAppChoice> AppsOnPc(IDispatcher dispatcher)
    {
        Find(dispatcher);
        return apps;
    }

    /// <summary>The name of the app a shortcut opens, once the apps have been found; null before, or for anything else.</summary>
    public static string? AppName(string? target) =>
        target is null ? null : apps.FirstOrDefault(a => string.Equals(a.Target, target, StringComparison.OrdinalIgnoreCase))?.Name;

    /// <summary>What a shortcut opens, for reading: an app by its name, anything else as it was written.</summary>
    public static string? Describe(string? target) =>
        PcApps.IdOf(target) is null ? target : AppName(target) ?? "an app on this PC";

    static void Find(IDispatcher dispatcher)
    {
#if WINDOWS
        finding ??= Task.Run(async () =>
        {
            foreach (var app in Platforms.Windows.AppIcons.Apps())
            {
                if (await Platforms.Windows.AppIcons.PictureOf(app.Target) is not { } png) continue;
                var id = PictureStore.IdOf(png);
                EchoPanel.UI.Pictures.Add(id, png);
                lock (drawn) drawn[id] = new Drawn(png, app.Name, app.Target);
                dispatcher.Dispatch(() =>
                {
                    appIcons.Add(new IconChoice(Icons.Picture(id), app.Name));
                    apps.Add(new PcAppChoice(Icons.Picture(id), app.Name, app.Target));
                });
            }
        });
#endif
    }

    /// <summary>
    /// The icon to store for what was picked: an app's icon picked from the apps on the PC is kept on the
    /// PC first, so it lasts and can be sent to the Shows.
    /// </summary>
    public static string Keep(string icon)
    {
        var name = Icons.Parse(icon);
        Drawn? app;
        lock (drawn) app = name.Kind == IconKind.Picture ? drawn.GetValueOrDefault(name.Name) : null;
        if (app is not null && CompanionHost.Instance.PictureStore.Find(name.Name) is null)
            CompanionHost.Instance.AddPicture(app.Png, app.Name, app.Target);
        return icon;
    }

    /// <summary>A program, shortcut or picture file's icon, kept; null when Windows can't draw it.</summary>
    public static async Task<string?> FromFile(string path)
    {
#if WINDOWS
        if (await Platforms.Windows.AppIcons.PictureOf(path) is not { } png) return null;
        return Icons.Picture(CompanionHost.Instance.AddPicture(png, System.IO.Path.GetFileNameWithoutExtension(path), path));
#else
        await Task.CompletedTask;
        return null;
#endif
    }
}
