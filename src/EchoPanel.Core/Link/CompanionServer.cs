using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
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

    /// <summary>The six digits the panel is showing, from <see cref="PairingCode"/>.</summary>
    public string Code { get; }

    public void Approve() => server.Decide(RequestId, approve: true);
    public void Refuse() => server.Decide(RequestId, approve: false);
}

/// <summary>
/// A paired panel, its settings, and whether it is following the layout now. <paramref name="LastSeen"/>
/// is when it last went away, if it has been connected since the server started.
/// <paramref name="NeedsPairing"/>: it was paired before the link was secured, and is refused until it pairs again.
/// </summary>
public sealed record PanelInfo(string Id, PanelSettings Settings, bool Connected, string? Address, DateTimeOffset? LastSeen = null, bool NeedsPairing = false)
{
    public string Name => Settings.Name;
}

/// <summary>
/// The companion's side of the link: pairing, and each paired panel's settings and layout as a
/// server-sent event stream. A small HTTP/1.1 server of its own on a TcpListener, so it needs nothing beyond
/// .NET and no URL reservation on Windows. Every connection is TLS with the companion's own certificate;
/// one that doesn't start a TLS handshake is closed. Events are raised on the thread pool.
/// </summary>
public sealed class CompanionServer : IAsyncDisposable
{
    const int MaxHeaderBytes = 8192;
    const int MaxBodyBytes = 16384;   // a dictated sentence, as UTF-8 JSON, fits well within it
    const int MaxPending = 5;

    readonly CompanionStateStore store;
    readonly TimeProvider time;
    readonly TcpListener listener;
    readonly SslStreamCertificateContext certificate;
    readonly CancellationTokenSource stop = new();
    readonly Lock gate = new();
    readonly Dictionary<string, Pending> pending = new(StringComparer.Ordinal);
    readonly List<Follower> followers = [];
    readonly Dictionary<string, DateTimeOffset> lastSeen = new(StringComparer.Ordinal);
    readonly Dictionary<string, HomeAssistantAccess> homeAssistant = new(StringComparer.Ordinal);
    readonly Dictionary<string, EchoMuse.EchoMuseAccess> echoMuse = new(StringComparer.Ordinal);
    string pcFrame = SseParser.Frame(PanelLink.PcEvent, "{}");

    CompanionState state;
    LayoutLibrary library;
    Dictionary<string, string> layoutJson;   // by layout id

    public CompanionServer(CompanionStateStore store, LayoutLibrary layouts, X509Certificate2 certificate, int port = PanelLink.Port, TimeProvider? time = null)
    {
        if (!certificate.HasPrivateKey) throw new ArgumentException("The link's certificate needs its private key.", nameof(certificate));
        this.certificate = SslStreamCertificateContext.Create(certificate, null, offline: true);
        Fingerprint = LinkCertificate.Fingerprint(certificate);
        this.store = store;
        this.time = time ?? TimeProvider.System;
        state = store.Load();
        library = layouts.Normalised();
        layoutJson = Serialize(library);
        listener = new TcpListener(IPAddress.Any, port);
    }

    static Dictionary<string, string> Serialize(LayoutLibrary library) =>
        library.Layouts.ToDictionary(l => l.Id, l => LayoutJson.Serialize(l.Layout), StringComparer.Ordinal);

    public string CompanionId => state.CompanionId;
    public string Name { get; init; } = Environment.MachineName;
    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    /// <summary>The certificate's fingerprint, which each Show pins when it pairs.</summary>
    public string Fingerprint { get; }

    /// <summary>A panel asked to pair. Call <see cref="PairingRequest.Approve"/> or <see cref="PairingRequest.Refuse"/>.</summary>
    public event EventHandler<PairingRequest>? PairingRequested;

    /// <summary>
    /// Carries out what a tile uses, for a paired panel: given the panel's id and the widget or action id,
    /// it returns false if that is nothing it can run. Called on the connection's thread, so it should
    /// start the work and return.
    /// </summary>
    public Func<string, string, bool>? Run { get; set; }

    /// <summary>
    /// Types what a paired panel heard on this PC: given the panel's id, the text, and whether to press Enter
    /// after it, it returns false if it couldn't. Called on the connection's thread, so it should start the
    /// work and return.
    /// </summary>
    public Func<string, string, bool, bool>? Type { get; set; }

