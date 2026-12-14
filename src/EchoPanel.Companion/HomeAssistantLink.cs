using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using EchoPanel.Core;
using EchoPanel.Core.HomeAssistant;
using EchoPanel.Core.Link;

namespace EchoPanel.Companion;

/// <summary>
/// The companion's own connection to Home Assistant: where it is, and a sign-in kept in
/// homeassistant.json with its secret protected for this Windows user. Signing in opens Home
/// Assistant's login page in the browser, which sends the person back to a loopback address the
/// companion listens on for that one request; a long-lived access token pasted in is the other way.
/// It also keeps a long-lived token for each paired Show, made in Home Assistant over its websocket and
/// named after the Show, so each can be seen and revoked there, and deleted when the Show is forgotten.
/// Called on the main thread; <see cref="Changed"/> is raised there.
/// </summary>
public sealed class HomeAssistantLink
{
    public enum State { NotSet, Checking, Connected, Problem }

    sealed record Saved
    {
        public Uri? Address { get; init; }
        /// <summary>The loopback client id the refresh token was issued to; refreshing must name it.</summary>
        public string? ClientId { get; init; }
        public string? RefreshToken { get; init; }
        public string? LongLivedToken { get; init; }

        /// <summary>Home Assistant's address on the LAN, when its name resolves here to a private address.</summary>
        public string? LanAddress { get; init; }

        public IReadOnlyList<ShowToken> Shows { get; init; } = [];

        /// <summary>Tokens of forgotten Shows that couldn't be deleted yet; tried again when connected.</summary>
        public IReadOnlyList<ShowToken> Deleting { get; init; } = [];
    }

    /// <summary>A Show's own token: which Home Assistant it is for, its id and name there, and the token, protected.</summary>
    public sealed record ShowToken
    {
        public required string PanelId { get; init; }
        public required Uri Address { get; init; }
        public required string ClientName { get; init; }
        public string? TokenId { get; init; }
        public required string Token { get; init; }
    }

    /// <summary>How long a Show's token lasts; it is replaced long before, whenever the Show pairs again.</summary>
    const int ShowTokenDays = 3650;

    static readonly TimeSpan SignInWindow = TimeSpan.FromMinutes(5);

