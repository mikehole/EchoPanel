using System.Text.Json;
using System.Text.Json.Nodes;

namespace EchoPanel.Core.Prompts;

/// <summary>
/// How a prompt tile's answer gets back to the Show. The Show sends the prompt to the OpenClaw agent
/// with an instruction to call the Home Assistant script <see cref="Service"/>, naming the Show and the
/// tile; the script fires <see cref="EventType"/> with them and the answer, and the Show, subscribed to
/// it, keeps the replies meant for it. Nobody waits on the agent, so a job can take as long as it takes.
/// </summary>
public static class PromptReply
{
    public const string ScriptId = "echopanel_reply";
    public const string Service = "script." + ScriptId;
    public const string EventType = "echopanel_reply";

    /// <summary>
    /// The prompt as typed, then how to answer, for this Show's tile: the reply script, which puts the
    /// answer on the screen, then an announcement of the same text on the Show's voice assistant, which
    /// says it out loud. The Show is named by <paramref name="panelName"/>, as its owner named it.
    /// </summary>
    public static string Message(string prompt, string panelId, string tileId, string panelName) =>
        $"{prompt}\n\nWhen you have finished, send your result to the panel by calling the Home Assistant script {Service} "
        + $"with panel \"{panelId}\", tile \"{tileId}\" and message set to your result, written to be read on a small screen. "
        + $"Then send the same text to the Echo Show called \"{panelName}\" as an announcement, by calling assist_satellite.announce "
        + "on its voice assistant in Home Assistant. Do not reply any other way.";

    /// <summary>
    /// Subscribes to <see cref="EventType"/>; false if Home Assistant refused. It lets only administrators
    /// subscribe to event types outside its allowlist, so a Show signed in as anyone else can't hear the
    /// agent's answers: its prompts can't work, but nothing else on it should stop working.
    /// </summary>
    public static async Task<bool> Subscribe(HomeAssistant.HaSocket socket, CancellationToken ct = default)
    {
        try
        {
            await socket.Subscribe(EventType, ct);
            return true;
        }
        catch (HomeAssistant.HaException e) when (!e.SignInAgain && e.Message != HomeAssistant.HaSocket.NoAnswer) { return false; }
    }

    /// <summary>The script, as Home Assistant's script config API takes it: one step that fires the reply event.</summary>
    public static JsonObject ScriptConfig() => new()
    {
        ["alias"] = "EchoPanel reply",
        ["description"] = "The OpenClaw agent calls this to answer a prompt tile on an EchoPanel Show. Made by EchoPanel Companion.",
        ["mode"] = "parallel",
        ["max"] = 20,
        ["fields"] = new JsonObject
        {
            ["panel"] = Field("Panel", "The id of the Show that sent the prompt.", multiline: false),
            ["tile"] = Field("Tile", "The id of the tile that sent the prompt.", multiline: false),
            ["message"] = Field("Message", "The answer, to be read on the Show.", multiline: true),
        },
        ["sequence"] = new JsonArray
        {
            new JsonObject
            {
                ["event"] = EventType,
                ["event_data"] = new JsonObject { ["panel"] = "{{ panel }}", ["tile"] = "{{ tile }}", ["message"] = "{{ message }}" },
            },
        },
    };

    static JsonObject Field(string name, string description, bool multiline) => new()
    {
        ["name"] = name,
        ["description"] = description,
        ["required"] = true,
        ["selector"] = new JsonObject { ["text"] = multiline ? new JsonObject { ["multiline"] = true } : new JsonObject() },
    };

    /// <summary>
    /// The answer in a websocket event, when it is a reply meant for <paramref name="panelId"/>; null for
    /// anything else. Home Assistant renders the script's templates, so a message that looks like a number
    /// arrives as one: any scalar is read as text.
    /// </summary>
    public static PromptAnswer? Read(JsonElement eventMessage, string panelId)
    {
        if (eventMessage.ValueKind != JsonValueKind.Object || Text(eventMessage, "event_type") != EventType) return null;
        if (!eventMessage.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object) return null;
        if (!string.Equals(Text(data, "panel"), panelId, StringComparison.Ordinal)) return null;
        if (Text(data, "tile") is not { Length: > 0 } tile) return null;
        return Shown(data) is { Length: > 0 } message && !string.IsNullOrWhiteSpace(message) ? new PromptAnswer(tile, message) : null;
    }

    /// <summary>
    /// The answer as text. Home Assistant reads a rendered template back as a Python literal, so an answer
    /// shaped like a list or a dict arrives as JSON: a list shows one item a line, an object as it came.
    /// </summary>
    static string? Shown(JsonElement data) =>
        !data.TryGetProperty("message", out var v) ? null : v.ValueKind switch
        {
            JsonValueKind.Array => string.Join('\n', v.EnumerateArray().Select(i => i.ValueKind == JsonValueKind.String ? i.GetString() : i.GetRawText())),
            JsonValueKind.Object => v.GetRawText(),
            _ => Text(data, "message"),
        };

    static string? Text(JsonElement o, string name) =>
        !o.TryGetProperty(name, out var v) ? null : v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => v.GetRawText(),
            _ => null,
        };
}

/// <summary>The agent's answer to the prompt a tile sent.</summary>
public sealed record PromptAnswer(string TileId, string Message);

/// <summary>Which conversation agent is the OpenClaw one.</summary>
public static class PromptAgent
{
    /// <summary>The id the OpenClaw integration's agent has unless it was renamed.</summary>
    public const string Fallback = "conversation.openclaw";

    /// <summary>
    /// The OpenClaw integration's conversation entity in a <c>config/entity_registry/list</c> result:
    /// the first enabled one, or <see cref="Fallback"/>.
    /// </summary>
    public static string Find(JsonElement registryList)
    {
        if (registryList.ValueKind != JsonValueKind.Array) return Fallback;
        foreach (var entry in registryList.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object) continue;
            if (!entry.TryGetProperty("platform", out var platform) || platform.ValueKind != JsonValueKind.String || platform.GetString() != "openclaw") continue;
            if (!entry.TryGetProperty("entity_id", out var id) || id.ValueKind != JsonValueKind.String) continue;
            if (entry.TryGetProperty("disabled_by", out var disabled) && disabled.ValueKind != JsonValueKind.Null) continue;
            if (id.GetString() is { } entityId && entityId.StartsWith("conversation.", StringComparison.Ordinal)) return entityId;
        }
        return Fallback;
    }
}
