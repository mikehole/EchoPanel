using System.Security.Cryptography;

namespace EchoPanel.Core.Updates;

/// <summary>
/// A release's <c>SHA256SUMS.txt</c>, as <c>sha256sum</c> writes it: one <c>&lt;64 hex&gt;  &lt;name&gt;</c>
/// line per file (a <c>*</c> before the name marks binary mode). The companion checks every Show APK it
/// downloads against it before sending it to a Show.
/// </summary>
public sealed class Sha256Sums
{
    readonly Dictionary<string, string> hashes;

    Sha256Sums(Dictionary<string, string> hashes) => this.hashes = hashes;

    public static Sha256Sums Parse(string text)
    {
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length < 66 || line[64] != ' ') continue;
            var hash = line[..64];
            if (!hash.All(Uri.IsHexDigit)) continue;
            var name = line[65..].TrimStart(' ', '*');
            if (name.Length > 0) hashes[name] = hash.ToLowerInvariant();
        }
        return new Sha256Sums(hashes);
    }

    /// <summary>Whether <paramref name="content"/> is the file the sums list as <paramref name="fileName"/>; false for an unlisted name.</summary>
    public bool Verify(string fileName, Stream content) =>
        hashes.TryGetValue(fileName, out var expected) &&
        CryptographicOperations.FixedTimeEquals(Convert.FromHexString(expected), SHA256.HashData(content));
}
