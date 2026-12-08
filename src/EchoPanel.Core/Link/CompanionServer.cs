using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace EchoPanel.Core.Link;

/// <summary>A panel asking to pair, waiting for a person at the PC to approve it.</summary>
public sealed class PairingRequest
{
    readonly CompanionServer server;

    internal PairingRequest(CompanionServer server, string requestId, string panelId, string name, string address, string code)
    {
        this.server = server;
        RequestId = requestId;
        PanelId = panelId;
        Name = name;
        Address = address;
        Code = code;
    }

    public string RequestId { get; }
    public string PanelId { get; }
    public string Name { get; }
    public string Address { get; }

    /// <summary>The six digits the panel is showing.</summary>
    public string Code { get; }

    public void Approve() => server.Decide(RequestId, approve: true);
    public void Refuse() => server.Decide(RequestId, approve: false);
}

/// <summary>A paired panel and whether it is following the layout now.</summary>
public sealed record PanelInfo(string Id, string Name, bool Connected, string? Address);

/// <summary>
/// The companion's side of the link: pairing, and the layout as a server-sent event stream to each
/// paired panel. A small HTTP/1.1 server of its own on a TcpListener, so it needs nothing beyond
/// .NET and no URL reservation on Windows. Events are raised on the thread pool.
/// </summary>
public sealed class CompanionServer : IAsyncDisposable
{
    const int MaxHeaderBytes = 8192;
    const int MaxBodyBytes = 4096;
    const int MaxPending = 5;

    readonly CompanionStateStore store;
    readonly TimeProvider time;
    readonly TcpListener listener;
    readonly CancellationTokenSource stop = new();
    readonly Lock gate = new();
    readonly Dictionary<string, Pending> pending = new(StringComparer.Ordinal);
    readonly List<Follower> followers = [];

    CompanionState state;
    string layoutJson;

    public CompanionServer(CompanionStateStore store, PanelLayout layout, int port = PanelLink.Port, TimeProvider? time = null)
    {
        this.store = store;
        this.time = time ?? TimeProvider.System;
        state = store.Load();
        layoutJson = LayoutJson.Serialize(layout);
        listener = new TcpListener(IPAddress.Any, port);
    }

    public string CompanionId => state.CompanionId;
    public string Name { get; init; } = Environment.MachineName;
    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    /// <summary>A panel asked to pair. Call <see cref="PairingRequest.Approve"/> or <see cref="PairingRequest.Refuse"/>.</summary>
    public event EventHandler<PairingRequest>? PairingRequested;

    /// <summary>A panel was paired or forgotten, or connected or went away.</summary>
    public event EventHandler? PanelsChanged;

    public IReadOnlyList<PanelInfo> Panels
    {
        get
        {
            lock (gate)
                return state.Panels
                    .Select(p => followers.FirstOrDefault(f => f.PanelId == p.Id) is { } f
                        ? new PanelInfo(p.Id, p.Name, true, f.Address)
                        : new PanelInfo(p.Id, p.Name, false, null))
                    .ToList();
        }
    }

    public void Start()
    {
        listener.Start();
        _ = AcceptLoop();
    }

    /// <summary>Sends a layout to every panel following, and to each that connects later.</summary>
    public void Publish(PanelLayout layout)
    {
        var json = LayoutJson.Serialize(layout);
        var frame = SseParser.Frame(PanelLink.LayoutEvent, json);
        lock (gate)
        {
            layoutJson = json;
            foreach (var f in followers) f.Out.Writer.TryWrite(frame);
        }
    }

    /// <summary>Unpairs a panel: its token stops working and its stream is closed, so it asks to pair again.</summary>
    public void Forget(string panelId)
    {
        lock (gate)
        {
            state = state with { Panels = state.Panels.Where(p => p.Id != panelId).ToList() };
            store.Save(state);
            foreach (var f in followers.Where(f => f.PanelId == panelId)) f.Cancel.Cancel();
        }
        PanelsChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void Decide(string requestId, bool approve)
    {
        lock (gate)
        {
            if (!pending.TryGetValue(requestId, out var p) || p.Status != PairStatus.Pending) return;
            if (!approve) { p.Status = PairStatus.Refused; return; }

            p.Token = Tokens.New();
            var panel = new PairedPanel { Id = p.PanelId, Name = p.Name, TokenHash = Tokens.Hash(p.Token), PairedAt = time.GetUtcNow() };
            state = state with { Panels = state.Panels.Where(x => x.Id != p.PanelId).Append(panel).ToList() };
            store.Save(state);
            p.Status = PairStatus.Approved;
            // Pairing again replaces the old token, so a stream opened with it ends.
            foreach (var f in followers.Where(f => f.PanelId == p.PanelId)) f.Cancel.Cancel();
        }
        PanelsChanged?.Invoke(this, EventArgs.Empty);
    }

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync();
        listener.Stop();
        stop.Dispose();
    }

