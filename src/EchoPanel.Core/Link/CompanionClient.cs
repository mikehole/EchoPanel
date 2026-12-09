using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace EchoPanel.Core.Link;

/// <summary>The companion refused the panel's token: it was forgotten, or paired again elsewhere.</summary>
public sealed class NotPairedException() : Exception("The companion doesn't know this panel any more.");

/// <summary>
/// Pairing couldn't be trusted: the companion's number isn't the one it committed to for the
/// certificate the panel saw, so something on the network may be in between.
/// </summary>
public sealed class PairingException(string message) : Exception(message);

/// <summary>A pairing under way: the code to show, and the certificate it was worked out from.</summary>
public sealed record PairingStarted(string RequestId, string Code, string Fingerprint);

/// <summary>Something the companion sent down the stream.</summary>
public abstract record LinkUpdate;
public sealed record LayoutUpdate(PanelLayout Layout) : LinkUpdate;
public sealed record SettingsUpdate(PanelSettings Settings) : LinkUpdate;

/// <summary>What things on the PC are doing now, by the id of the widget or action each is for.</summary>
public sealed record PcUpdate(IReadOnlyDictionary<string, PcReading> Readings) : LinkUpdate;

/// <summary>How to reach Home Assistant, or null: stop, and forget the token.</summary>
public sealed record HomeAssistantUpdate(HomeAssistantAccess? Access) : LinkUpdate;

/// <summary>This panel's EchoMuse credentials, or null: it isn't to be an EchoMuse device (disconnect, and forget them).</summary>
public sealed record EchoMuseUpdate(EchoMuse.EchoMuseAccess? Access) : LinkUpdate;

/// <summary>
/// The panel's side of the link. Its <see cref="HttpClient"/> decides which certificate to accept:
/// <see cref="LinkTls.Pairing"/> while pairing, <see cref="LinkTls.Pinned"/> after.
/// </summary>
public sealed class CompanionClient(HttpClient http)
{
    /// <summary>
    /// Asks to pair and works out the code with the companion: it commits to its number, hears the
    /// panel's, then reveals its own, which must match the commitment for the certificate
    /// <paramref name="fingerprint"/> says this connection is using.
    /// </summary>
    /// <exception cref="PairingException">The companion's answer doesn't match what it committed to.</exception>
    public async Task<PairingStarted> StartPairing(Uri companion, PairRequest request, Func<string?> fingerprint, CancellationToken ct = default)
    {
        var started = await Post(new Uri(companion, PanelLink.PairPath), request, ct);
        var mine = PairingCode.NewNonce();
        var revealed = await Post(
            new Uri(companion, $"{PanelLink.PairPath}/{Uri.EscapeDataString(started.RequestId)}/{PanelLink.NonceSegment}"),
            new PairNonce { Nonce = mine }, ct);

        if (fingerprint() is not { } seen || revealed.Nonce is not { } theirs || !PairingCode.Matches(started.Commitment, seen, theirs))
            throw new PairingException("The PC's answer didn't match the certificate it showed, so this Show didn't pair. " +
                                       "Something on the network may be in the way.");
        return new PairingStarted(started.RequestId, PairingCode.Code(seen, theirs, mine), seen);
    }

    async Task<PairResponse> Post<T>(Uri uri, T json, CancellationToken ct)
    {
        // A sized body: the companion's small server reads Content-Length and doesn't take chunked bodies,
        // which is what PostAsJsonAsync sends.
        using var body = new StringContent(JsonSerializer.Serialize(json, LayoutJson.Options), Encoding.UTF8, "application/json");
        using var response = await http.PostAsync(uri, body, ct);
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

    /// <summary>Asks the companion to carry out what a tile uses; false if it doesn't know it.</summary>
    /// <exception cref="NotPairedException">The companion refused the token.</exception>
    public async Task<bool> Run(Uri companion, string token, string uses, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(companion, PanelLink.RunPath));
        request.Headers.Authorization = new("Bearer", token);
        request.Content = new StringContent(JsonSerializer.Serialize(new RunRequest { Uses = uses }, LayoutJson.Options), Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized) throw new NotPairedException();
        if (response.StatusCode == HttpStatusCode.NotFound) return false;
        response.EnsureSuccessStatusCode();
        return true;
    }

    /// <summary>Asks the companion to type <paramref name="text"/> on the PC, then press Enter if <paramref name="enter"/>; false if it couldn't.</summary>
    /// <exception cref="NotPairedException">The companion refused the token.</exception>
    public async Task<bool> Type(Uri companion, string token, string text, bool enter = false, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(companion, PanelLink.TypePath));
        request.Headers.Authorization = new("Bearer", token);
        request.Content = new StringContent(JsonSerializer.Serialize(new TypeRequest { Text = text, Enter = enter }, LayoutJson.Options), Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized) throw new NotPairedException();
        if (!response.IsSuccessStatusCode) return false;
        return true;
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
                    PanelLink.HomeAssistantEvent => new HomeAssistantUpdate(
                        JsonSerializer.Deserialize<HomeAssistantAccess>(e.Data, LayoutJson.Options)),
                    PanelLink.EchoMuseEvent => new EchoMuseUpdate(
                        JsonSerializer.Deserialize<EchoMuse.EchoMuseAccess>(e.Data, LayoutJson.Options)),
                    PanelLink.PcEvent => new PcUpdate(
                        JsonSerializer.Deserialize<Dictionary<string, PcReading>>(e.Data, LayoutJson.Options) ?? []),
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
