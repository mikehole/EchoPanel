using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace EchoPanel.Core.EchoMuse;

/// <summary>
/// What a Show needs to be an EchoMuse device: the controller's own CA and the link token it minted for
/// this Show, the device id they were minted for, and where the controller's device link is. The
/// companion fetches these from the controller and sends them over the secure link; the Show keeps them.
/// </summary>
public sealed record EchoMuseAccess
{
    public required string DeviceId { get; init; }
    public required string CaPem { get; init; }
    public required string Token { get; init; }

    /// <summary>The controller's address for devices, as it reports it (an IP on the LAN).</summary>
    public required string Host { get; init; }

    /// <summary>Its TLS device port: wss is the only way in.</summary>
    public required int TlsPort { get; init; }

    /// <summary>The device id for a panel: its own id, which stays the same across restarts, under a prefix of ours.</summary>
    public static string DeviceIdFor(string panelId) => "echopanel-" + panelId;
}

/// <summary>
/// The EchoMuse device protocol as far as a button-only satellite needs it
/// (<c>docs/device-controller-interface.md</c> and <c>docs/listening.md</c> in the EchoMuse repository).
/// Pure functions: building what the Show sends and reading what the controller sends.
/// </summary>
public static class EchoMuseProtocol
{
    /// <summary>The DNS name in the controller's certificate, whatever address it is reached at.</summary>
    public const string ServerName = "echomuse-controller";

    /// <summary>The header every plane carries the link token in.</summary>
    public const string TokenHeader = "X-EM-Token";

    public const string ControlPath = "/control";
    public const string DataPath = "/data";

    /// <summary>
    /// What the Show says it can do. Not <c>leds</c>, <c>pairing</c>, <c>audio_mix</c> or the rest: it has
    /// none of them. <c>oww_trigger</c> is the one stretch: the Show cannot score a wake word, but without
    /// it the controller turns "On this Echo" into shadow mode and expects a continuous microphone stream to
    /// score. With it and <c>oww_local_only</c>, and <see cref="ListenState"/> reporting degraded, the
    /// controller treats the Show as button only, which is the truth. Set to "On the controller" in the
    /// dashboard, the controller listens for the wake word itself whatever the Show announces, and the Show
    /// streams (<see cref="ListenState"/> reporting stream).
    /// </summary>
    public static readonly IReadOnlyList<string> Capabilities = ["mic", "speaker", "buttons", "oww_trigger", "oww_local_only"];

    /// <summary>Mic audio: mono 16-bit little-endian at 16 kHz, 80 ms a frame (the speech gate scores 640-sample pieces).</summary>
    public const int MicRate = 16000;
    public const int MicFrameSamples = 1280;

    /// <summary>Reply audio: mono 16-bit little-endian at 48 kHz.</summary>
    public const int SpeakerRate = 48000;

    /// <summary>The Dot's action button, released: the controller decides whether it starts a turn or ends one.</summary>
    public const int ActionClick = 138;

    // /data frame types, namespaced by direction.
    public const byte Mic = 0x01;
    public const byte Speaker = 0x02;
    public const byte SpeakerEnd = 0x03;
    /// <summary>Sentinel payload of a one-byte mic frame: speech was heard, then it ended.</summary>
    public const byte SpeechEnded = 0x04;
    /// <summary>Sentinel payload of a one-byte mic frame: no speech came before the timeout.</summary>
    public const byte NoSpeech = 0x05;

    public const string DegradedReason = "no wake word on this device — button only";

    public static string Register(string deviceId, string version) => Json(new JsonObject
    {
        ["type"] = "register",
        ["device_id"] = deviceId,
        ["version"] = version,
        ["capabilities"] = new JsonArray([.. Capabilities.Select(c => (JsonNode)c)]),
        // No base_os: "unknown" would be stored and turn off emOS controls for the fleet; "emos" would start shell probes.
        ["board"] = "checkers",
    });

    public static string Identify(string deviceId) => Json(new JsonObject { ["type"] = "identify", ["device_id"] = deviceId });

    public static string Button() => Json(new JsonObject { ["type"] = "button", ["clickType"] = ActionClick, ["down"] = false });

    /// <summary>
    /// What the Show does with its microphone between turns: streams it, while the controller listens for the
    /// wake word (<see cref="Config.OwwOnDevice"/> off); otherwise nothing, button only.
    /// </summary>
    public static string ListenState(bool streaming = false) => streaming
        ? Json(new JsonObject { ["type"] = "listen_state", ["state"] = "stream" })
        : Json(new JsonObject { ["type"] = "listen_state", ["state"] = "degraded", ["reason"] = DegradedReason });

    /// <summary>
    /// Whether the controller listens for the wake word, from <c>owwOnDevice</c>: only "on" leaves it to the
    /// device (which for a Show is no wake word at all). Anything else, unknown values included, is the
    /// controller's, as the controller reads it (<c>em_shadow.normalise_mode</c>).
    /// </summary>
    public static bool ControllerListens(string owwOnDevice) => !owwOnDevice.Trim().Equals("on", StringComparison.OrdinalIgnoreCase);

    /// <summary>The Show's mute, the device's own as on a Dot: the controller stops expecting audio and ends a turn.</summary>
    public static string MuteState(bool muted) => Json(new JsonObject { ["type"] = "mute_state", ["muted"] = muted });

    public static string PlaybackStats(int periods, int underruns) =>
        Json(new JsonObject { ["type"] = "playback_stats", ["periods"] = periods, ["underruns"] = underruns });