    // ---- Connections

    async Task AcceptLoop()
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(stop.Token); }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { continue; }
            _ = Task.Run(() => Serve(client));
        }
    }

    async Task Serve(TcpClient client)
    {
        using (client)
        {
            client.NoDelay = true;
            var address = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.MapToIPv4().ToString() ?? "unknown";
            var stream = client.GetStream();
            try
            {
                HttpRequest? request;
                using (var headerTime = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
                {
                    headerTime.CancelAfter(TimeSpan.FromSeconds(10));
                    request = await ReadRequest(stream, headerTime.Token);
                }
                if (request is null) { await Respond(stream, 400); return; }
                if (request.Headers.ContainsKey("Transfer-Encoding")) { await Respond(stream, 411); return; }

                var path = request.Path.Split('?')[0];
                switch (request.Method, path)
                {
                    case ("POST", PanelLink.PairPath):
                        await StartPairing(stream, request, address);
                        break;
                    case ("GET", _) when path.StartsWith(PanelLink.PairPath + "/", StringComparison.Ordinal):
                        await CheckPairing(stream, Uri.UnescapeDataString(path[(PanelLink.PairPath.Length + 1)..]));
                        break;
                    case ("GET", PanelLink.EventsPath):
                        await Follow(stream, request, address);
                        break;
                    default:
                        await Respond(stream, 404);
                        break;
                }
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or SocketException or ObjectDisposedException)
            {
                // The other end went away, or we are stopping.
            }
        }
    }

    // ---- Pairing

    async Task StartPairing(Stream stream, HttpRequest request, string address)
    {
        PairRequest? body;
        try { body = JsonSerializer.Deserialize<PairRequest>(request.Body, LayoutJson.Options); }
        catch (JsonException) { body = null; }
        var panelId = Clean(body?.PanelId, 64);
        var name = Clean(body?.Name, 60);
        if (panelId.Length == 0 || name.Length == 0) { await Respond(stream, 400); return; }

        Pending p;
        lock (gate)
        {
            Expire();
            foreach (var old in pending.Values.Where(x => x.PanelId == panelId).ToList()) pending.Remove(old.RequestId);
            if (pending.Count >= MaxPending) p = null!;
            else
            {
                p = new Pending(Tokens.New(), panelId, name, Tokens.Code(), time.GetUtcNow());
                pending[p.RequestId] = p;
            }
        }
        if (p is null) { await Respond(stream, 429); return; }

        PairingRequested?.Invoke(this, new PairingRequest(this, p.RequestId, panelId, name, address, p.Code));
        await Respond(stream, 200, new PairResponse { RequestId = p.RequestId, Status = PairStatus.Pending, Code = p.Code });
    }

    async Task CheckPairing(Stream stream, string requestId)
    {
        PairResponse answer;
        lock (gate)
        {
            Expire();
            if (!pending.TryGetValue(requestId, out var p))
                answer = new PairResponse { RequestId = requestId, Status = PairStatus.Expired };
            else
            {
                answer = p.Status switch
                {
                    PairStatus.Approved => new PairResponse
                    {
                        RequestId = requestId, Status = PairStatus.Approved, Token = p.Token,
                        CompanionId = state.CompanionId, CompanionName = Name,
                    },
                    _ => new PairResponse { RequestId = requestId, Status = p.Status, Code = p.Code },
                };
                // The token is handed over once; a decided request is finished with.
                if (p.Status != PairStatus.Pending) pending.Remove(requestId);
            }
        }
        await Respond(stream, 200, answer);
    }

    void Expire()
    {
        var now = time.GetUtcNow();
        foreach (var p in pending.Values.Where(p => now - p.Created > PanelLink.PairingLifetime).ToList())
            pending.Remove(p.RequestId);
    }

    static string Clean(string? s, int max)
    {
        if (s is null) return "";
        var kept = new string(s.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return kept.Length <= max ? kept : kept[..max];
    }

    // ---- The layout stream

    async Task Follow(Stream stream, HttpRequest request, string address)
    {
        var auth = request.Headers.GetValueOrDefault("Authorization") ?? "";
        PairedPanel? panel = null;
        if (auth.StartsWith("Bearer ", StringComparison.Ordinal))
        {
            var hash = Tokens.Hash(auth["Bearer ".Length..].Trim());
            lock (gate) panel = state.Panels.FirstOrDefault(p => Tokens.HashesEqual(p.TokenHash, hash));
        }
        if (panel is null) { await Respond(stream, 401); return; }

        using var follower = new Follower(panel.Id, address, CancellationTokenSource.CreateLinkedTokenSource(stop.Token));
        await stream.WriteAsync(Encoding.ASCII.GetBytes(
            "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream; charset=utf-8\r\nCache-Control: no-cache\r\nConnection: keep-alive\r\n\r\n"));
        lock (gate)
        {
            followers.Add(follower);
            follower.Out.Writer.TryWrite(SseParser.Frame(PanelLink.LayoutEvent, layoutJson));
        }
        PanelsChanged?.Invoke(this, EventArgs.Empty);

        try
        {
            var token = follower.Cancel.Token;
            while (true)
            {
                string frame;
                using (var wait = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    wait.CancelAfter(PanelLink.Ping);
                    try { frame = await follower.Out.Reader.ReadAsync(wait.Token); }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested) { frame = SseParser.PingFrame; }
                }
                await stream.WriteAsync(Encoding.UTF8.GetBytes(frame), token);
                await stream.FlushAsync(token);
            }
        }
        finally
        {
            lock (gate) followers.Remove(follower);
            PanelsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // ---- HTTP

    sealed record HttpRequest(string Method, string Path, Dictionary<string, string> Headers, byte[] Body);

    static async Task<HttpRequest?> ReadRequest(Stream stream, CancellationToken ct)
    {
        var buffer = new byte[MaxHeaderBytes];
        int length = 0, end;
        while ((end = buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8)) < 0)
        {
            if (length == buffer.Length) return null;
            var read = await stream.ReadAsync(buffer.AsMemory(length), ct);
            if (read == 0) return null;
            length += read;
        }

        var lines = Encoding.ASCII.GetString(buffer, 0, end).Split("\r\n");
        var start = lines[0].Split(' ');
        if (start.Length != 3 || !start[2].StartsWith("HTTP/1.", StringComparison.Ordinal)) return null;

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }

        var bodyLength = 0;
        if (headers.TryGetValue("Content-Length", out var declared) && (!int.TryParse(declared, out bodyLength) || bodyLength is < 0 or > MaxBodyBytes))
            return null;
        var body = new byte[bodyLength];
        var have = Math.Min(length - (end + 4), bodyLength);
        Array.Copy(buffer, end + 4, body, 0, have);
        while (have < bodyLength)
        {
            var read = await stream.ReadAsync(body.AsMemory(have), ct);
            if (read == 0) return null;
            have += read;
        }
        return new HttpRequest(start[0], start[1], headers, body);
    }

    static async Task Respond(Stream stream, int status, PairResponse? json = null)
    {
        var body = json is null ? [] : JsonSerializer.SerializeToUtf8Bytes(json, LayoutJson.Options);
        var reason = status switch { 200 => "OK", 400 => "Bad Request", 401 => "Unauthorized", 404 => "Not Found", 411 => "Length Required", 429 => "Too Many Requests", _ => "Error" };
        var head = $"HTTP/1.1 {status} {reason}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
        await stream.WriteAsync(body);
        await stream.FlushAsync();
    }

    sealed class Pending(string requestId, string panelId, string name, string code, DateTimeOffset created)
    {
        public string RequestId { get; } = requestId;
        public string PanelId { get; } = panelId;
        public string Name { get; } = name;
        public string Code { get; } = code;
        public DateTimeOffset Created { get; } = created;
        public PairStatus Status { get; set; } = PairStatus.Pending;
        public string? Token { get; set; }
    }

    sealed class Follower(string panelId, string address, CancellationTokenSource cancel) : IDisposable
    {
        public string PanelId { get; } = panelId;
        public string Address { get; } = address;
        public CancellationTokenSource Cancel { get; } = cancel;

        // Only the newest layout matters to a panel that has fallen behind.
        public Channel<string> Out { get; } = Channel.CreateBounded<string>(
            new BoundedChannelOptions(4) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

        public void Dispose() => Cancel.Dispose();
    }
}
