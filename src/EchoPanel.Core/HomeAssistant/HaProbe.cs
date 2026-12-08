using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace EchoPanel.Core.HomeAssistant;

/// <summary>
/// Works out the address Home Assistant actually answers at, from a host and port that may have come
/// with no scheme, as discovery's do when Home Assistant has no URLs configured: HTTPS first, then,
/// if its certificate is for another name, that name, then plain HTTP.
/// </summary>
public static class HaProbe
{
    static readonly TimeSpan Wait = TimeSpan.FromSeconds(4);

    /// <summary>The address that answers, or null if none does.</summary>
    public static async Task<Uri?> FindAsync(string host, int port, CancellationToken ct = default)
    {
        string[]? certificateNames = null;
        using var handler = new SocketsHttpHandler
        {
            ConnectTimeout = Wait,
            SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, certificate, _, errors) =>
                {
                    if (errors == SslPolicyErrors.RemoteCertificateNameMismatch && certificate is not null)
                        certificateNames = DnsNames(new X509Certificate2(certificate));
                    return errors == SslPolicyErrors.None;
                },
            },
        };
        using var http = new HttpClient(handler) { Timeout = Wait };

        var https = new UriBuilder(Uri.UriSchemeHttps, host, port).Uri;
        if (await Answers(http, https, ct)) return https;
        foreach (var name in certificateNames ?? [])
        {
            var named = new UriBuilder(Uri.UriSchemeHttps, name, port).Uri;
            if (await Answers(http, named, ct)) return named;
        }
        var plain = new UriBuilder(Uri.UriSchemeHttp, host, port).Uri;
        return await Answers(http, plain, ct) ? plain : null;
    }

    /// <summary>Any HTTP answer from /api/ counts, 401 included: that is Home Assistant asking for a sign-in.</summary>
    static async Task<bool> Answers(HttpClient http, Uri address, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync(new Uri(address, "api/"), HttpCompletionOption.ResponseHeadersRead, ct);
            return true;
        }
        catch (HttpRequestException) { return false; }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return false; }
    }

    /// <summary>The certificate's DNS names, wildcards left out since there is no host to put in their place.</summary>
    public static string[] DnsNames(X509Certificate2 certificate)
    {
        var names = new List<string>();
        foreach (var extension in certificate.Extensions)
        {
            if (extension is not X509SubjectAlternativeNameExtension san) continue;
            names.AddRange(san.EnumerateDnsNames());
        }
        if (names.Count == 0 && certificate.GetNameInfo(X509NameType.DnsName, forIssuer: false) is { Length: > 0 } cn)
            names.Add(cn);
        return names.Where(n => !n.Contains('*') && Uri.CheckHostName(n) == UriHostNameType.Dns)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
