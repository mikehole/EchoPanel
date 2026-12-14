using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Authentication;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EchoPanel.Core.HomeAssistant;

/// <summary>Tokens from Home Assistant's /auth/token. A refresh token never expires until revoked.</summary>
public sealed record HaTokens(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("expires_in")] int ExpiresIn,
    [property: JsonPropertyName("refresh_token")] string? RefreshToken);

/// <summary>What /api/config says about the instance.</summary>
public sealed record HaConfig(
    [property: JsonPropertyName("location_name")] string? LocationName,
    [property: JsonPropertyName("version")] string? Version);

/// <summary>An entity as /api/states gives it, with only what the companion shows.</summary>
/// <summary>
/// An entity's state. <paramref name="Brightness"/> is a light's level, 0–255, while it is on;
/// <paramref name="Dimmable"/> says whether it has a level to set at all. <paramref name="Icon"/> is its own
/// icon if it has one ("mdi:ceiling-light"), <paramref name="DeviceClass"/> what kind of thing it measures or is
/// ("temperature", "door"), and <paramref name="Restored"/> marks a leftover of something removed from Home Assistant.
/// </summary>
public sealed record HaEntity(string EntityId, string State, string? FriendlyName, string? Unit, int? Brightness = null, bool Dimmable = false,
    string? Icon = null, string? DeviceClass = null, bool Restored = false)
{
    /// <summary>The brightness as a percentage, as Home Assistant's own slider shows it: 1–100 while on, else null.</summary>
    public int? BrightnessPercent => Brightness is { } b and > 0 ? Math.Clamp((int)Math.Round(b * 100 / 255.0), 1, 100) : null;

    /// <summary>
    /// Colour modes in which a light has no level (developers.home-assistant.io, "Light entity"): every
    /// other mode (brightness, color_temp, hs, xy, rgb, rgbw, rgbww, white) has one.
    /// </summary>
    static readonly HashSet<string> LevelLessModes = new(StringComparer.Ordinal) { "onoff", "unknown" };

    /// <summary>The part before the dot: "light" for light.kitchen.</summary>
    public string Domain => EntityId.Split('.')[0];

    /// <summary>Its friendly name, or its id when it has none.</summary>
    public string Name => string.IsNullOrWhiteSpace(FriendlyName) ? EntityId : FriendlyName;

    /// <summary>Its state as a person reads it: "21.5 °C", "On", "Unavailable".</summary>
    public string StateText => Unit is { Length: > 0 } unit && State is not ("unavailable" or "unknown")
        ? $"{State} {unit}"
        : State.Length == 0 ? State : char.ToUpperInvariant(State[0]) + State[1..].Replace('_', ' ');

    /// <summary>A state object as Home Assistant sends it, from REST or the websocket; null if it isn't one.</summary>
    public static HaEntity? From(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("entity_id", out var id) || id.ValueKind != JsonValueKind.String)
            return null;
        var state = item.TryGetProperty("state", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString()! : "";
        string? name = null, unit = null, icon = null, deviceClass = null;
        var restored = false;
        int? brightness = null;
        var dimmable = false;
        var entityId = id.GetString()!;
        if (item.TryGetProperty("attributes", out var attributes) && attributes.ValueKind == JsonValueKind.Object)
        {
            if (attributes.TryGetProperty("friendly_name", out var n) && n.ValueKind == JsonValueKind.String) name = n.GetString();
            if (attributes.TryGetProperty("unit_of_measurement", out var u) && u.ValueKind == JsonValueKind.String) unit = u.GetString();
            if (attributes.TryGetProperty("icon", out var ic) && ic.ValueKind == JsonValueKind.String) icon = ic.GetString();
            if (attributes.TryGetProperty("device_class", out var dc) && dc.ValueKind == JsonValueKind.String) deviceClass = dc.GetString();
            restored = attributes.TryGetProperty("restored", out var r) && r.ValueKind == JsonValueKind.True;
            if (entityId.StartsWith("light.", StringComparison.Ordinal))
            {
                // A number, or null while the light is off; HA has sent it as a float on some integrations.
                if (attributes.TryGetProperty("brightness", out var b) && b.ValueKind == JsonValueKind.Number && b.TryGetDouble(out var level))
                    brightness = Math.Clamp((int)Math.Round(level), 0, 255);
                // supported_color_modes is listed even while the light is off, so it says whether it can dim.
                if (attributes.TryGetProperty("supported_color_modes", out var modes) && modes.ValueKind == JsonValueKind.Array)
                    dimmable = modes.EnumerateArray().Any(m => m.ValueKind == JsonValueKind.String && !LevelLessModes.Contains(m.GetString()!));
                else
                    dimmable = brightness is not null; // an integration from before colour modes
            }
        }
        return new HaEntity(entityId, state, name, unit, brightness, dimmable, icon, deviceClass, restored);
    }
}

