using System.Net.Sockets;
using System.Text.Json;
using EchoPanel.Core;
using EchoPanel.Core.HomeAssistant;
using EchoPanel.Core.Link;
using EchoPanel.Core.Prompts;
using EchoPanel.Core.Voice;

namespace EchoPanel.Panel;

/// <summary>
/// The Show's own connection to Home Assistant, with the token the companion gave it over the secure
/// link: it follows every entity's state and runs the services its tiles' taps name. The token is
/// kept in Android's secure storage, so the Show works its tiles with the PC switched off. Events are
/// raised on the main thread.
/// </summary>
/// <param name="panelId">This Show's id, which prompt replies name.</param>
public sealed class HomeAssistantConnection(string panelId)
{
    const string AccessKey = "ha.access";

    readonly Dictionary<string, HaEntity> states = new(StringComparer.Ordinal);
    HomeAssistantAccess? access;
    HaSocket? socket;
    CancellationTokenSource? running;

    /// <summary>One entity's state changed.</summary>
    public event Action<HaEntity>? EntityChanged;

    /// <summary>Every state was read again (on connecting).</summary>
    public event Action? Reloaded;

    /// <summary>The OpenClaw agent answered one of this Show's prompt tiles (<see cref="PromptReply"/>).</summary>
    public event Action<PromptAnswer>? PromptAnswered;

    public bool Connected => socket is not null;

    public HaEntity? State(string? entityId) => entityId is not null && states.TryGetValue(entityId, out var e) ? e : null;

    bool told;

