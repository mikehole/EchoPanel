using System.Text.Json;

namespace EchoPanel.Core.Updates;

/// <summary>
/// Written just before the companion restarts into an update: the release whose Show app its Shows should
/// get once it is running again. The updated companion reads it, updates its Shows, and clears it.
/// </summary>
public sealed record PendingShowUpdate(ReleaseVersion Version)
{
    sealed record Saved(string Version);

    /// <summary>The pending update, or null when there is none or the file can't be read.</summary>
    public static PendingShowUpdate? Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(path));
            return ReleaseVersion.TryParse(saved?.Version, out var version) ? new PendingShowUpdate(version) : null;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new Saved(Version.ToString())));
        File.Move(temp, path, overwrite: true);
    }

    public static void Clear(string path) => File.Delete(path);
}
