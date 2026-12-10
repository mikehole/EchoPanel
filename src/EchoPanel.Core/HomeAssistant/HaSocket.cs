using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace EchoPanel.Core.HomeAssistant;

/// <summary>
/// Home Assistant's websocket API (developers.home-assistant.io, "WebSocket API"): one connection,
/// authenticated once, carrying numbered commands and their results, and the events of any
/// subscription. The companion uses it to make and delete the Shows' tokens, which REST can't; a
/// Show uses it to follow its tiles' states and to run them.
/// </summary>
public sealed class HaSocket : IAsyncDisposable
{
    /// <summary>What a command that got no answer within its wait throws: it may still have been carried out.</summary>
    public const string NoAnswer = "Home Assistant didn't answer in time.";

    const int MaxMessageBytes = 16 * 1024 * 1024; // get_states on a big install runs to megabytes

    readonly ClientWebSocket socket;
    readonly CancellationTokenSource stop = new();
    readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> waiting = new();
    readonly SemaphoreSlim sending = new(1, 1);
    int nextId;
    Task? receiving;

    HaSocket(ClientWebSocket socket) => this.socket = socket;

    /// <summary>An event from a subscription: the subscription's id and the event. Raised on the receiving thread.</summary>
    public event Action<int, JsonElement>? Event;

    /// <summary>Completes when the connection ends, for whatever reason.</summary>
    public Task Closed => receiving ?? Task.CompletedTask;

    /// <summary>Home Assistant's websocket for an instance at <paramref name="address"/> (http → ws, https → wss).</summary>
    public static Uri SocketUri(Uri address)
    {
        var builder = new UriBuilder(new Uri(address, "api/websocket"))
        {
            Scheme = address.Scheme == Uri.UriSchemeHttps ? "wss" : "ws",
        };
        return builder.Uri;
    }

    /// <summary>
    /// Connects and authenticates. <paramref name="invoker"/>, when given, makes the connection: a Show
    /// passes one that dials Home Assistant's LAN address while TLS still checks its name.
    /// </summary>
    /// <exception cref="HaException">Unreachable, or the token was refused (<see cref="HaException.SignInAgain"/>).</exception>
    public static async Task<HaSocket> Connect(Uri address, string accessToken, HttpMessageInvoker? invoker = null, CancellationToken ct = default)
    {
        var socket = new ClientWebSocket();
        // Pings that want a pong, so a Home Assistant that vanished without closing (Wi-Fi dropped, an
        // emulator snapshot restored) ends the socket and the panel reconnects, rather than tiles going stale.
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
        socket.Options.KeepAliveTimeout = TimeSpan.FromSeconds(20);
        var ha = new HaSocket(socket);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            try
            {
                if (invoker is null) await socket.ConnectAsync(SocketUri(address), timeout.Token);
                else await socket.ConnectAsync(SocketUri(address), invoker, timeout.Token);
            }
            catch (Exception e) when (e is WebSocketException or HttpRequestException or IOException)
            {
                throw new HaException($"Couldn't reach Home Assistant at {address.Host}: {e.Message}", inner: e);
            }

            var first = await ha.ReceiveOne(timeout.Token);
            if (Type(first) != "auth_required") throw new HaException("That isn't Home Assistant's websocket.");
            await ha.Send(new JsonObject { ["type"] = "auth", ["access_token"] = accessToken }, timeout.Token);
            var answer = await ha.ReceiveOne(timeout.Token);
            switch (Type(answer))
            {
                case "auth_ok": break;
                case "auth_invalid": throw new HaException("Home Assistant didn't accept the token.", signInAgain: true);
                default: throw new HaException("Home Assistant's websocket answered unexpectedly.");
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            ha.socket.Dispose();
            throw new HaException($"Home Assistant at {address.Host} didn't answer in time.");
        }
        catch
        {
            ha.socket.Dispose();
            throw;
        }
        ha.receiving = Task.Run(ha.ReceiveLoop);
        return ha;
    }

    /// <summary>Sends a command (its id is added) and waits for its result.</summary>
    /// <exception cref="HaException">Home Assistant answered with an error, or the connection ended.</exception>
    public async Task<JsonElement> Call(JsonObject command, CancellationToken ct = default)
    {
        var id = Interlocked.Increment(ref nextId);
        var result = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        waiting[id] = result;
        command["id"] = id;
        try
        {
            await Send(command, ct);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            return await result.Task.WaitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new HaException(NoAnswer);
        }
        catch (Exception e) when (e is WebSocketException or IOException or ObjectDisposedException)
        {
            throw new HaException("The connection to Home Assistant ended.", inner: e);
        }
        finally { waiting.TryRemove(id, out _); }
    }

    /// <summary>Subscribes to an event type; returns the subscription's id, which <see cref="Event"/> carries.</summary>
    public async Task<int> Subscribe(string eventType, CancellationToken ct = default)
    {
        var command = new JsonObject { ["type"] = "subscribe_events", ["event_type"] = eventType };
        await Call(command, ct);
        return (int)command["id"]!;
    }

    // ---- Commands both sides use

    /// <summary>Every entity's state now.</summary>
    public async Task<IReadOnlyList<HaEntity>> GetStates(CancellationToken ct = default)
    {
        var result = await Call(new JsonObject { ["type"] = "get_states" }, ct);
        return result.ValueKind == JsonValueKind.Array ? result.EnumerateArray().Select(HaEntity.From).OfType<HaEntity>().ToList() : [];
    }

