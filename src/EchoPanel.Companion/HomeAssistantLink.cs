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
    }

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

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EchoPanel", "homeassistant.json");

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

    /// <summary>Forgets the sign-in, revoking it in Home Assistant first if it was one the companion made.</summary>
    public async Task Disconnect()
    {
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
        saved = next;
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

    static string Protect(string secret) =>
#if WINDOWS
        Platforms.Windows.Dpapi.Protect(secret);
#else
        throw new PlatformNotSupportedException();
#endif

    static string? Unprotected(string stored) =>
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
