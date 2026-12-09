using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace EchoPanel.Core.EchoMuse;

/// <summary>
/// How a Show trusts the controller: only a certificate the controller's own CA signed, naming
/// <see cref="EchoMuseProtocol.ServerName"/>, whatever address it was reached at. The controller's CA
/// comes with the Show's credentials, and nothing else (no system CA) is trusted for this link.
/// </summary>
public static class EchoMuseTls
{
    /// <summary>A handler for the controller's sockets, trusting only <paramref name="caPem"/>.</summary>
    public static SocketsHttpHandler Handler(string caPem)
    {
        var ca = X509Certificate2.CreateFromPem(caPem);
        return new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(10),
            SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, certificate, _, errors) =>
                    certificate is not null && Trusted(new X509Certificate2(certificate), ca, errors),
            },
        };
    }

    /// <summary>
    /// Whether <paramref name="leaf"/> is the controller's: chains to <paramref name="ca"/> alone and names
    /// the controller. A name mismatch from the platform is expected (the Show dials an address, not the
    /// name) and is checked here instead; any other platform complaint is re-judged against the CA.
    /// </summary>
    public static bool Trusted(X509Certificate2 leaf, X509Certificate2 ca, SslPolicyErrors errors = SslPolicyErrors.None)
    {
        if (errors.HasFlag(SslPolicyErrors.RemoteCertificateNotAvailable)) return false;
        if (!NamesController(leaf)) return false;
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(ca);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        return chain.Build(leaf);
    }

    static bool NamesController(X509Certificate2 leaf)
    {
        foreach (var extension in leaf.Extensions)
        {
            if (extension.Oid?.Value != "2.5.29.17") continue;
            var names = extension as X509SubjectAlternativeNameExtension ?? new X509SubjectAlternativeNameExtension(extension.RawData);
            if (names.EnumerateDnsNames().Any(n => string.Equals(n, EchoMuseProtocol.ServerName, StringComparison.OrdinalIgnoreCase)))
                return true;
        }
        return false;
    }
}