    /// <summary>A panel was paired or forgotten, or connected or went away.</summary>
    public event EventHandler? PanelsChanged;

    public IReadOnlyList<PanelInfo> Panels
    {
        get
        {
            lock (gate)
                return state.Panels
                    .Select(p => followers.FirstOrDefault(f => f.PanelId == p.Id) is { } f
                        ? new PanelInfo(p.Id, p.EffectiveSettings, true, f.Address)
                        : new PanelInfo(p.Id, p.EffectiveSettings, false, null, lastSeen.TryGetValue(p.Id, out var seen) ? seen : null, !p.Secure))
                    .ToList();
        }
    }

    public void Start()
    {
        listener.Start();
        _ = AcceptLoop();
    }

    /// <summary>
    /// Takes the companion's layouts as they are now. Each panel following is sent its own layout if
    /// that changed, and each that connects later gets it. A panel stays on its layout until it is
    /// moved: one that never chose is kept on the default it had, so making another layout the
    /// default changes only new panels, and one whose layout was deleted moves to the default.
    /// </summary>
    public void Publish(LayoutLibrary layouts)
    {
        bool moved;
        lock (gate)
        {
            var before = library;
            library = layouts.Normalised();
            layoutJson = Serialize(library);

            string Kept(PairedPanel p) => p.Settings?.LayoutId switch
            {
                { } id when library.Find(id) is not null => id,
                null when library.Find(before.DefaultId) is not null => before.DefaultId,
                _ => library.DefaultId,
            };
            moved = state.Panels.Any(p => Kept(p) != p.Settings?.LayoutId);
            if (moved)
            {
                state = state with
                {
                    Panels = state.Panels
                        .Select(p => Kept(p) is var id && id != p.Settings?.LayoutId ? p with { Settings = p.EffectiveSettings with { LayoutId = id } } : p)
                        .ToList(),
                };
                store.Save(state);
            }
            // Only the layout is sent: which one a panel is on is the companion's business, not the panel's.
            foreach (var f in followers) SendLayout(f);
        }
        if (moved) PanelsChanged?.Invoke(this, EventArgs.Empty);
    }

    PanelSettings SettingsOf(string panelId) =>
        state.Panels.FirstOrDefault(p => p.Id == panelId)?.EffectiveSettings ?? new PanelSettings();

    /// <summary>Queues a panel's layout unless it already has it. Called holding the gate.</summary>
    void SendLayout(Follower follower, bool always = false)
    {
        var json = layoutJson[library.For(SettingsOf(follower.PanelId).LayoutId).Id];
        if (!always && follower.SentLayout == json) return;
        follower.SentLayout = json;
        follower.PostLayout(SseParser.Frame(PanelLink.LayoutEvent, json));
    }

    /// <summary>Changes one panel's settings, saves them, and sends them to it if it is connected.</summary>
    /// <returns>The settings as stored: in range, whatever was asked for.</returns>
    public PanelSettings UpdateSettings(string panelId, PanelSettings settings)
    {
        settings = settings.Normalised();
        lock (gate)
        {
            if (state.Panels.FirstOrDefault(p => p.Id == panelId) is not { } panel) return settings;
            if (panel.Settings == settings) return settings;
            state = state with { Panels = state.Panels.Select(p => p.Id == panelId ? p with { Settings = settings } : p).ToList() };
            store.Save(state);
            var frame = SettingsFrame(settings);
            foreach (var f in followers.Where(f => f.PanelId == panelId))
            {
                f.PostSettings(frame);
                SendLayout(f); // it may have been moved to another layout
            }
        }
        PanelsChanged?.Invoke(this, EventArgs.Empty);
        return settings;
    }

    /// <summary>
    /// Sets how one panel reaches Home Assistant, or that it shouldn't (null), and sends it if the
    /// panel is connected. Held in memory only: the companion keeps the tokens itself.
    /// </summary>
    public void SetHomeAssistant(string panelId, HomeAssistantAccess? access)
    {
        lock (gate)
        {
            var had = homeAssistant.GetValueOrDefault(panelId);
            if (had == access) return;
            if (access is null) homeAssistant.Remove(panelId); else homeAssistant[panelId] = access;
            var frame = HomeAssistantFrame(access);
            foreach (var f in followers.Where(f => f.PanelId == panelId)) f.PostHomeAssistant(frame);
        }
    }