/// <summary>Something went wrong talking to Home Assistant; <see cref="Exception.Message"/> says what, in plain words.</summary>
public sealed class HaException(string message, bool signInAgain = false, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>The credentials were refused: signing in again is the fix, not trying again.</summary>
    public bool SignInAgain { get; } = signInAgain;
}

/// <summary>
/// Home Assistant's auth API (developers.home-assistant.io, "Authentication API") and the two REST
/// calls the companion needs. Signing in is OAuth's authorization-code flow with IndieAuth client
/// ids: the client id is a URL, and a redirect on the same host and port needs no registration, so
/// a loopback address the companion listens on serves for both.
/// </summary>
public sealed class HaApi(HttpClient http, Uri address)
{
    public Uri Address { get; } = address;

    /// <summary>The page in Home Assistant where the person signs in and is sent back to <paramref name="redirect"/>.</summary>
    public static Uri AuthorizeUri(Uri address, Uri clientId, Uri redirect, string state) =>
        new(address, "auth/authorize?response_type=code" +
                     $"&client_id={Uri.EscapeDataString(clientId.ToString())}" +
                     $"&redirect_uri={Uri.EscapeDataString(redirect.ToString())}" +
                     $"&state={Uri.EscapeDataString(state)}");

    /// <summary>The code from the redirect back, if <paramref name="target"/> carries one with the expected state.</summary>
    public static string? CodeFrom(string target, string expectedState)
    {
        var query = target.IndexOf('?') is var q and >= 0 ? target[(q + 1)..] : "";
        string? code = null, state = null;
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            var key = Uri.UnescapeDataString((eq < 0 ? pair : pair[..eq]).Replace('+', ' '));
            var value = eq < 0 ? "" : Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' '));
            if (key == "code") code ??= value;
            else if (key == "state") state ??= value;
        }
        return code is { Length: > 0 } && state is not null &&
               System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                   System.Text.Encoding.UTF8.GetBytes(state), System.Text.Encoding.UTF8.GetBytes(expectedState))
            ? code : null;
    }

    public Task<HaTokens> ExchangeCode(string code, Uri clientId, CancellationToken ct = default) =>
        Token(new()
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["client_id"] = clientId.ToString(),
        }, ct);

    public Task<HaTokens> Refresh(string refreshToken, Uri clientId, CancellationToken ct = default) =>
        Token(new()
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
            ["client_id"] = clientId.ToString(),
        }, ct);

    /// <summary>Revokes a refresh token and every access token made from it. Home Assistant answers 200 whatever the token was.</summary>
    public async Task Revoke(string refreshToken, CancellationToken ct = default)
    {
        using var response = await Send(() => new HttpRequestMessage(HttpMethod.Post, new Uri(Address, "auth/revoke"))
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = refreshToken }),
        }, null, ct);
    }

    public async Task<HaConfig> GetConfig(string accessToken, CancellationToken ct = default)
    {
        using var response = await Send(() => new HttpRequestMessage(HttpMethod.Get, new Uri(Address, "api/config")), accessToken, ct);
        return await Read<HaConfig>(response, ct);
    }

    /// <summary>Whether Home Assistant has a script with this id (its script config API, which needs an admin).</summary>
    public async Task<bool> HasScript(string accessToken, string scriptId, CancellationToken ct = default)
    {
        using var response = await Send(() => new HttpRequestMessage(HttpMethod.Get, ScriptUri(scriptId)), accessToken, ct, alsoAccept: HttpStatusCode.NotFound);
        return response.StatusCode != HttpStatusCode.NotFound;
    }

    /// <summary>Creates or replaces the script with this id; Home Assistant reloads its scripts itself.</summary>
    public async Task SaveScript(string accessToken, string scriptId, System.Text.Json.Nodes.JsonObject config, CancellationToken ct = default)
    {
        using var response = await Send(() => new HttpRequestMessage(HttpMethod.Post, ScriptUri(scriptId))
        {
            Content = new StringContent(config.ToJsonString(), System.Text.Encoding.UTF8, "application/json"),
        }, accessToken, ct);
    }

    Uri ScriptUri(string scriptId) => new(Address, $"api/config/script/config/{Uri.EscapeDataString(scriptId)}");

    /// <summary>How many entities Home Assistant has, from /api/states.</summary>
    public async Task<int> CountEntities(string accessToken, CancellationToken ct = default)
    {
        using var response = await Send(() => new HttpRequestMessage(HttpMethod.Get, new Uri(Address, "api/states")), accessToken, ct);
        await using var body = await response.Content.ReadAsStreamAsync(ct);
        using var json = await JsonDocument.ParseAsync(body, cancellationToken: ct);
        return json.RootElement.ValueKind == JsonValueKind.Array ? json.RootElement.GetArrayLength() : 0;
    }

    /// <summary>Every entity, from /api/states.</summary>
    public async Task<IReadOnlyList<HaEntity>> GetStates(string accessToken, CancellationToken ct = default)
    {
        using var response = await Send(() => new HttpRequestMessage(HttpMethod.Get, new Uri(Address, "api/states")), accessToken, ct);
        await using var body = await response.Content.ReadAsStreamAsync(ct);
        using var json = await ParseJson(body, ct);
        var entities = new List<HaEntity>();
        if (json.RootElement.ValueKind != JsonValueKind.Array) return entities;
        foreach (var item in json.RootElement.EnumerateArray())
            if (HaEntity.From(item) is { } entity) entities.Add(entity);
        return entities;
    }

    /// <summary>The services of each domain, from /api/services: "light" to turn_on, turn_off, toggle.</summary>
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetServices(string accessToken, CancellationToken ct = default)
    {
        using var response = await Send(() => new HttpRequestMessage(HttpMethod.Get, new Uri(Address, "api/services")), accessToken, ct);
        await using var body = await response.Content.ReadAsStreamAsync(ct);
        using var json = await ParseJson(body, ct);
        var services = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        if (json.RootElement.ValueKind != JsonValueKind.Array) return services;
        foreach (var item in json.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object ||
                !item.TryGetProperty("domain", out var domain) || domain.ValueKind != JsonValueKind.String ||
                !item.TryGetProperty("services", out var names) || names.ValueKind != JsonValueKind.Object)
                continue;
            services[domain.GetString()!] = names.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToList();
        }
        return services;
    }

    static async Task<JsonDocument> ParseJson(Stream body, CancellationToken ct)
    {
        try { return await JsonDocument.ParseAsync(body, cancellationToken: ct); }
        catch (JsonException e) { throw new HaException("Home Assistant's answer wasn't what was expected.", inner: e); }
    }

    async Task<HaTokens> Token(Dictionary<string, string> form, CancellationToken ct)
    {
        using var response = await Send(() => new HttpRequestMessage(HttpMethod.Post, new Uri(Address, "auth/token"))
        {
            Content = new FormUrlEncodedContent(form),
        }, null, ct);
        return await Read<HaTokens>(response, ct);
    }

    async Task<HttpResponseMessage> Send(Func<HttpRequestMessage> build, string? accessToken, CancellationToken ct, HttpStatusCode? alsoAccept = null)
    {
        using var request = build();
        if (accessToken is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, ct);
        }
        catch (HttpRequestException e) when (e.InnerException is AuthenticationException)
        {
            throw new HaException(
                $"Home Assistant's certificate doesn't match {Address.Host}. Use the address its certificate is for, " +
                "usually the one you open Home Assistant at in a browser.", inner: e);
        }
        catch (HttpRequestException e)
        {
            throw new HaException($"Nothing answered at {Address}: {e.Message}", inner: e);
        }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new HaException($"Home Assistant at {Address} didn't answer in time.", inner: e);
        }

        if (response.IsSuccessStatusCode || response.StatusCode == alsoAccept) return response;
        var status = response.StatusCode;
        response.Dispose();
        throw status switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                new HaException("Home Assistant refused the sign-in. Sign in again.", signInAgain: true),
            HttpStatusCode.BadRequest when request.RequestUri!.AbsolutePath.EndsWith("/auth/token", StringComparison.Ordinal) =>
                new HaException("Home Assistant refused the sign-in. Sign in again.", signInAgain: true),
            HttpStatusCode.NotFound =>
                new HaException($"{Address} answered, but it doesn't look like Home Assistant."),
            _ => new HaException($"Home Assistant answered {(int)status} {status}."),
        };
    }

    static async Task<T> Read<T>(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken: ct)
                   ?? throw new HaException("Home Assistant sent an empty answer.");
        }
        catch (JsonException e)
        {
            throw new HaException("Home Assistant's answer wasn't what was expected.", inner: e);
        }
    }
}