    readonly string path;
    readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(15) };
    Saved saved;
    string? accessToken;
    DateTimeOffset accessExpires;
    CancellationTokenSource? signIn;

    public HomeAssistantLink(string path)
    {
        this.path = path;
        saved = Load();
    }

    public static string DefaultPath => CompanionFiles.File("homeassistant.json");

    public event EventHandler? Changed;

    public State Status { get; private set; } = State.NotSet;
    public string? Problem { get; private set; }
    public HaConfig? Config { get; private set; }
    public int? Entities => States.Count == 0 && Status != State.Connected ? null : States.Count;

    /// <summary>Every entity as last read, sorted by name; empty until connected.</summary>
    public IReadOnlyList<HaEntity> States { get; private set; } = [];

    /// <summary>Each domain's services as last read; empty until connected.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Services { get; private set; } = new Dictionary<string, IReadOnlyList<string>>();

    public HaEntity? Entity(string? entityId) => entityId is null ? null : States.FirstOrDefault(e => e.EntityId == entityId);

    /// <summary>The services of an entity's domain: for light.kitchen, light's.</summary>
    public IReadOnlyList<string> ServicesFor(string? entityId) =>
        entityId is not null && Services.TryGetValue(entityId.Split('.')[0], out var names) ? names : [];
    public Uri? Address => saved.Address;

    /// <summary>How many Shows have a token kept here.</summary>
    public int ShowCount => saved.Shows.Count;

    /// <summary>Whether a paired Show has its own token for the Home Assistant signed in to.</summary>
    public bool HasShowToken(string panelId) => CurrentShow(panelId) is not null;

    ShowToken? CurrentShow(string panelId) =>
        saved.Shows.FirstOrDefault(t => t.PanelId == panelId && t.Address == saved.Address && HasSignIn);

    /// <summary>What to send a Show so it can reach Home Assistant itself; null when it has no token here.</summary>
    public HomeAssistantAccess? AccessFor(string panelId) =>
        CurrentShow(panelId) is { } show && Address is { } address && Unprotected(show.Token) is { } token
            ? new HomeAssistantAccess { Url = address, LanAddress = saved.LanAddress, Token = token }
            : null;

    bool syncing, syncAgain;

    /// <summary>
    /// Makes a token for each Show in <paramref name="shows"/> that has none, and deletes the tokens of
    /// Shows no longer there. Needs a working sign-in; anything it can't do now is done next time.
    /// Returns whether any Show's access changed.
    /// </summary>
    public async Task<bool> SyncShows(IReadOnlyList<(string Id, string Name)> shows)
    {
        if (syncing) { syncAgain = true; return false; }
        syncing = true;
        var changed = false;
        try
        {
            do
            {
                syncAgain = false;
                changed |= await SyncShowsOnce(shows);
            } while (syncAgain);
        }
        finally { syncing = false; }
        if (changed) Raise();
        return changed;
    }

    async Task<bool> SyncShowsOnce(IReadOnlyList<(string Id, string Name)> shows)
    {
        // Forgotten Shows, and tokens made for another Home Assistant, are to be deleted.
        var wanted = shows.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var stale = saved.Shows.Where(t => !wanted.Contains(t.PanelId) || t.Address != saved.Address).ToList();
        var changed = stale.Count > 0;
        if (changed)
        {
            saved = saved with { Shows = saved.Shows.Except(stale).ToList(), Deleting = [.. saved.Deleting, .. stale] };
            Save();
        }

        var missing = shows.Where(s => CurrentShow(s.Id) is null).ToList();
        // A token for a Home Assistant no longer signed in to can't be reached to delete.
        if (saved.Deleting.Any(t => t.Address != saved.Address))
        {
            saved = saved with { Deleting = saved.Deleting.Where(t => t.Address == saved.Address).ToList() };
            Save();
        }
        var deletable = saved.Deleting.ToList();
        if (Status != State.Connected || Address is not { } address || (missing.Count == 0 && deletable.Count == 0))
            return changed;

        try
        {
            await using var socket = await HaSocket.Connect(address, await Access(new HaApi(http, address)));
            foreach (var token in deletable)
            {
                if (token.TokenId is { } id)
                {
                    try { await socket.DeleteToken(id); }
                    catch (HaException) { } // deleted in Home Assistant already
                }
                saved = saved with { Deleting = saved.Deleting.Where(t => t != token).ToList() };
                Save();
            }
            foreach (var (id, name) in missing)
            {
                var clientName = $"EchoPanel – {name} ({id[..Math.Min(8, id.Length)]})";
                // A token by this name left from an earlier install would make Home Assistant refuse the name.
                if ((await socket.LongLivedTokens()).TryGetValue(clientName, out var leftover)) await socket.DeleteToken(leftover);
                var token = await socket.CreateLongLivedToken(clientName, ShowTokenDays);
                (await socket.LongLivedTokens()).TryGetValue(clientName, out var tokenId);
                saved = saved with
                {
                    Shows = [.. saved.Shows.Where(t => t.PanelId != id), new ShowToken { PanelId = id, Address = address, ClientName = clientName, TokenId = tokenId, Token = Protect(token) }],
                };
                Save();
                changed = true;
            }
        }
        catch (HaException e)
        {
            Problem = $"Couldn't give the Shows their tokens: {e.Message}";
            Raise();
        }
        return changed;
    }

    /// <summary>
    /// Does <paramref name="work"/> over a websocket signed in as the companion's own user, with Home
    /// Assistant's address. Needs a working sign-in.
    /// </summary>
    /// <exception cref="HaException">Not signed in, or Home Assistant refused.</exception>
    public async Task<T> WithSocket<T>(Func<HaSocket, Uri, Task<T>> work)
    {
        if (Status != State.Connected || Address is not { } address)
            throw new HaException("The companion isn't signed in to Home Assistant.");
        await using var socket = await HaSocket.Connect(address, await Access(new HaApi(http, address)));
        return await work(socket, address);
    }

    /// <summary>
    /// Each entity's room, and whether it is hidden, disabled or housekeeping, from Home Assistant's area,
    /// device and entity registries; null when they can't be read (not signed in, refused, too old, no answer).
    /// </summary>
    public async Task<IReadOnlyDictionary<string, HaRegistryEntry>?> RegistryAsync()
    {
        try
        {
            return await WithSocket((socket, _) => HaRegistry.Fetch(socket, TimeSpan.FromSeconds(10)));
        }
        catch (Exception e) when (e is HaException or IOException or System.Net.WebSockets.WebSocketException or HttpRequestException
            or TimeoutException or OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// Creates the script with this id in Home Assistant when it has none; true if it made it. Leaves one
    /// that exists alone, edited or not. False, doing nothing, while not signed in.
    /// </summary>
    /// <exception cref="HaException">Home Assistant refused, or isn't answering.</exception>
    public async Task<bool> EnsureScript(string scriptId, System.Text.Json.Nodes.JsonObject config)
    {
        if (Status != State.Connected || Address is not { } address) return false;
        var api = new HaApi(http, address);
        var token = await Access(api);
        if (await api.HasScript(token, scriptId)) return false;
        await api.SaveScript(token, scriptId, config);
        return true;
    }

    /// <summary>Where Home Assistant's name points here, if that is a private LAN address a Show can dial.</summary>
    static async Task<string?> FindLanAddress(Uri address)
    {
        if (IPAddress.TryParse(address.Host, out _)) return null; // a Show dials it as it is
        try
        {
            var addresses = await Dns.GetHostAddressesAsync(address.Host);
            return addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && IsPrivate(a))?.ToString();
        }
        catch (SocketException) { return null; }
    }

    static bool IsPrivate(IPAddress a)
    {
        var b = a.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168);
    }
    public bool HasSignIn => saved.RefreshToken is not null || saved.LongLivedToken is not null;
    public bool SigningIn => signIn is not null;

    public Task<IReadOnlyList<FoundHomeAssistant>> Find(CancellationToken ct = default) =>
        HaDiscovery.FindAsync(TimeSpan.FromSeconds(3), ct);

    /// <summary>Opens Home Assistant's login page and waits for the browser to come back with a code.</summary>
    public async Task SignIn(Uri address)
    {
        if (signIn is not null) return;
        signIn = new CancellationTokenSource(SignInWindow);
        Problem = null;
        Raise();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        try
        {
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var clientId = new Uri($"http://127.0.0.1:{port}/");
            var state = Tokens.New();
            await Browser.Default.OpenAsync(HaApi.AuthorizeUri(address, clientId, new Uri(clientId, "auth/callback"), state),
                BrowserLaunchMode.External);

            string? code = null;
            while (code is null)
            {
                using var client = await listener.AcceptTcpClientAsync(signIn.Token);
                code = await Answer(client, state, signIn.Token);
            }

            var api = new HaApi(http, address);
            var tokens = await api.ExchangeCode(code, clientId, signIn.Token);
            await Replace(new Saved { Address = address, ClientId = clientId.ToString(), RefreshToken = Protect(tokens.RefreshToken!) });
            accessToken = tokens.AccessToken;
            accessExpires = DateTimeOffset.UtcNow.AddSeconds(tokens.ExpiresIn);
        }
        catch (OperationCanceledException)
        {
            Problem = signIn.IsCancellationRequested && !cancelled ? "Signing in took too long. Try again." : null;
        }
        catch (HaException e)
        {
            Problem = e.Message;
        }
        finally
        {
            listener.Stop();
            signIn.Dispose();
            signIn = null;
            cancelled = false;
        }
        if (Problem is null) await Check();
        else { Status = HasSignIn ? Status : State.NotSet; Raise(); }
    }

    bool cancelled;

    public void CancelSignIn()
    {
        cancelled = true;
        signIn?.Cancel();
    }

    /// <summary>Takes a long-lived access token, once Home Assistant has accepted it.</summary>
    public async Task UseToken(Uri address, string token)
    {
        token = token.Trim();
        Status = State.Checking;
        Problem = null;
        Raise();
        try
        {
            await new HaApi(http, address).GetConfig(token);
        }
        catch (HaException e)
        {
            Problem = e.SignInAgain ? "Home Assistant didn't accept that token." : e.Message;
            Status = HasSignIn ? State.Problem : State.NotSet;
            Raise();
            return;
        }
        await Replace(new Saved { Address = address, LongLivedToken = Protect(token) });
        await Check();
    }

    /// <summary>Reads Home Assistant's name, version and entity count with the saved sign-in.</summary>
    public async Task Check()
    {
        if (!HasSignIn || Address is not { } address)
        {
            Status = State.NotSet;
            Raise();
            return;
        }
        Status = State.Checking;
        Raise();
        try
        {
            var api = new HaApi(http, address);
            var token = await Access(api);
            Config = await api.GetConfig(token);
            States = (await api.GetStates(token)).OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            Services = await api.GetServices(token);
            if (await FindLanAddress(address) is var lan && lan != saved.LanAddress)
            {
                saved = saved with { LanAddress = lan };
                Save();
            }
            Status = State.Connected;
            Problem = null;
        }
        catch (HaException e)
        {
            Status = State.Problem;
            Problem = e.Message;
        }
        Raise();
    }

    /// <summary>
    /// Reads every entity and each domain's services again, without the Checking state <see cref="Check"/>
    /// shows: an entity added in Home Assistant since the companion connected is in neither otherwise.
    /// Keeps what it had when Home Assistant doesn't answer; does nothing while not connected.
    /// </summary>
    public async Task ReadAgain()
    {
        if (Status != State.Connected || Address is not { } address) return;
        try
        {
            var api = new HaApi(http, address);
            var token = await Access(api);
            var states = (await api.GetStates(token)).OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            var services = await api.GetServices(token);
            if (Status != State.Connected) return; // signed out meanwhile
            States = states;
            Services = services;
        }
        catch (Exception e) when (e is HaException or HttpRequestException or TaskCanceledException) { return; }
        Raise();
    }

    /// <summary>
    /// Forgets the sign-in, revoking it in Home Assistant first if it was one the companion made, and
    /// deletes the Shows' tokens while it still can.
    /// </summary>
    public async Task Disconnect()
    {
        await SyncShows([]);
        await Replace(new Saved { Address = saved.Address });
        Status = State.NotSet;
        Problem = null;
        Config = null;
        States = [];
        Services = new Dictionary<string, IReadOnlyList<string>>();
        Raise();
    }

    async Task<string> Access(HaApi api)
    {
        if (saved.LongLivedToken is { } longLived)
            return Unprotect(longLived);
        if (accessToken is not null && accessExpires > DateTimeOffset.UtcNow.AddMinutes(1))
            return accessToken;
        var tokens = await api.Refresh(Unprotect(saved.RefreshToken!), new Uri(saved.ClientId!));
        accessToken = tokens.AccessToken;
        accessExpires = DateTimeOffset.UtcNow.AddSeconds(tokens.ExpiresIn);
        return accessToken;
    }

    /// <summary>Saves a new sign-in in place of the old, revoking the old one's refresh token in Home Assistant.</summary>
    async Task Replace(Saved next)
    {
        var old = saved;
        // The Shows' tokens outlive a change of sign-in: those for another Home Assistant are deleted on the next sync.
        saved = next with { Shows = old.Shows, Deleting = old.Deleting, LanAddress = next.Address == old.Address ? old.LanAddress : null };
        accessToken = null;
        Save();
        if (old.RefreshToken is { } refresh && old.Address is { } address && Unprotected(refresh) is { } token)
        {
            try { await new HaApi(http, address).Revoke(token); }
            catch (HaException) { } // gone already, or unreachable: it is forgotten here either way
        }
    }

    // ---- The file

    Saved Load()
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<Saved>(File.ReadAllText(path), LayoutJson.Options) ?? new Saved() : new Saved();
        }
        catch (JsonException)
        {
            File.Move(path, Path.ChangeExtension(path, ".unreadable.json"), overwrite: true);
            return new Saved();
        }
    }

    void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(saved, LayoutJson.Options));
        File.Move(temp, path, overwrite: true);
    }

    internal static string Protect(string secret) =>