    public async Task Start()
    {
        HomeAssistantAccess? kept = null;
        try
        {
            if (await SecureStorage.Default.GetAsync(AccessKey) is { } json)
                kept = JsonSerializer.Deserialize<HomeAssistantAccess>(json, LayoutJson.Options);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { }
        if (told) return; // the companion has spoken since: what it said stands
        access = kept;
        Restart();
    }

    /// <summary>Takes what the companion sent: new access, the same again, or none (stop, and forget the token).</summary>
    public async Task Use(HomeAssistantAccess? next)
    {
        told = true;
        if (next is null) SecureStorage.Default.Remove(AccessKey);
        if (next == access) return;
        access = next;
        if (next is not null) await SecureStorage.Default.SetAsync(AccessKey, JsonSerializer.Serialize(next, LayoutJson.Options));
        Restart();
    }

    /// <summary>Runs a tile's service. False if there is no connection to run it on, or Home Assistant refused.</summary>
    public async Task<bool> Run(string service, string? entityId)
    {
        Log($"run {service} on {entityId}");
        if (socket is not { } s) return false;
        try { await s.CallService(service, entityId); return true; }
        catch (Exception e) when (e is HaException or ArgumentException) { return false; }
    }

    /// <summary>Sets a light's brightness, 0–100 (0 turns it off). False if it couldn't be sent or was refused.</summary>
    public async Task<bool> SetBrightness(string entityId, int percent)
    {
        Log($"brightness {percent}% on {entityId}");
        if (socket is not { } s) return false;
        try { await s.SetBrightness(entityId, percent); return true; }
        catch (HaException) { return false; }
    }

    HaSocket? agentOn;
    bool promptsWork;
    string? agent;

    /// <summary>
    /// Sends a prompt tile's text to the OpenClaw agent, with how to answer this Show, and doesn't wait for
    /// the agent: the answer comes later as <see cref="PromptAnswered"/>. False if there is no connection
    /// or Home Assistant refused. A call that runs past the socket's wait counts as sent: Home Assistant
    /// holds it while the agent starts, and it was taken.
    /// </summary>
    public async Task<bool> Ask(string prompt, string tileId, string panelName)
    {
        Log($"ask the agent for tile {tileId}");
        if (socket is not { } s) return false;
        if (!promptsWork)
        {
            Log("not asking: this Show can't hear the answer (its Home Assistant user isn't an administrator)");
            return false;
        }
        try
        {
            if (agentOn != s || agent is null)
            {
                agent = await FindAgent(s);
                agentOn = s;
            }
            await s.CallService("conversation.process", null, new System.Text.Json.Nodes.JsonObject
            {
                ["agent_id"] = agent, ["text"] = PromptReply.Message(prompt, panelId, tileId, panelName),
            });
            return true;
        }
        catch (HaException e) when (e.Message == HaSocket.NoAnswer) { return true; }
        catch (Exception e) when (e is HaException or ArgumentException)
        {
            Log($"asking the agent failed: {e.Message}");
            return false;
        }
    }

    static async Task<string> FindAgent(HaSocket s)
    {
        try { return PromptAgent.Find(await s.Call(new System.Text.Json.Nodes.JsonObject { ["type"] = "config/entity_registry/list" })); }
        catch (HaException) { return PromptAgent.Fallback; }
    }

    HaSpeech? speech;
    HomeAssistantAccess? speechFor;
    HttpClient? speechHttp;

    /// <summary>
    /// Speech through Home Assistant's preferred Assist pipeline, or null without access to Home Assistant.
    /// Made again only when the access changes, so the pipeline is asked about once.
    /// </summary>
    public HaSpeech? Speech
    {
        get
        {
            if (access is not { } a) return null;
            if (speech is not null && speechFor == a) return speech;
            speechHttp?.Dispose();
            speechHttp = new HttpClient(Handler(a)) { Timeout = TimeSpan.FromSeconds(30) };
            speechFor = a;
            return speech = new HaSpeech(speechHttp, a.Url, a.Token, async ct =>
            {
                if (socket is not { } s) throw new HaException("Not connected to Home Assistant.");
                var list = await s.Call(new System.Text.Json.Nodes.JsonObject { ["type"] = "assist_pipeline/pipeline/list" }, ct);
                return HaPipeline.Choose(list);
            });
        }
    }

    /// <summary>Every command the Show sends, in logcat under the EchoPanel tag, so what a touch did can be checked.</summary>
    static void Log(string message) => Android.Util.Log.Info("EchoPanel", message);

    void Restart()
    {
        running?.Cancel();
        running = null;
        if (access is null)
        {
            states.Clear();
            Reloaded?.Invoke();
            return;
        }
        var cts = running = new CancellationTokenSource();
        _ = Follow(access, cts.Token);
    }

    async Task Follow(HomeAssistantAccess target, CancellationToken ct)
    {
        var failures = 0;
        using var handler = Handler(target);
        using var invoker = new HttpMessageInvoker(handler, disposeHandler: false);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var connected = await HaSocket.Connect(target.Url, target.Token, invoker, ct);
                // Subscribe first, then read everything, so no change falls between the two.
                connected.Event += (_, e) => OnEvent(e);
                await connected.Subscribe("state_changed", ct);
                var hearsAnswers = await PromptReply.Subscribe(connected, ct);
                if (!hearsAnswers) Log("Home Assistant won't let this Show hear the agent's answers: its user isn't an administrator");
                var all = await connected.GetStates(ct);
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (ct.IsCancellationRequested) return;
                    states.Clear();
                    foreach (var entity in all) states[entity.EntityId] = entity;
                    socket = connected;
                    promptsWork = hearsAnswers;
                    Reloaded?.Invoke();
                });
                failures = 0;
                await connected.Closed.WaitAsync(ct);
            }
            catch (HaException e) when (e.SignInAgain)
            {
                // The token was deleted in Home Assistant: wait for the companion to send another.
                return;
            }
            catch (Exception e) when (e is HaException or OperationCanceledException or IOException or SocketException)
            {
            }
            finally
            {
                MainThread.BeginInvokeOnMainThread(() => socket = null);
            }
            if (ct.IsCancellationRequested) return;
            failures++;
            try { await Task.Delay(TimeSpan.FromSeconds(Math.Min(60, 2 * failures)), ct); }
            catch (OperationCanceledException) { return; }
        }

        void OnEvent(JsonElement e)
        {
            if (PromptReply.Read(e, panelId) is { } answer)
            {
                Log($"the agent answered tile {answer.TileId}");
                MainThread.BeginInvokeOnMainThread(() => { if (!ct.IsCancellationRequested) PromptAnswered?.Invoke(answer); });
                return;
            }
            if (!e.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object) return;
            var entity = data.TryGetProperty("new_state", out var state) ? HaEntity.From(state) : null;
            if (entity is null) return;
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (ct.IsCancellationRequested) return;
                states[entity.EntityId] = entity;
                EntityChanged?.Invoke(entity);
            });
        }
    }

    /// <summary>
    /// Dials Home Assistant's LAN address when the companion sent one, while TLS still checks the
    /// certificate against the name in the URL: a router that won't loop back to its own public name
    /// leaves that name unreachable from inside, though it is the name the certificate is for.
    /// </summary>
    static SocketsHttpHandler Handler(HomeAssistantAccess target) => new()
    {
        ConnectTimeout = TimeSpan.FromSeconds(10),
        ConnectCallback = async (context, ct) =>
        {
            var host = target.LanAddress ?? context.DnsEndPoint.Host;
            var s = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await s.ConnectAsync(host, context.DnsEndPoint.Port, ct);
                return new NetworkStream(s, ownsSocket: true);
            }
            catch
            {
                s.Dispose();
                throw;
            }
        },
    };
}
