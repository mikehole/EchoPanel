namespace EchoPanel.Core.Link;

/// <summary>
/// How the panel and the companion find and talk to each other. The companion announces itself
/// on the LAN over mDNS and serves HTTPS with a certificate of its own; the panel finds it, pairs
/// with it once, learning which certificate is its PC's, and then follows its layout as a
/// server-sent event stream, so a change in the designer reaches the Show at once. Nothing is
/// served over plain HTTP.
/// </summary>
public static class PanelLink
{
    /// <summary>The mDNS service type. Its TXT record carries <see cref="IdKey"/> and <see cref="NameKey"/>.</summary>
    public const string ServiceType = "_echopanel._tcp";
    public const string IdKey = "id";
    public const string NameKey = "name";

    /// <summary>Fixed rather than chosen at random, so a firewall rule for it stays valid.</summary>
    public const int Port = 8790;

    /// <summary>A debug build of the companion's, so it can run beside an installed one (and the emulator's panel pairs with it).</summary>
    public const int DebugPort = Port + 1;

    /// <summary>
    /// POST a <see cref="PairRequest"/> to start, which answers with the companion's commitment; POST a
    /// <see cref="PairNonce"/> to /pair/{requestId}/<see cref="NonceSegment"/>, which answers with the
    /// companion's number, so both sides can work out the <see cref="PairingCode"/>; then GET
    /// /pair/{requestId} to learn the outcome.
    /// </summary>
    public const string PairPath = "/pair";

    public const string NonceSegment = "nonce";

    /// <summary>The layout stream; needs the token from pairing as a bearer token.</summary>
    public const string EventsPath = "/events";

    public const string LayoutEvent = "layout";

    /// <summary>The panel's own <see cref="PanelSettings"/>; sent before the layout on connect and again on each change.
    /// A panel built before settings existed ignores it, as it ignores any event it doesn't know.</summary>
    public const string SettingsEvent = "settings";

    /// <summary>
    /// How the panel reaches Home Assistant itself (<see cref="HomeAssistantAccess"/>), or JSON null when
    /// it shouldn't: sent after the settings on connect and again on each change. Only ever sent over
    /// the TLS link to a panel paired over it.
    /// </summary>
    public const string HomeAssistantEvent = "homeassistant";

    /// <summary>
    /// POST a <see cref="RunRequest"/> with the pairing token as a bearer token to have the companion carry out
    /// a tile that <see cref="TileDefinition.RunsOnPc"/>. The panel names only the widget or action it uses:
    /// what that means (which Zoom button, which meeting link) stays on the PC.
    /// </summary>
    public const string RunPath = "/run";

    /// <summary>
    /// What things on the PC are doing now, as a JSON object of <see cref="PcReading"/> keyed by the id of the
    /// widget or action each is for: sent on connect, after the layout, and again on each change.
    /// </summary>
    public const string PcEvent = "pc";

    /// <summary>
    /// This panel's EchoMuse credentials (<see cref="EchoMuse.EchoMuseAccess"/>), or JSON null when it isn't to
    /// be an EchoMuse device: sent after Home Assistant's on connect and again on each change. Only over the
    /// TLS link, and only to the panel they were made for. A panel from before EchoMuse ignores it.
    /// </summary>
    public const string EchoMuseEvent = "echomuse";

    /// <summary>
    /// POST a <see cref="TypeRequest"/> with the pairing token as a bearer token to have the companion type
    /// the text on the PC, into whatever has the focus: what the panel heard when dictating.
    /// </summary>
    public const string TypePath = "/type";

    /// <summary>The longest text a <see cref="TypeRequest"/> may carry.</summary>
    public const int MaxTypeLength = 2000;

    /// <summary>How often an idle stream carries a comment, so either end can tell a dead link.</summary>
    public static readonly TimeSpan Ping = TimeSpan.FromSeconds(15);

    /// <summary>How long a pairing request waits to be approved on the PC.</summary>
    public static readonly TimeSpan PairingLifetime = TimeSpan.FromMinutes(3);
}

/// <summary>
/// What a panel needs to talk to Home Assistant directly: its address as the companion uses it, the
/// LAN address to dial when that name doesn't resolve to it on the LAN (a router that won't loop back
/// to its own public name), and a long-lived token made for this panel alone, deleted when it is forgotten.
/// </summary>
public sealed record HomeAssistantAccess
{
    public required Uri Url { get; init; }
    public string? LanAddress { get; init; }
    public required string Token { get; init; }
}

/// <summary>The panel asking the companion to carry out what a tile uses.</summary>
public sealed record RunRequest
{
    public required string Uses { get; init; }
}

/// <summary>The panel asking the companion to type what was said.</summary>
public sealed record TypeRequest
{
    public required string Text { get; init; }

    /// <summary>Press Enter after it, to send a message or run a search. A companion from before this ignores it.</summary>
    public bool Enter { get; init; }
}

/// <summary>
/// How a widget or action that runs on the PC looks now. <see cref="Available"/> false means it can't do
/// anything at the moment (no meeting, Zoom not running), and <see cref="Text"/> says why.
/// </summary>
public sealed record PcReading
{
    public bool On { get; init; }
    public string? Text { get; init; }
    public bool Available { get; init; } = true;

    /// <summary>When set, the question the panel asks before running it, such as "Leave Stand-up?".</summary>
    public string? Confirm { get; init; }
}

/// <summary>The panel asking to pair. <see cref="PanelId"/> is the panel's own, kept across restarts.</summary>
public sealed record PairRequest
{
    public required string PanelId { get; init; }
    public required string Name { get; init; }
}

/// <summary>The panel's random number for the pairing code, sent once the companion has committed to its own.</summary>
public sealed record PairNonce
{
    public required string Nonce { get; init; }
}

public enum PairStatus { Pending, Approved, Refused, Expired }

/// <summary>
/// The companion's answer. Starting, it carries its <see cref="Commitment"/>; given the panel's number,
/// it carries its own <see cref="Nonce"/>; once approved it carries the token, handed over once only.
/// </summary>
public sealed record PairResponse
{
    public required string RequestId { get; init; }
    public PairStatus Status { get; init; }
    public string? Commitment { get; init; }
    public string? Nonce { get; init; }
    public string? Token { get; init; }
    public string? CompanionId { get; init; }
    public string? CompanionName { get; init; }
}