#if WINDOWS
        Platforms.Windows.Dpapi.Protect(secret);
#else
        throw new PlatformNotSupportedException();
#endif

    internal static string? Unprotected(string stored) =>
#if WINDOWS
        Platforms.Windows.Dpapi.Unprotect(stored);
#else
        null;
#endif

    static string Unprotect(string stored) => Unprotected(stored)
        ?? throw new HaException("The sign-in saved here can't be read by this Windows user on this PC. Sign in again.", signInAgain: true);

    void Raise() => Changed?.Invoke(this, EventArgs.Empty);

    // ---- The browser coming back

    /// <summary>
    /// Answers one request on the loopback listener: the redirect back from Home Assistant, with its
    /// code; anything else (a favicon, a stray request) is answered and waited past.
    /// </summary>
    static async Task<string?> Answer(TcpClient client, string state, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var stream = client.GetStream();
        var buffer = new byte[8192];
        var length = 0;
        try
        {
            while (buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8) < 0 && length < buffer.Length)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(length), timeout.Token);
                if (read == 0) return null;
                length += read;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }

        var line = Encoding.ASCII.GetString(buffer, 0, length).Split("\r\n")[0].Split(' ');
        var target = line.Length >= 2 ? line[1] : "";
        string? code = null;
        string page;
        var status = "200 OK";
        if (target.StartsWith("/auth/callback", StringComparison.Ordinal))
        {
            code = HaApi.CodeFrom(target, state);
            page = code is not null
                ? Page("Signed in", "EchoPanel Companion is signed in to Home Assistant. You can close this tab.")
                : Page("Not signed in", "That sign-in didn't come from EchoPanel Companion. Go back to the companion and sign in from there.");
        }
        else if (target == "/")
        {
            // The client id's own page names the app, for Home Assistant's login screen (IndieAuth h-app).
            page = """<!DOCTYPE html><html><head><title>EchoPanel Companion</title></head><body><div class="h-app"><a href="/" class="u-url p-name">EchoPanel Companion</a></div></body></html>""";
        }
        else
        {
            status = "404 Not Found";
            page = Page("Not here", "Nothing here.");
        }
        var body = Encoding.UTF8.GetBytes(page);
        var head = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(head, ct);
        await stream.WriteAsync(body, ct);
        return code;
    }

    static string Page(string title, string text) =>
        "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>" + WebUtility.HtmlEncode(title) + "</title>" +
        "<style>body{font-family:system-ui,sans-serif;background:#16191d;color:#e8edf2;display:grid;place-items:center;height:100vh;margin:0}" +
        "div{max-width:30em;padding:2em}h1{font-size:1.4em;font-weight:600}</style></head>" +
        "<body><div><h1>" + WebUtility.HtmlEncode(title) + "</h1><p>" + WebUtility.HtmlEncode(text) + "</p></div></body></html>";
}
