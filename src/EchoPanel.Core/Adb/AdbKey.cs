using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

namespace EchoPanel.Core.Adb;

/// <summary>The companion's adb key: how a device sees it, and how it answers a device's challenge.</summary>
public static class AdbKey
{
    /// <summary>
    /// The public key as adb writes it in <c>adbkey.pub</c> (without the name after it): base64 of
    /// Android's mincrypt <c>RSAPublicKey</c> struct, all little-endian: the modulus length in 32-bit
    /// words, n0inv = -1/n mod 2^32, the modulus, rr = (2^(words·32))^2 mod n, and the exponent.
    /// </summary>
    public static string AndroidPublicKey(RSA key)
    {
        var p = key.ExportParameters(false);
        var words = p.Modulus!.Length / 4;
        var n = new BigInteger(p.Modulus, isUnsigned: true, isBigEndian: true);
        var buf = new byte[4 + 4 + words * 8 + 4];

        BinaryPrimitives.WriteUInt32LittleEndian(buf, (uint)words);
        uint n0 = (uint)(n & uint.MaxValue), inverse = 1;
        for (var i = 0; i < 5; i++) inverse = unchecked(inverse * (2 - n0 * inverse)); // Newton: 1/n0 mod 2^32
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(4), unchecked(0u - inverse));
        n.ToByteArray(isUnsigned: true, isBigEndian: false).CopyTo(buf, 8);
        BigInteger.ModPow(2, words * 32 * 2, n).ToByteArray(isUnsigned: true, isBigEndian: false).CopyTo(buf, 8 + words * 4);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(8 + words * 8), (uint)new BigInteger(p.Exponent!, isUnsigned: true, isBigEndian: true));
        return Convert.ToBase64String(buf);
    }

    /// <summary>Answers an AUTH token: PKCS#1 v1.5 over the 20-byte token taken as a SHA-1 digest, as adbd checks it.</summary>
    public static byte[] Sign(RSA key, byte[] token) => key.SignHash(token, HashAlgorithmName.SHA1, RSASignaturePadding.Pkcs1);
}
