using System.Net.Sockets;
using EchoPanel.Core;
using EchoPanel.Core.Link;

namespace EchoPanel.Panel;

public enum LinkState { Unpaired, Pairing, Paired }

/// <summary>
/// The panel's side of the link. Unpaired, it lists the companions it can see; pairing, it shows
/// the code the PC asks about; paired, it follows that companion's layout, wherever on the LAN the
/// companion turns up, until the companion forgets it. Runs on the main thread.
/// </summary>
public sealed class CompanionLink
{
    const string PanelIdKey = "link.panelId";
    const string CompanionIdKey = "link.companionId";
    const string CompanionNameKey = "link.companionName";
    const string TokenKey = "link.token";
    const string PanelName = "Echo Show";

    readonly CompanionFinder finder = new();
    readonly CompanionClient client = new(new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(5) })
    {
        Timeout = Timeout.InfiniteTimeSpan, // the layout stream stays open; each call sets its own limit
    });
    CancellationTokenSource? pairing;
    bool following;

    public LinkState State { get; private set; }
    public IReadOnlyList<FoundCompanion> Companions => finder.Companions;
    public string? PairingWith { get; private set; }
    public string? Code { get; private set; }
    public string? Message { get; private set; }
    public string? CompanionName => Preferences.Get(CompanionNameKey, null);
    public bool Connected { get; private set; }

    /// <summary>Anything above changed.</summary>
    public event Action? Changed;

    public event Action<PanelLayout>? LayoutReceived;

    static string PanelId
    {
        get
        {
            var id = Preferences.Get(PanelIdKey, null);
            if (id is null) Preferences.Set(PanelIdKey, id = Guid.NewGuid().ToString("N"));
            return id;
        }
    }

    static bool IsPaired => Preferences.ContainsKey(TokenKey) && Preferences.ContainsKey(CompanionIdKey);

    public void Start()
    {
        finder.Changed += () => MainThread.BeginInvokeOnMainThread(() => Changed?.Invoke());
        finder.Start();
        State = IsPaired ? LinkState.Paired : LinkState.Unpaired;
        if (State == LinkState.Paired) _ = Follow();
        Changed?.Invoke();
    }

    public async void Pair(FoundCompanion companion)
    {
        pairing?.Cancel();
        var cts = pairing = new CancellationTokenSource(PanelLink.PairingLifetime + TimeSpan.FromSeconds(10));
        State = LinkState.Pairing;
        PairingWith = companion.Name;
        Code = null;
        Message = null;
        Changed?.Invoke();

        try
        {
            var started = await client.StartPairing(companion.Address, new PairRequest { PanelId = PanelId, Name = PanelName }, cts.Token);
            Code = started.Code;
            Changed?.Invoke();

            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), cts.Token);
                var answer = await client.CheckPairing(companion.Address, started.RequestId, cts.Token);
                if (answer.Status == PairStatus.Pending) continue;
                if (answer is { Status: PairStatus.Approved, Token: { } token })
                {
                    Preferences.Set(CompanionIdKey, answer.CompanionId ?? companion.Id);
                    Preferences.Set(CompanionNameKey, answer.CompanionName ?? companion.Name);
                    Preferences.Set(TokenKey, token);
                    State = LinkState.Paired;
                    Code = null;
                    Changed?.Invoke();
                    _ = Follow();
                    return;
                }
                Message = answer.Status == PairStatus.Refused
                    ? $"{companion.Name} didn't pair. Try again if that was a mistake."
                    : "The request ran out of time. Try again.";
                break;
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // Cancelled on the Show, or it ran past the companion's own limit.
        }
        catch (Exception e) when (e is HttpRequestException or IOException or SocketException or System.Text.Json.JsonException)
        {
            Message = $"Couldn't reach {companion.Name}. Is EchoPanel Companion running?";
        }

        if (cts != pairing) return; // a newer attempt has taken over
        State = LinkState.Unpaired;
        Code = null;
        Changed?.Invoke();
    }

    public void CancelPairing()
    {
        pairing?.Cancel();
        State = LinkState.Unpaired;
        Code = null;
        Message = null;
        Changed?.Invoke();
    }

    async Task Follow()
    {
        if (following) return;
        following = true;
        var failures = 0;
        try
        {
            while (IsPaired)
            {
                var companion = finder.Find(Preferences.Get(CompanionIdKey, ""));
                if (companion is null)
                {
                    // Not seen on the LAN yet, or switched off: keep drawing the last layout and look again.
                    await Task.Delay(TimeSpan.FromSeconds(3));
                    if (++failures % 10 == 0) finder.Restart();
                    continue;
                }

                try
                {
                    await foreach (var layout in client.Follow(companion.Address, Preferences.Get(TokenKey, "")!))
                    {
                        failures = 0;
                        SetConnected(true);
                        LayoutReceived?.Invoke(layout);
                    }
                }
                catch (NotPairedException)
                {
                    Preferences.Remove(TokenKey);
                    Preferences.Remove(CompanionIdKey);
                    Preferences.Remove(CompanionNameKey);
                    State = LinkState.Unpaired;
                    Message = $"{companion.Name} forgot this panel. Pair again to get its layout.";
                }
                catch (Exception e) when (e is HttpRequestException or IOException or SocketException or TimeoutException)
                {
                    // The PC went to sleep, the companion was closed, or its address changed.
                }
                SetConnected(false);
                if (!IsPaired) break;

                failures++;
                if (failures >= 2) finder.Restart();
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, 3 * failures)));
            }
        }
        finally
        {
            following = false;
            Changed?.Invoke();
        }
    }

    void SetConnected(bool connected)
    {
        if (Connected == connected) return;
        Connected = connected;
        Changed?.Invoke();
    }
}
