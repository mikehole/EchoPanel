using System.Text.Json;

namespace EchoPanel.Core;

/// <summary>Keeps the catalog of widgets and actions in tiles.json beside the layouts, written beside itself and moved into place.</summary>
public sealed class TileCatalogStore(string path)
{
    public string Path { get; } = path;

    public static TileCatalogStore Default() => new(System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EchoPanel", "tiles.json"));

    /// <summary>The saved catalog, or null when there is none yet. An older version is returned as it is, for <see cref="TileCatalog.Upgrade"/>.</summary>
    /// <exception cref="LayoutException">The file exists but isn't one this build can read.</exception>
    public TileCatalog? Load()
    {
        if (!File.Exists(Path)) return null;
        TileCatalog? catalog;
        try { catalog = JsonSerializer.Deserialize<TileCatalog>(File.ReadAllText(Path), LayoutJson.Options); }
        catch (JsonException e) { throw new LayoutException($"{Path} isn't readable: {e.Message}"); }
        if (catalog is null) throw new LayoutException($"{Path} is empty.");
        if (catalog.Version is < 1 or > TileCatalog.CurrentVersion)
            throw new LayoutException($"{Path} is catalog version {catalog.Version}; this build reads 1 to {TileCatalog.CurrentVersion}.");
        return catalog;
    }

    public void Save(TileCatalog catalog)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var temp = Path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(catalog, LayoutJson.Options));
        File.Move(temp, Path, overwrite: true);
    }
}
