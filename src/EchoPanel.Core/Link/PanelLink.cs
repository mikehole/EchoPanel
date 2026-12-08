namespace EchoPanel.Core.Link;

/// <summary>
/// How the panel and the companion find and talk to each other. The companion announces itself
/// on the LAN over mDNS and serves HTTP; the panel finds it, pairs with it once, and then follows
/// its layout as a server-sent event stream, so a change in the designer reaches the Show at once.
/// </summary>
public static class PanelLink
{
    /// <summary>The mDNS service type. Its TXT record carries <see cref="IdKey"/> and <see cref="NameKey"/>.</summary>
    public const string ServiceType = "_echopanel._tcp";
    public const string IdKey = "id";
    public const string NameKey = "name";

    /// <summary>Fixed rather than chosen at random, so a firewall rule for it stays valid.</summary>
    public const int Port = 8790;

    /// <summary>POST a <see cref="PairRequest"/> to start; GET /pair/{requestId} to learn the outcome.</summary>
    public const string PairPath = "/pair";

    /// <summary>The layout stream; needs the token from pairing as a bearer token.</summary>
    public const string EventsPath = "/events";

    public const string LayoutEvent = "layout";

    /// <summary>The panel's own <see cref="PanelSettings"/>; sent before the layout on connect and again on each change.
    /// A panel built before settings existed ignores it, as it ignores any event it doesn't know.</summary>
    public const string SettingsEvent = "settings";

    /// <summary>How often an idle stream carries a comment, so either end can tell a dead link.</summary>
    public static readonly TimeSpan Ping = TimeSpan.FromSeconds(15);

    /// <summary>How long a pairing request waits to be approved on the PC.</summary>
    public static readonly TimeSpan PairingLifetime = TimeSpan.FromMinutes(3);
}

/// <summary>The panel asking to pair. <see cref="PanelId"/> is the panel's own, kept across restarts.</summary>
public sealed record PairRequest
{
    public required string PanelId { get; init; }
    public required string Name { get; init; }
}

public enum PairStatus { Pending, Approved, Refused, Expired }

/// <summary>
/// The companion's answer. While pending it carries the code both screens show; once approved it
/// carries the token, handed over once only.
/// </summary>
public sealed record PairResponse
{
    public required string RequestId { get; init; }
    public PairStatus Status { get; init; }
    public string? Code { get; init; }
    public string? Token { get; init; }
    public string? CompanionId { get; init; }
    public string? CompanionName { get; init; }
}
