using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace EchoPanel.Core.Link;

/// <summary>
/// The six digits both screens show while pairing, worked out from the companion's certificate and a
/// random number from each side, so they match only if the Show is talking to the PC itself. Something
/// in between has its own certificate, so on one side the digits come out different.
///
/// The companion commits to its number before it sees the Show's and reveals it only after, so
/// whoever is in between has to choose its numbers blind: one try at matching six digits, a one in a
/// million chance, per request a person approves.
/// </summary>
public static class PairingCode
{
    const string Prefix = "echopanel-pair-v1";

    /// <summary>256 random bits, as text for JSON.</summary>
    public static string NewNonce() => Tokens.New();

    /// <summary>What the companion sends first, binding it to its number without giving it away.</summary>
    public static string Commit(string fingerprint, string companionNonce) =>
        Convert.ToHexString(Hash("commit", fingerprint.ToUpperInvariant(), companionNonce));

    /// <summary>Whether the companion's revealed number is the one it committed to, for this certificate.</summary>
    public static bool Matches(string? commitment, string fingerprint, string companionNonce) =>
        commitment is not null &&
        Tokens.HashesEqual(commitment.ToUpperInvariant(), Commit(fingerprint, companionNonce));

    public static string Code(string fingerprint, string companionNonce, string panelNonce)
    {
        var hash = Hash("code", fingerprint.ToUpperInvariant(), companionNonce, panelNonce);
        return (BinaryPrimitives.ReadUInt32BigEndian(hash) % 1_000_000).ToString("D6");
    }

    static byte[] Hash(string purpose, params string[] parts) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', [Prefix, purpose, .. parts])));
}