    /// <summary>
    /// Sets one panel's EchoMuse credentials, or that it isn't to be an EchoMuse device (null), and sends
    /// them if the panel is connected. Held in memory only: the companion keeps them itself.
    /// </summary>
    public void SetEchoMuse(string panelId, EchoMuse.EchoMuseAccess? access)
    {
        lock (gate)
        {
            var had = echoMuse.GetValueOrDefault(panelId);
            if (had == access) return;
            if (access is null) echoMuse.Remove(panelId); else echoMuse[panelId] = access;
            var frame = EchoMuseFrame(access);
            foreach (var f in followers.Where(f => f.PanelId == panelId)) f.PostEchoMuse(frame);
        }
    }

    static string EchoMuseFrame(EchoMuse.EchoMuseAccess? access) =>
        SseParser.Frame(PanelLink.EchoMuseEvent, access is null ? "null" : JsonSerializer.Serialize(access, LayoutJson.Options));

    /// <summary>Sends every panel what things on the PC are doing now, keyed by widget or action id; panels that connect later get it too.</summary>
    public void PublishPc(IReadOnlyDictionary<string, PcReading> readings)
    {
        var frame = SseParser.Frame(PanelLink.PcEvent, JsonSerializer.Serialize(readings, LayoutJson.Options));
        lock (gate)
        {
            if (frame == pcFrame) return;
            pcFrame = frame;
            foreach (var f in followers) f.PostPc(frame);
        }
    }

    static string HomeAssistantFrame(HomeAssistantAccess? access) =>
        SseParser.Frame(PanelLink.HomeAssistantEvent, access is null ? "null" : JsonSerializer.Serialize(access, LayoutJson.Options));

    static string SettingsFrame(PanelSettings settings) =>
        SseParser.Frame(PanelLink.SettingsEvent, JsonSerializer.Serialize(settings, LayoutJson.Options));

