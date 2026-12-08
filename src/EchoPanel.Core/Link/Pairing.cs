using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EchoPanel.Core.Link;

/// <summary>A panel the companion has paired with. Only a hash of its token is kept.</summary>
public sealed record PairedPanel
{
    public required string Id { get; init; }

    /// <summary>The name the panel gave when it paired; <see cref="Settings"/> holds the one it goes by.</summary>
    public required string Name { get; init; }

    public required string TokenHash { get; init; }
    public DateTimeOffset PairedAt { get; init; }

    /// <summary>
    /// Paired over TLS, so the panel knows the companion's certificate. One paired before the link
    /// was secured is refused until it pairs again; its settings are kept for when it does.
    /// </summary>
    public bool Secure { get; init; }

    /// <summary>
    /// Null until first changed in the companion (and for panels paired before settings existed), or
    /// until the layouts are next saved, which records the layout the panel is on.
    /// </summary>
    public PanelSettings? Settings { get; init; }

    public PanelSettings EffectiveSettings => (Settings ?? new PanelSettings { Name = Name }).Normalised();
}

/// <summary>What the companion keeps about itself: its own id, which panels find it by, and its panels.</summary>
public sealed record CompanionState
{
    public string CompanionId { get; init; } = Guid.NewGuid().ToString("N");
    public IReadOnlyList<PairedPanel> Panels { get; init; } = [];
}

/// <summary>The companion's state in one JSON file beside the layout, written the same way.</summary>
public sealed class CompanionStateStore(string path)
{
    public string Path { get; } = path;

    public static CompanionStateStore Default() => new(System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EchoPanel", "companion.json"));

    /// <summary>The saved state; a new one, saved at once, when there is none, so the id never changes.</summary>
    public CompanionState Load()
    {
        if (File.Exists(Path))
        {
            try
            {
                return JsonSerializer.Deserialize<CompanionState>(File.ReadAllText(Path), LayoutJson.Options)
                       ?? throw new LayoutException($"{Path} is empty.");
            }
            catch (JsonException e) { throw new LayoutException($"{Path} isn't readable: {e.Message}"); }
        }
        var state = new CompanionState();
        Save(state);
        return state;
    }

    public void Save(CompanionState state)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var temp = Path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(state, LayoutJson.Options));
        File.Move(temp, Path, overwrite: true);
    }
}

public static class Tokens
{
    /// <summary>256 random bits, base64url, so it can go in a header unescaped.</summary>
    public static string New() => Base64Url(RandomNumberGenerator.GetBytes(32));

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>Compares two hashes in time that doesn't depend on where they differ.</summary>
    public static bool HashesEqual(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(a), Encoding.ASCII.GetBytes(b));

    internal static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
