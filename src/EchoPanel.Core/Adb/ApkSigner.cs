using System.Formats.Asn1;
using System.IO.Compression;

namespace EchoPanel.Core.Adb;

/// <summary>
/// Who signed an APK, in the form Android prints for an installed app (<c>dumpsys package</c>'s
/// <c>signatures:[3d8e88da]</c>): Java's <c>Arrays.hashCode</c> over the signing certificate. Comparing
/// the two tells the companion, before it installs anything, whether the app on a Show came from
/// another build, which a newer build number would otherwise hide.
/// </summary>
public static class ApkSigner
{
    const string SignedData = "1.2.840.113549.1.7.2";
    static readonly Asn1Tag Context0 = new(TagClass.ContextSpecific, 0, isConstructed: true);

    /// <summary>
    /// The hash of the first certificate in the APK's v1 signature block (<c>META-INF/*.RSA</c>, <c>*.DSA</c>
    /// or <c>*.EC</c>), or null when it has none or it can't be read.
    /// </summary>
    public static uint? SignerHash(Stream apk)
    {
        try
        {
            using var zip = new ZipArchive(apk, ZipArchiveMode.Read, leaveOpen: true);
            var block = zip.Entries.FirstOrDefault(e =>
                e.FullName.StartsWith("META-INF/", StringComparison.Ordinal) && e.FullName.Count(c => c == '/') == 1 &&
                (e.Name.EndsWith(".RSA", StringComparison.OrdinalIgnoreCase) || e.Name.EndsWith(".DSA", StringComparison.OrdinalIgnoreCase) ||
                 e.Name.EndsWith(".EC", StringComparison.OrdinalIgnoreCase)));
            if (block is null) return null;
            using var bytes = new MemoryStream();
            using (var entry = block.Open()) entry.CopyTo(bytes);
            return FirstCertificate(bytes.ToArray()) is { } certificate ? JavaHash(certificate) : null;
        }
        catch (Exception e) when (e is InvalidDataException or AsnContentException or IOException) { return null; }
    }

    /// <summary>The first certificate of a PKCS#7 SignedData, as encoded.</summary>
    static byte[]? FirstCertificate(byte[] pkcs7)
    {
        var contentInfo = new AsnReader(pkcs7, AsnEncodingRules.BER).ReadSequence();
        if (contentInfo.ReadObjectIdentifier() != SignedData) return null;
        var signedData = contentInfo.ReadSequence(Context0).ReadSequence();
        signedData.ReadInteger();                 // version
        signedData.ReadSetOf(skipSortOrderValidation: true); // digestAlgorithms
        signedData.ReadSequence();                // encapContentInfo
        if (!signedData.HasData || !signedData.PeekTag().HasSameClassAndValue(Context0)) return null;
        var certificates = signedData.ReadSetOf(skipSortOrderValidation: true, expectedTag: Context0);
        return certificates.HasData ? certificates.ReadEncodedValue().ToArray() : null;
    }

    /// <summary>Java's <c>Arrays.hashCode(byte[])</c>: <c>h = 31·h + b</c> over signed bytes, from 1, wrapping at 32 bits.</summary>
    public static uint JavaHash(ReadOnlySpan<byte> bytes)
    {
        var h = 1;
        foreach (var b in bytes) h = unchecked(31 * h + (sbyte)b);
        return unchecked((uint)h);
    }
}
