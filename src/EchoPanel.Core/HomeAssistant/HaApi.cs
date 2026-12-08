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

    /// <summary>How many entities Home Assistant has, from /api/states.</summary>
    public async Task<int> CountEntities(string accessToken, CancellationToken ct = default)
    {
        using var response = await Send(() => new HttpRequestMessage(HttpMethod.Get, new Uri(Address, "api/states")), accessToken, ct);
        await using var body = await response.Content.ReadAsStreamAsync(ct);
        using var json = await JsonDocument.ParseAsync(body, cancellationToken: ct);
        return json.RootElement.ValueKind == JsonValueKind.Array ? json.RootElement.GetArrayLength() : 0;
    }

    async Task<HaTokens> Token(Dictionary<string, string> form, CancellationToken ct)
    {
        using var response = await Send(() => new HttpRequestMessage(HttpMethod.Post, new Uri(Address, "auth/token"))
        {
            Content = new FormUrlEncodedContent(form),
        }, null, ct);
        return await Read<HaTokens>(response, ct);
    }

    async Task<HttpResponseMessage> Send(Func<HttpRequestMessage> build, string? accessToken, CancellationToken ct)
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

        if (response.IsSuccessStatusCode) return response;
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
