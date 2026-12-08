namespace EchoPanel.Core;

/// <summary>
/// Keeps the layout in one JSON file. A save writes a temporary file beside it and moves it into
/// place, so a crash mid-save leaves the previous layout rather than half of a new one.
/// </summary>
public sealed class LayoutStore(string path)
{
    public string Path { get; } = path;

    /// <summary>The companion's own file, under the user's local application data.</summary>
    public static LayoutStore Default() => new(System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EchoPanel", "layout.json"));

    /// <summary>The saved layout, or null when there is none yet.</summary>
    /// <exception cref="LayoutException">The file exists but isn't a layout this build can read.</exception>
    public PanelLayout? Load()
    {
        if (!File.Exists(Path)) return null;
        try { return LayoutJson.Deserialize(File.ReadAllText(Path)); }
        catch (System.Text.Json.JsonException e) { throw new LayoutException($"{Path} isn't a readable layout: {e.Message}"); }
    }

    public void Save(PanelLayout layout)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var temp = Path + ".tmp";
        File.WriteAllText(temp, LayoutJson.Serialize(layout));
        File.Move(temp, Path, overwrite: true);
    }
}