    public static string Pong(long id, long monoMs) => Json(new JsonObject { ["type"] = "pong", ["id"] = id, ["mono"] = monoMs });

    /// <summary>A mic frame: <c>[0x01][seq u16 BE][PCM]</c>.</summary>
    public static byte[] MicFrame(ushort seq, ReadOnlySpan<short> pcm)
    {
        var frame = new byte[3 + pcm.Length * 2];
        frame[0] = Mic;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(1), seq);
        for (var i = 0; i < pcm.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(frame.AsSpan(3 + i * 2), pcm[i]);
        return frame;
    }

    /// <summary>An end-of-turn sentinel: a mic frame whose payload is the single byte <see cref="SpeechEnded"/> or <see cref="NoSpeech"/>.</summary>
    public static byte[] Sentinel(ushort seq, byte which)
    {
        var frame = new byte[4];
        frame[0] = Mic;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(1), seq);
        frame[3] = which;
        return frame;
    }

    /// <summary>Reads one control message from the controller; anything this Show doesn't act on is <see cref="Ignored"/>.</summary>
    public static ControllerMessage Read(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var m = doc.RootElement;
            if (m.ValueKind != JsonValueKind.Object) return new Ignored("");
            var type = Str(m, "type") ?? "";
            return type switch
            {
                "ack" => new Acked(m.TryGetProperty("features", out var f) && f.ValueKind == JsonValueKind.Array
                    ? [.. f.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!)]
                    : []),
                "refused" => new Refused(),
                "pending" => new Pending(m.TryGetProperty("pairing", out var p) && p.ValueKind == JsonValueKind.True),
                "mic_start" => new MicStart(m.TryGetProperty("lock_mic", out var l) && l.ValueKind == JsonValueKind.True),
                "mic_stop" => new MicStop(),
                "speaker_flush" => new SpeakerFlush(),
                "volume_set" when m.TryGetProperty("level", out var v) && v.TryGetInt32(out var level) => new VolumeSet(Math.Clamp(level, 0, 127)),
                "config" => new Config(
                    m.TryGetProperty("micGainDb", out var g) && g.TryGetDouble(out var db) ? db : null,
                    Str(m, "owwOnDevice") is { Length: > 0 } who ? who : null),
                "leds" when m.TryGetProperty("leds", out var leds) && leds.ValueKind == JsonValueKind.Array => new Ring(
                    m.TryGetProperty("listening", out var listening) && listening.ValueKind == JsonValueKind.True ? RingShows.Listening
                    : leds.EnumerateArray().Any(Lit) ? RingShows.Busy
                    : RingShows.Off),
                "ping" when m.TryGetProperty("id", out var id) && id.TryGetInt64(out var n) => new Ping(n),
                _ => new Ignored(type),
            };
        }
        catch (JsonException) { return new Ignored(""); }
    }

    /// <summary>
    /// The playback gain for <c>volume_set</c>'s level: 0.5 dB a step below unity at 127; 0 is silent.
    /// </summary>
    public static float GainFor(int level) => level <= 0 ? 0f : (float)Math.Pow(10, (level - 127) * 0.5 / 20);

    static bool Lit(JsonElement led) =>
        led.ValueKind == JsonValueKind.Object && (On(led, "r") || On(led, "g") || On(led, "b"));

    static bool On(JsonElement led, string colour) => led.TryGetProperty(colour, out var v) && v.TryGetInt32(out var n) && n > 0;

    static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static string Json(JsonObject o) => o.ToJsonString();
}

/// <summary>A control message from the controller, as far as this Show acts on it.</summary>
public abstract record ControllerMessage;
/// <summary>Registration accepted; <see cref="Features"/> is the controller's own capability list.</summary>
public sealed record Acked(IReadOnlyList<string> Features) : ControllerMessage;
/// <summary>Not admitted: the token is wrong, or one it has seen stopped being presented.</summary>
public sealed record Refused : ControllerMessage;
/// <summary>Not admitted yet: waiting for someone to approve this Show in the dashboard.</summary>
public sealed record Pending(bool Pairing) : ControllerMessage;
/// <summary><see cref="LockMic"/> true opens the microphone for one bounded turn; false means "listen locally", which for this Show is nothing.</summary>
public sealed record MicStart(bool LockMic) : ControllerMessage;
public sealed record MicStop : ControllerMessage;
/// <summary>Drop the reply buffered so far, and what follows until its end.</summary>
public sealed record SpeakerFlush : ControllerMessage;
public sealed record VolumeSet(int Level) : ControllerMessage;
/// <summary>
/// A config push; only the microphone gain and who listens for the wake word (<c>owwOnDevice</c>: "on",
/// "off", "shadow") matter here. Null: not in this push, so as before.
/// </summary>
public sealed record Config(double? MicGainDb, string? OwwOnDevice = null) : ControllerMessage;
/// <summary>
/// A frame of the controller's light ring (<c>leds</c>), which it paints for every turn, button or wake word:
/// listening at the start, a spinner while thinking and replying, off when it's over. The Show has no ring,
/// but while the controller listens for the wake word the ring is how it says a turn has started and ended.
/// </summary>
public sealed record Ring(RingShows Shows) : ControllerMessage;
public enum RingShows { Listening, Busy, Off }
public sealed record Ping(long Id) : ControllerMessage;
public sealed record Ignored(string Type) : ControllerMessage;
