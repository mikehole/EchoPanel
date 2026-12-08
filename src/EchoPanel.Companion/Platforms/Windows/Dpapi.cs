using System.Runtime.InteropServices;
using System.Text;

namespace EchoPanel.Companion.Platforms.Windows;

/// <summary>
/// Windows' data protection (DPAPI, crypt32), so a secret on disk can be read back only by the same
/// Windows user on the same PC. Called directly rather than through a package.
/// </summary>
public static class Dpapi
{
    const int UiForbidden = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    struct Blob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CryptProtectData(ref Blob input, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [DllImport("kernel32.dll")]
    static extern IntPtr LocalFree(IntPtr memory);

    public static string Protect(string secret) =>
        Convert.ToBase64String(Transform(Encoding.UTF8.GetBytes(secret), protect: true));

    /// <summary>The secret, or null if it can't be read here (another user, another PC, or damaged).</summary>
    public static string? Unprotect(string protectedBase64)
    {
        try { return Encoding.UTF8.GetString(Transform(Convert.FromBase64String(protectedBase64), protect: false)); }
        catch (Exception e) when (e is FormatException or System.ComponentModel.Win32Exception) { return null; }
    }

    static byte[] Transform(byte[] data, bool protect)
    {
        var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            var input = new Blob { Size = data.Length, Data = handle.AddrOfPinnedObject() };
            var ok = protect
                ? CryptProtectData(ref input, "EchoPanel Companion", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out var output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out output);
            if (!ok) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                var result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, output.Size);
                return result;
            }
            finally { LocalFree(output.Data); }
        }
        finally { handle.Free(); }
    }
}