    /// <summary>Runs a service ("light.toggle") on one entity, with any data the service takes.</summary>
    public Task CallService(string service, string? entityId, JsonObject? data = null, CancellationToken ct = default)
    {
        var dot = service.IndexOf('.');
        if (dot <= 0 || dot == service.Length - 1) throw new ArgumentException($"“{service}” isn't a service.", nameof(service));
        var command = new JsonObject { ["type"] = "call_service", ["domain"] = service[..dot], ["service"] = service[(dot + 1)..] };
        if (data is not null) command["service_data"] = data;
        if (entityId is not null) command["target"] = new JsonObject { ["entity_id"] = entityId };
        return Call(command, ct);
    }

    /// <summary>Sets a light's brightness, 0–100; 0 turns it off, as Home Assistant's own slider does.</summary>
    public Task SetBrightness(string entityId, int percent, CancellationToken ct = default) =>
        CallService("light.turn_on", entityId, new JsonObject { ["brightness_pct"] = Math.Clamp(percent, 0, 100) }, ct);

    /// <summary>A new long-lived access token for the signed-in user, named <paramref name="clientName"/>, which must be unused.</summary>
    public async Task<string> CreateLongLivedToken(string clientName, int lifespanDays, CancellationToken ct = default)
    {
        var result = await Call(new JsonObject
        {
            ["type"] = "auth/long_lived_access_token", ["client_name"] = clientName, ["lifespan"] = lifespanDays,
        }, ct);
        return result.ValueKind == JsonValueKind.String ? result.GetString()! : throw new HaException("Home Assistant didn't send a token.");
    }

    /// <summary>The ids of the signed-in user's long-lived tokens, by name.</summary>
    public async Task<IReadOnlyDictionary<string, string>> LongLivedTokens(CancellationToken ct = default)
    {
        var result = await Call(new JsonObject { ["type"] = "auth/refresh_tokens" }, ct);
        var byName = new Dictionary<string, string>(StringComparer.Ordinal);
        if (result.ValueKind != JsonValueKind.Array) return byName;
        foreach (var token in result.EnumerateArray())
        {
            if (token.ValueKind == JsonValueKind.Object &&
                Text(token, "type") == "long_lived_access_token" &&
                Text(token, "client_name") is { } name && Text(token, "id") is { } id)
                byName[name] = id;
        }
        return byName;
    }

    /// <summary>Deletes one of the user's tokens (a refresh or long-lived one) by id.</summary>
    public Task DeleteToken(string tokenId, CancellationToken ct = default) =>
        Call(new JsonObject { ["type"] = "auth/delete_refresh_token", ["refresh_token_id"] = tokenId }, ct);

    // ---- The wire

    async Task Send(JsonObject message, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(message.ToJsonString());
        await sending.WaitAsync(ct);
        try { await socket.SendAsync(bytes, WebSocketMessageType.Text, true, ct); }
        finally { sending.Release(); }
    }

    async Task<JsonElement> ReceiveOne(CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        using var message = new MemoryStream();
        while (true)
        {
            var part = await socket.ReceiveAsync(buffer, ct);
            if (part.MessageType == WebSocketMessageType.Close)
                throw new WebSocketException(WebSocketError.ConnectionClosedPrematurely, "Home Assistant closed the connection.");
            message.Write(buffer, 0, part.Count);
            if (message.Length > MaxMessageBytes) throw new WebSocketException("A message from Home Assistant was too big.");
            if (part.EndOfMessage) break;
        }
        using var json = JsonDocument.Parse(message.ToArray());
        return json.RootElement.Clone();
    }

    async Task ReceiveLoop()
    {
        try
        {
            while (!stop.IsCancellationRequested)
                Dispatch(await ReceiveOne(stop.Token));
        }
        catch (Exception e) when (e is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException or JsonException)
        {
        }
        finally
        {
            foreach (var w in waiting.Values) w.TrySetException(new HaException("The connection to Home Assistant ended."));
        }
    }

    /// <summary>One message, or several when Home Assistant has coalesced them into an array.</summary>
    void Dispatch(JsonElement message)
    {
        if (message.ValueKind == JsonValueKind.Array)
        {
            foreach (var m in message.EnumerateArray()) Dispatch(m);
            return;
        }
        if (message.ValueKind != JsonValueKind.Object || !message.TryGetProperty("id", out var idElement) || !idElement.TryGetInt32(out var id))
            return;
        switch (Type(message))
        {
            case "result" when waiting.TryGetValue(id, out var result):
                if (message.TryGetProperty("success", out var ok) && ok.ValueKind == JsonValueKind.True)
                    result.TrySetResult(message.TryGetProperty("result", out var r) ? r : default);
                else
                    result.TrySetException(new HaException(ErrorText(message)));
                break;
            case "event" when message.TryGetProperty("event", out var e):
                Event?.Invoke(id, e);
                break;
        }
    }

    static string ErrorText(JsonElement message) =>
        message.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object && Text(error, "message") is { } text
            ? $"Home Assistant said: {text}"
            : "Home Assistant refused that.";

    static string? Type(JsonElement message) => message.ValueKind == JsonValueKind.Object ? Text(message, "type") : null;

    static string? Text(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync();
        try
        {
            if (socket.State == WebSocketState.Open)
            {
                using var bye = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, bye.Token);
            }
        }
        catch (Exception e) when (e is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException) { }
        socket.Dispose();
        if (receiving is not null) await receiving;
        stop.Dispose();
        sending.Dispose();
    }
}
