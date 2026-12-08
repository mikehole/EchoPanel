using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace EchoPanel.Core.Link;

/// <summary>The companion refused the panel's token: it was forgotten, or paired again elsewhere.</summary>
public sealed class NotPairedException() : Exception("The companion doesn't know this panel any more.");

/// <summary>Something the companion sent down the stream.</summary>
public abstract record LinkUpdate;
public sealed record LayoutUpdate(PanelLayout Layout) : LinkUpdate;
public sealed record SettingsUpdate(PanelSettings Settings) : LinkUpdate;

/// <summary>The panel's side of the link.</summary>
public sealed class CompanionClient(HttpClient http)
{
    public async Task<PairResponse> StartPairing(Uri companion, PairRequest request, CancellationToken ct = default)
    {
        // A sized body: the companion's small server reads Content-Length and doesn't take chunked bodies,
        // which is what PostAsJsonAsync sends.
        using var body = new StringContent(JsonSerializer.Serialize(request, LayoutJson.Options), Encoding.UTF8, "application/json");
        using var response = await http.PostAsync(new Uri(companion, PanelLink.PairPath), body, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<PairResponse>(LayoutJson.Options, ct)
               ?? throw new InvalidDataException("The companion sent an empty pairing answer.");
    }

    public async Task<PairResponse> CheckPairing(Uri companion, string requestId, CancellationToken ct = default)
    {
        using var response = await http.GetAsync(new Uri(companion, $"{PanelLink.PairPath}/{Uri.EscapeDataString(requestId)}"), ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<PairResponse>(LayoutJson.Options, ct)
               ?? throw new InvalidDataException("The companion sent an empty pairing answer.");
    }

    /// <summary>
    /// Each update the companion sends (on connect: the panel's settings, then the layout) until the stream ends. A stream
    /// that carries nothing, not even a ping, for three ping intervals is treated as dead.
    /// </summary>
    /// <exception cref="NotPairedException">The companion refused the token.</exception>
    public async IAsyncEnumerable<LinkUpdate> Follow(Uri companion, string token, Action<string>? problem = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(companion, PanelLink.EventsPath));
        request.Headers.Authorization = new("Bearer", token);
        request.Headers.Accept.ParseAdd("text/event-stream");

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized) throw new NotPairedException();
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var parser = new SseParser();
        while (true)
        {
            string? line;
            using (var idle = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                idle.CancelAfter(PanelLink.Ping * 3);
                try { line = await reader.ReadLineAsync(idle.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException("The companion stopped sending."); }
            }
            if (line is null) yield break;
            if (parser.Line(line) is not { } e) continue;

            LinkUpdate? update;
            try
            {
                update = e.Event switch
                {
                    PanelLink.LayoutEvent => new LayoutUpdate(LayoutJson.Deserialize(e.Data)),
                    PanelLink.SettingsEvent => new SettingsUpdate(
                        (JsonSerializer.Deserialize<PanelSettings>(e.Data, LayoutJson.Options) ?? new PanelSettings()).Normalised()),
                    _ => null, // from a newer companion: not for this build
                };
            }
            catch (Exception x) when (x is LayoutException or JsonException)
            {
                // Keep what was last good rather than dropping the link.
                problem?.Invoke(x.Message);
                continue;
            }
            if (update is not null) yield return update;
        }
    }
}
