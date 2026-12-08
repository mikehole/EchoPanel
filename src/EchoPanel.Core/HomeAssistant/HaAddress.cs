namespace EchoPanel.Core.HomeAssistant;

/// <summary>Home Assistant's address as a person types it, made into the base URL the API hangs off.</summary>
public static class HaAddress
{
    public const int DefaultPort = 8123;

    /// <summary>
    /// "homeassistant.local", "192.168.1.5:8123", "https://ha.example.com" and the like. With no
    /// scheme and no port it is Home Assistant's own http on 8123; a scheme given without a port keeps
    /// that scheme's port, for an instance behind a proxy. Paths and queries are dropped.
    /// </summary>
    public static bool TryParse(string? input, out Uri? address, out string? problem)
    {
        address = null;
        problem = null;
        var text = (input ?? "").Trim();
        if (text.Length == 0) { problem = "Type Home Assistant's address."; return false; }

        var hasScheme = text.Contains("://", StringComparison.Ordinal);
        if (!Uri.TryCreate(hasScheme ? text : "http://" + text, UriKind.Absolute, out var uri) || uri.Host.Length == 0)
        {
            problem = $"“{text}” isn't an address.";
            return false;
        }
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            problem = "Home Assistant's address starts with http:// or https://.";
            return false;
        }
        if (uri.UserInfo.Length > 0)
        {
            problem = "Leave the user name and password out of the address; signing in asks for them.";
            return false;
        }

        var port = uri.Port;
        if (!hasScheme && uri.IsDefaultPort && !HasExplicitPort(text)) port = DefaultPort;
        address = new UriBuilder(uri.Scheme, uri.Host, port, "/").Uri;
        return true;
    }

    /// <summary>Whether the authority of a scheme-less address names a port, as in "host:80" or "[::1]:80".</summary>
    static bool HasExplicitPort(string text)
    {
        var authority = text.Split('/', '?', '#')[0];
        var close = authority.LastIndexOf(']');
        var colon = authority.LastIndexOf(':');
        return colon > close;
    }
}