    /// <summary>Unpairs a panel: its token stops working and its stream is closed, so it asks to pair again.</summary>
    public void Forget(string panelId)
    {
        lock (gate)
        {
            state = state with { Panels = state.Panels.Where(p => p.Id != panelId).ToList() };
            store.Save(state);
            homeAssistant.Remove(panelId);
            foreach (var f in followers.Where(f => f.PanelId == panelId)) f.Cancel.Cancel();
        }
        PanelsChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void Decide(string requestId, bool approve)
    {
        lock (gate)
        {
            // Only a request whose code has been worked out has been shown to anyone.
            if (!pending.TryGetValue(requestId, out var p) || p.Status != PairStatus.Pending || p.Code is null) return;
            if (!approve) { p.Status = PairStatus.Refused; return; }

            p.Token = Tokens.New();
            // Pairing again keeps the panel's settings.
            var settings = state.Panels.FirstOrDefault(x => x.Id == p.PanelId)?.Settings;
            var panel = new PairedPanel { Id = p.PanelId, Name = p.Name, TokenHash = Tokens.Hash(p.Token), PairedAt = time.GetUtcNow(), Settings = settings, Secure = true };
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
            await using var stream = new SslStream(client.GetStream(), leaveInnerStreamOpen: false);
            try
            {
                HttpRequest? request;
                using (var headerTime = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
                {
                    // The handshake and the request together get ten seconds.
                    headerTime.CancelAfter(TimeSpan.FromSeconds(10));
                    await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                    {
                        ServerCertificateContext = certificate,
                        ClientCertificateRequired = false,
                    }, headerTime.Token);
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
                    case ("POST", _) when path.StartsWith(PanelLink.PairPath + "/", StringComparison.Ordinal) &&
                                          path.EndsWith("/" + PanelLink.NonceSegment, StringComparison.Ordinal):
                        await TakeNonce(stream, request,
                            Uri.UnescapeDataString(path[(PanelLink.PairPath.Length + 1)..^(PanelLink.NonceSegment.Length + 1)]), address);
                        break;
                    case ("GET", _) when path.StartsWith(PanelLink.PairPath + "/", StringComparison.Ordinal):
                        await CheckPairing(stream, Uri.UnescapeDataString(path[(PanelLink.PairPath.Length + 1)..]));
                        break;
                    case ("POST", PanelLink.RunPath):
                        await RunForPanel(stream, request);
                        break;
                    case ("POST", PanelLink.TypePath):
                        await TypeForPanel(stream, request);
                        break;
                    case ("GET", PanelLink.EventsPath):
                        await Follow(stream, request, address);
                        break;
                    default:
                        await Respond(stream, 404);
                        break;
                }
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or SocketException or ObjectDisposedException
                                           or AuthenticationException)
            {
                // The other end went away, didn't speak TLS, or we are stopping.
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
                p = new Pending(Tokens.New(), panelId, name, PairingCode.NewNonce(), time.GetUtcNow());
                pending[p.RequestId] = p;
            }
        }
        if (p is null) { await Respond(stream, 429); return; }

        await Respond(stream, 200, new PairResponse
        {
            RequestId = p.RequestId, Status = PairStatus.Pending, Commitment = PairingCode.Commit(Fingerprint, p.Nonce),
        });
    }

    /// <summary>
    /// Takes the panel's number, once only, and reveals the companion's. Both are then known, so the
    /// code is too, and a person at the PC is asked.
    /// </summary>
    async Task TakeNonce(Stream stream, HttpRequest request, string requestId, string address)
    {
        PairNonce? body;
        try { body = JsonSerializer.Deserialize<PairNonce>(request.Body, LayoutJson.Options); }
        catch (JsonException) { body = null; }
        var nonce = Clean(body?.Nonce, 64);
        if (nonce.Length < 16) { await Respond(stream, 400); return; }

        Pending? p;
        lock (gate)
        {
            Expire();
            if (pending.TryGetValue(requestId, out p) && p.Code is null) p.Code = PairingCode.Code(Fingerprint, p.Nonce, nonce);
            else p = null;
        }
        // Unknown, expired, or already given a number: taking a second would give whoever sent it another try.
        if (p is null) { await Respond(stream, 409); return; }

        PairingRequested?.Invoke(this, new PairingRequest(this, p.RequestId, p.PanelId, p.Name, address, p.Code!));
        await Respond(stream, 200, new PairResponse { RequestId = p.RequestId, Status = PairStatus.Pending, Nonce = p.Nonce });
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
                    _ => new PairResponse { RequestId = requestId, Status = p.Status },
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

    /// <summary>The paired panel whose token the request carries; null if none. A token issued over plain HTTP may have been seen by anyone, so it counts for nothing.</summary>
    PairedPanel? Authorised(HttpRequest request)
    {
        var auth = request.Headers.GetValueOrDefault("Authorization") ?? "";
        if (!auth.StartsWith("Bearer ", StringComparison.Ordinal)) return null;
        var hash = Tokens.Hash(auth["Bearer ".Length..].Trim());
        lock (gate) return state.Panels.FirstOrDefault(p => p.Secure && Tokens.HashesEqual(p.TokenHash, hash));
    }

    async Task RunForPanel(Stream stream, HttpRequest request)
    {
        if (Authorised(request) is not { } panel) { await Respond(stream, 401); return; }
        RunRequest? run;
        try { run = JsonSerializer.Deserialize<RunRequest>(request.Body, LayoutJson.Options); }
        catch (JsonException) { run = null; }
        if (run is null || string.IsNullOrWhiteSpace(run.Uses) || run.Uses.Length > 100) { await Respond(stream, 400); return; }
        var ran = Run?.Invoke(panel.Id, run.Uses) ?? false;
        await Respond(stream, ran ? 200 : 404);
    }

    async Task TypeForPanel(Stream stream, HttpRequest request)
    {
        if (Authorised(request) is not { } panel) { await Respond(stream, 401); return; }
        TypeRequest? body;
        try { body = JsonSerializer.Deserialize<TypeRequest>(request.Body, LayoutJson.Options); }
        catch (JsonException) { body = null; }
        if (body is null || string.IsNullOrWhiteSpace(body.Text) || body.Text.Length > PanelLink.MaxTypeLength) { await Respond(stream, 400); return; }
        var typed = Type?.Invoke(panel.Id, body.Text, body.Enter) ?? false;
        await Respond(stream, typed ? 200 : 404);
    }

    async Task Follow(Stream stream, HttpRequest request, string address)
    {
        if (Authorised(request) is not { } panel) { await Respond(stream, 401); return; }

        using var follower = new Follower(panel.Id, address, CancellationTokenSource.CreateLinkedTokenSource(stop.Token));
        await stream.WriteAsync(Encoding.ASCII.GetBytes(
            "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream; charset=utf-8\r\nCache-Control: no-cache\r\nConnection: keep-alive\r\n\r\n"));
        lock (gate)
        {
            followers.Add(follower);
            // Settings first, so the panel draws the layout with its own name, clock and brightness.
            follower.PostSettings(SettingsFrame(SettingsOf(panel.Id)));
            follower.PostHomeAssistant(HomeAssistantFrame(homeAssistant.GetValueOrDefault(panel.Id)));
            follower.PostEchoMuse(EchoMuseFrame(echoMuse.GetValueOrDefault(panel.Id)));
            SendLayout(follower, always: true);
            follower.PostPc(pcFrame);
        }
        PanelsChanged?.Invoke(this, EventArgs.Empty);

        try
        {
            var token = follower.Cancel.Token;
            while (true)
            {
                string frames;
                using (var wait = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    wait.CancelAfter(PanelLink.Ping);
                    try { await follower.Wake.Reader.ReadAsync(wait.Token); frames = follower.Take(); }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested) { frames = SseParser.PingFrame; }
                }
                if (frames.Length == 0) continue;
                await stream.WriteAsync(Encoding.UTF8.GetBytes(frames), token);
                await stream.FlushAsync(token);
            }
        }
        finally
        {
            lock (gate)
            {
                followers.Remove(follower);
                lastSeen[follower.PanelId] = time.GetUtcNow();
            }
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
        var reason = status switch { 200 => "OK", 400 => "Bad Request", 401 => "Unauthorized", 404 => "Not Found", 409 => "Conflict", 411 => "Length Required", 429 => "Too Many Requests", _ => "Error" };
        var head = $"HTTP/1.1 {status} {reason}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
        await stream.WriteAsync(body);
        await stream.FlushAsync();
    }

    sealed class Pending(string requestId, string panelId, string name, string nonce, DateTimeOffset created)
    {
        public string RequestId { get; } = requestId;
        public string PanelId { get; } = panelId;
        public string Name { get; } = name;

        /// <summary>The companion's number, revealed only once the panel has sent its own.</summary>
        public string Nonce { get; } = nonce;

        /// <summary>Null until the panel's number arrives; set once.</summary>
        public string? Code { get; set; }
        public DateTimeOffset Created { get; } = created;
        public PairStatus Status { get; set; } = PairStatus.Pending;
        public string? Token { get; set; }
    }

    /// <summary>
    /// A panel following the stream. It holds the newest settings, Home Assistant access and layout
    /// not yet sent, one of each: a panel that has fallen behind needs only the latest of any, and a
    /// burst of layout changes can never push out a change of settings.
    /// </summary>
    sealed class Follower(string panelId, string address, CancellationTokenSource cancel) : IDisposable
    {
        readonly Lock gate = new();
        string? settings, homeAssistant, echoMuse, layout, pc;

        public string PanelId { get; } = panelId;
        public string Address { get; } = address;
        public CancellationTokenSource Cancel { get; } = cancel;

        /// <summary>The layout JSON last queued for it; read and written holding the server's gate.</summary>
        public string? SentLayout { get; set; }
        public Channel<bool> Wake { get; } = Channel.CreateBounded<bool>(
            new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

        public void PostSettings(string frame) { lock (gate) settings = frame; Wake.Writer.TryWrite(true); }
        public void PostLayout(string frame) { lock (gate) layout = frame; Wake.Writer.TryWrite(true); }
        public void PostHomeAssistant(string frame) { lock (gate) homeAssistant = frame; Wake.Writer.TryWrite(true); }
        public void PostPc(string frame) { lock (gate) pc = frame; Wake.Writer.TryWrite(true); }
        public void PostEchoMuse(string frame) { lock (gate) echoMuse = frame; Wake.Writer.TryWrite(true); }

        /// <summary>What is waiting: settings, then Home Assistant access, then the layout, then the PC's readings.</summary>
        public string Take()
        {
            lock (gate)
            {
                var frames = (settings ?? "") + (homeAssistant ?? "") + (echoMuse ?? "") + (layout ?? "") + (pc ?? "");
                settings = homeAssistant = echoMuse = layout = pc = null;
                return frames;
            }
        }

        public void Dispose() => Cancel.Dispose();
    }
}
