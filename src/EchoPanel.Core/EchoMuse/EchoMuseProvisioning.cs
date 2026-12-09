using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace EchoPanel.Core.EchoMuse;

/// <summary>Getting a Show its EchoMuse credentials didn't work; the message says why, for a person.</summary>
public sealed class EchoMuseSetupException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Fetches a Show's EchoMuse credentials from the controller, as the companion's own Home Assistant user.
/// The controller runs as a Home Assistant add-on and answers only through Home Assistant's ingress, where
/// it trusts the Home Assistant user Supervisor forwards; so no EchoMuse password is needed, and the
/// companion can do only what its user may do in the EchoMuse dashboard. The steps:
/// <list type="number">
/// <item>find the EchoMuse add-on and its ingress path, and open an ingress session (Supervisor, over Home Assistant's websocket);</item>
/// <item>sign in to the controller through ingress, which needs that user to be an EchoMuse admin;</item>
/// <item>read the controller's device-link address and TLS port, and ask it for this Show's CA and token
/// (<c>/api/provision/tls_credentials</c>, which mints a token and adds the Show as pending if new);</item>
/// <item>sign out.</item>
/// </list>
/// </summary>
public static class EchoMuseProvisioning
{
    /// <summary>A Supervisor API call through Home Assistant: endpoint and method in, its data out.</summary>
    public delegate Task<JsonElement> Supervisor(string endpoint, string method, CancellationToken ct);

    /// <summary>The Supervisor call over Home Assistant's websocket (<c>supervisor/api</c>, admin only).</summary>
    public static Supervisor Over(HomeAssistant.HaSocket socket) => (endpoint, method, ct) =>
        socket.Call(new JsonObject { ["type"] = "supervisor/api", ["endpoint"] = endpoint, ["method"] = method }, ct);

    /// <param name="homeAssistant">Home Assistant's address, as the companion reaches it.</param>
    /// <param name="http">For the ingress requests; must not keep cookies of its own.</param>
    public static async Task<EchoMuseAccess> Fetch(Supervisor supervisor, HttpClient http, Uri homeAssistant, string deviceId, CancellationToken ct = default)
    {
        string slug, ingress, session;
        try
        {
            slug = ChooseAddon(await supervisor("/addons", "get", ct))
                ?? throw new EchoMuseSetupException("The EchoMuse add-on isn't running in Home Assistant.");
            ingress = Str(Data(await supervisor($"/addons/{slug}/info", "get", ct)), "ingress_url")
                ?? throw new EchoMuseSetupException("Home Assistant didn't say where the EchoMuse add-on's page is.");
            session = Str(Data(await supervisor("/ingress/session", "post", ct)), "session")
                ?? throw new EchoMuseSetupException("Home Assistant didn't open a session for the EchoMuse add-on.");
        }
        catch (HomeAssistant.HaException e)
        {
            throw new EchoMuseSetupException($"Home Assistant wouldn't open the EchoMuse add-on ({e.Message}). The companion's Home Assistant user must be an administrator.", e);
        }

        var root = new Uri(homeAssistant, ingress.EndsWith('/') ? ingress : ingress + "/");
        var login = await Send(http, HttpMethod.Post, new Uri(root, "api/auth/ingress"), session, null, new JsonObject(), ct);
        var token = Str(login, "token") ?? throw new EchoMuseSetupException("EchoMuse didn't sign the companion in.");
        try
        {
            if (Str(login, "role") != "admin")
                throw new EchoMuseSetupException("Your Home Assistant user isn't an EchoMuse admin, so it can't add a Show.");
            var status = await Send(http, HttpMethod.Get, new Uri(root, "api/system/status"), session, token, null, ct);
            var (host, tlsPort) = Link(status);
            var credentials = await Send(http, HttpMethod.Post, new Uri(root, "api/provision/tls_credentials"), session, token,
                new JsonObject { ["device_id"] = deviceId }, ct);
            return new EchoMuseAccess
            {
                DeviceId = deviceId,
                CaPem = Str(credentials, "ca_pem") ?? throw new EchoMuseSetupException("EchoMuse sent no certificate."),
                Token = Str(credentials, "token") ?? throw new EchoMuseSetupException("EchoMuse sent no token."),
                Host = host,
                TlsPort = tlsPort,
            };
        }
        finally
        {
            try { await Send(http, HttpMethod.Post, new Uri(root, "api/auth/logout"), session, token, new JsonObject(), CancellationToken.None); }
            catch (EchoMuseSetupException) { } // the session expires by itself
        }
    }

    /// <summary>The running EchoMuse add-on's slug: the one named "EchoMuse" first, then any EchoMuse build (Early Access).</summary>
    public static string? ChooseAddon(JsonElement addons)
    {
        var data = Data(addons);
        if (!data.TryGetProperty("addons", out var list) || list.ValueKind != JsonValueKind.Array) return null;
        var running = list.EnumerateArray()
            .Where(a => Str(a, "state") == "started" && Str(a, "slug") is not null
                        && (Str(a, "name") ?? "").StartsWith("EchoMuse", StringComparison.OrdinalIgnoreCase))
            .ToList();
        return Str(running.FirstOrDefault(a => Str(a, "name") == "EchoMuse"), "slug")
               ?? (running.Count > 0 ? Str(running[0], "slug") : null);
    }

    /// <summary>The device link from <c>/api/system/status</c>: the address devices dial, and the TLS port.</summary>
    public static (string Host, int TlsPort) Link(JsonElement status)
    {
        if (!status.TryGetProperty("link", out var link) || link.ValueKind != JsonValueKind.Object)
            throw new EchoMuseSetupException("This EchoMuse controller is too old to say where its device link is.");
        var host = Str(link, "ip");
        var port = link.TryGetProperty("tls_port", out var p) && p.TryGetInt32(out var n) ? n : 0;
        if (string.IsNullOrEmpty(host)) throw new EchoMuseSetupException("EchoMuse didn't say which address its devices dial.");
        if (port <= 0) throw new EchoMuseSetupException("EchoMuse's secure device link isn't running, so a Show can't join it securely.");
        return (host, port);
    }

    static async Task<JsonElement> Send(HttpClient http, HttpMethod method, Uri uri, string session, string? token, JsonObject? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, uri);
        request.Headers.Add("Cookie", $"ingress_session={session}");
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        HttpResponseMessage response;
        try { response = await http.SendAsync(request, ct); }
        catch (HttpRequestException e) { throw new EchoMuseSetupException($"Couldn't reach EchoMuse through Home Assistant ({e.Message}).", e); }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                var said = TryError(text);
                throw new EchoMuseSetupException(response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized => "EchoMuse didn't accept the sign-in through Home Assistant.",
                    HttpStatusCode.Forbidden => "EchoMuse needs an admin for this" + (said is null ? "." : $": {said}"),
                    _ => $"EchoMuse answered {(int)response.StatusCode}" + (said is null ? "." : $": {said}"),
                });
            }
            try { return JsonDocument.Parse(text.Length == 0 ? "{}" : text).RootElement.Clone(); }
            catch (JsonException e) { throw new EchoMuseSetupException("EchoMuse's answer wasn't readable.", e); }
        }
    }

    static string? TryError(string text)
    {
        try { return Str(JsonDocument.Parse(text).RootElement, "error"); }
        catch (JsonException) { return null; }
    }

    /// <summary>Supervisor answers are sometimes wrapped as <c>{result, data}</c>, sometimes the data itself.</summary>
    static JsonElement Data(JsonElement e) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object ? d : e;

    static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
