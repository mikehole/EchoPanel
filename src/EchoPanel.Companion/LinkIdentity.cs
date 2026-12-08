using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using EchoPanel.Core.Link;

namespace EchoPanel.Companion;

/// <summary>
/// The companion's certificate for the link, kept beside its other files and protected so only this
/// Windows user on this PC can read the key. Made once: every paired Show has pinned it, so a new
/// one means pairing each Show again.
/// </summary>
public static class LinkIdentity
{
    public static readonly string DefaultPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EchoPanel", "link-certificate.protected");

    /// <summary>The certificate, made now if there isn't one. <paramref name="problem"/> says if the old one couldn't be read.</summary>
    public static X509Certificate2 Load(string path, out string? problem)
    {
        problem = null;
        if (File.Exists(path))
        {
            if (Unprotect(File.ReadAllText(path).Trim()) is { } bytes)
            {
                try { return LinkCertificate.Load(bytes); }
                catch (CryptographicException) { }
            }
            var aside = Path.ChangeExtension(path, ".unreadable");
            File.Move(path, aside, overwrite: true);
            problem = "The link's certificate couldn't be read, so a new one was made. Each Show needs pairing again.";
        }

        var created = LinkCertificate.Create();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, Protect(created));
        File.Move(temp, path, overwrite: true);
        return LinkCertificate.Load(created);
    }

    static string Protect(byte[] pkcs12) =>
#if WINDOWS
        Platforms.Windows.Dpapi.Protect(Convert.ToBase64String(pkcs12));
#else
        Convert.ToBase64String(pkcs12);
#endif

    static byte[]? Unprotect(string stored)
    {
#if WINDOWS
        var text = Platforms.Windows.Dpapi.Unprotect(stored);
#else
        var text = stored;
#endif
        if (text is null) return null;
        try { return Convert.FromBase64String(text); }
        catch (FormatException) { return null; }
    }
}
