using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace EchoPanel.Core.Link;

/// <summary>
/// The companion's own certificate, which the link's TLS uses. Nobody vouches for it: a Show learns
/// which one is its PC's when it pairs (see <see cref="PairingCode"/>) and accepts no other after that.
/// </summary>
public static class LinkCertificate
{
    /// <summary>The name in the certificate. Nothing checks it: Shows go by the fingerprint.</summary>
    public const string SubjectName = "echopanel-companion";

    /// <summary>
    /// A new ECDSA P-256 certificate, signed by itself, as PKCS#12 bytes with no password: keep them
    /// protected. Backdated a day, for a Show whose clock is a little behind, and valid for 30 years,
    /// since expiring would break every pairing at once.
    /// </summary>
    public static byte[] Create()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={SubjectName}", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(SubjectName);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false)); // server auth
        var now = DateTimeOffset.UtcNow;
        using var certificate = request.CreateSelfSigned(now.AddDays(-1), now.AddYears(30));
        return certificate.Export(X509ContentType.Pkcs12);
    }

    /// <summary>
    /// The certificate with its key, from <see cref="Create"/>'s bytes. Loaded as a key Windows keeps
    /// rather than an ephemeral one, which Windows' TLS can't use for a server.
    /// </summary>
    public static X509Certificate2 Load(byte[] pkcs12) =>
        X509CertificateLoader.LoadPkcs12(pkcs12, null, X509KeyStorageFlags.DefaultKeySet);

    /// <summary>SHA-256 of the whole certificate, in hex: what a Show pins.</summary>
    public static string Fingerprint(X509Certificate certificate) =>
        Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData()));
}

/// <summary>Certificate checks for the Show's side of the link, where no authority vouches for the PC.</summary>
public static class LinkTls
{
    /// <summary>
    /// A handler for pairing: it accepts the certificate the PC first shows, so its fingerprint can be
    /// checked against the pairing code, and refuses any other for as long as it is used.
    /// </summary>
    public static SocketsHttpHandler Pairing(out FingerprintSeen seen)
    {
        var watch = seen = new FingerprintSeen();
        return Handler((_, certificate, _, _) => certificate is not null && watch.Accept(LinkCertificate.Fingerprint(certificate)));
    }

    /// <summary>A handler that accepts only the certificate with the fingerprint given now (the one paired with).</summary>
    public static SocketsHttpHandler Pinned(Func<string?> fingerprint) =>
        Handler((_, certificate, _, _) => certificate is not null && fingerprint() is { } pinned &&
                                          string.Equals(LinkCertificate.Fingerprint(certificate), pinned, StringComparison.OrdinalIgnoreCase));

    static SocketsHttpHandler Handler(RemoteCertificateValidationCallback check) => new()
    {
        ConnectTimeout = TimeSpan.FromSeconds(5),
        SslOptions = new SslClientAuthenticationOptions { RemoteCertificateValidationCallback = check },
    };
}

/// <summary>The fingerprint of the first certificate a pairing handler saw; a different one later is refused.</summary>
public sealed class FingerprintSeen
{
    readonly Lock gate = new();

    public string? Fingerprint { get; private set; }

    internal bool Accept(string fingerprint)
    {
        lock (gate)
        {
            Fingerprint ??= fingerprint;
            return Fingerprint == fingerprint;
        }
    }
}
