using System.Security.Cryptography;

namespace EchoPanel.Companion;

/// <summary>
/// The companion's own adb key, which a Show is asked to allow once ("Always allow from this computer").
/// Kept in <c>adb-key.protected</c> in the companion's folder, readable only by this Windows user on this
/// PC (DPAPI). Separate from Google's adb tool's key, so neither needs the other.
/// </summary>
public static class AdbKeyStore
{
    static string Path => CompanionFiles.File("adb-key.protected");

    public static RSA LoadOrCreate()
    {
        var key = RSA.Create();
#if WINDOWS
        try
        {
            if (File.Exists(Path) && Platforms.Windows.Dpapi.Unprotect(File.ReadAllText(Path)) is { } pem)
            {
                key.ImportFromPem(pem);
                return key;
            }
        }
        catch (Exception e) when (e is IOException or CryptographicException or ArgumentException) { }

        key.Dispose();
        key = RSA.Create(2048);
        Directory.CreateDirectory(CompanionFiles.Folder);
        File.WriteAllText(Path, Platforms.Windows.Dpapi.Protect(key.ExportPkcs8PrivateKeyPem()));
#endif
        return key;
    }

    /// <summary>The name a Show shows beside the key when asked to allow it.</summary>
    public static string Name => $"EchoPanel Companion@{Environment.MachineName}";
}
