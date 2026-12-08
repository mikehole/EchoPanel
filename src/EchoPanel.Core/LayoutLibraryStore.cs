using System.Text.Json;

namespace EchoPanel.Core;

/// <summary>
/// Keeps the companion's layouts in one JSON file, written beside itself and moved into place as
/// <see cref="LayoutStore"/> does. Before there were several layouts there was one, in
/// <c>layout.json</c>: when there is no library yet, that layout is read as its first, "Main".
/// The old file is left as it was.
/// </summary>
public sealed class LayoutLibraryStore(string path, string? legacyPath = null)
{
    public string Path { get; } = path;
    public string? LegacyPath { get; } = legacyPath;

    public static LayoutLibraryStore Default()
    {
        var dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EchoPanel");
        return new(System.IO.Path.Combine(dir, "layouts.json"), System.IO.Path.Combine(dir, "layout.json"));
    }

    /// <summary>The file the layouts were last read from or will be written to, whichever exists.</summary>
    public string? ExistingPath => File.Exists(Path) ? Path : LegacyPath is not null && File.Exists(LegacyPath) ? LegacyPath : null;

    /// <summary>The saved layouts, or null when there are none yet.</summary>
    /// <exception cref="LayoutException">The file exists but isn't one this build can read.</exception>
    public LayoutLibrary? Load()
    {
        if (File.Exists(Path))
        {
            LayoutLibrary? library;
            try { library = JsonSerializer.Deserialize<LayoutLibrary>(File.ReadAllText(Path), LayoutJson.Options); }
            catch (JsonException e) { throw new LayoutException($"{Path} isn't readable: {e.Message}"); }
            if (library is null) throw new LayoutException($"{Path} is empty.");
            if (library.Layouts.FirstOrDefault(l => l.Layout?.Version is { } v && v != PanelLayout.CurrentVersion) is { } newer)
                throw new LayoutException($"“{newer.Name}” is layout version {newer.Layout.Version}; this build reads {PanelLayout.CurrentVersion}.");
            return library.Normalised();
        }
        if (LegacyPath is not null && new LayoutStore(LegacyPath).Load() is { } single)
            return LayoutLibrary.Of(single);
        return null;
    }

    public void Save(LayoutLibrary library)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var temp = Path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(library, LayoutJson.Options));
        File.Move(temp, Path, overwrite: true);
    }
}
