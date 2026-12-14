using System.Net.Sockets;
using System.Security.Authentication;
using EchoPanel.Core;
using EchoPanel.Core.Link;

namespace EchoPanel.Panel;

public enum LinkState { Unpaired, Pairing, Paired }

/// <summary>
/// The panel's side of the link. Unpaired, it lists the companions it can see; pairing, it shows
/// the code the PC asks about; paired, it follows that companion's layout, wherever on the LAN the
/// companion turns up, until the companion forgets it. Everything goes over TLS: pairing learns the
/// companion's certificate, and after that the Show talks to nothing else. Runs on the main thread.
/// </summary>
public sealed class CompanionLink
{
    const string PanelIdKey = "link.panelId";
    const string CompanionIdKey = "link.companionId";
    const string CompanionNameKey = "link.companionName";
    const string TokenKey = "link.token";
    const string SettingsKey = "link.settings";
    const string FingerprintKey = "link.fingerprint";

    readonly CompanionFinder finder = new();
    readonly CompanionClient client;
    CancellationTokenSource? pairing;
    CancellationTokenSource? streaming;
    bool following;
    readonly LinkWatch watch = new();

    /// <summary>The paired companion's certificate fingerprint; read by the TLS check off the main thread.</summary>
    volatile string? pinned = Preferences.Get(FingerprintKey, null);

    public CompanionLink()
    {
        client = new(new HttpClient(LinkTls.Pinned(() => pinned))
        {
            Timeout = Timeout.InfiniteTimeSpan, // the layout stream stays open; each call sets its own limit
        });
    }

    public LinkState State { get; private set; }
    public IReadOnlyList<FoundCompanion> Companions => finder.Companions;
    public string? PairingWith { get; private set; }
    public string? Code { get; private set; }
    public string? Message { get; private set; }
    public string? CompanionName => Preferences.Get(CompanionNameKey, null);
    public bool Connected { get; private set; }

    /// <summary>Paired, and its PC hasn't been reached for <see cref="LinkWatch.LostAfter"/>: asleep, or reinstalled and gone.</summary>
    public bool Lost { get; private set; }

    /// <summary>The companion this Show is paired with, or null.</summary>
    public string? PairedCompanionId => IsPaired ? Preferences.Get(CompanionIdKey, null) : null;

    /// <summary>A companion seen on the network, by its id.</summary>
    public FoundCompanion? Find(string id) => finder.Find(id);

    /// <summary>A line for the pairing screen, shown while unpaired.</summary>
    public void Tell(string message)
    {
        if (State != LinkState.Unpaired) return;
        Message = message;
        Changed?.Invoke();
    }

    /// <summary>Forgets the PC it's paired with, so it can pair with another; the pairing screen opens.</summary>
    public void Forget()
    {
        if (!IsPaired) return;
        Unpair(null);
        Changed?.Invoke();
    }

    /// <summary>Anything above changed.</summary>
    public event Action? Changed;

    public event Action<PanelLayout>? LayoutReceived;
    public event Action<PanelSettings>? SettingsReceived;

    /// <summary>
    /// What things on the PC are doing (Zoom), by the widget or action id each is for. While the PC can't be
    /// reached, every one it last sent comes back as unavailable, so a Zoom tile never claims a state it can't know.
    /// </summary>
    public event Action<IReadOnlyDictionary<string, PcReading>>? PcReceived;

    IReadOnlyDictionary<string, PcReading> pc = new Dictionary<string, PcReading>();

    /// <summary>What the PC last said, as <see cref="PcReceived"/> gave it.</summary>
    public IReadOnlyDictionary<string, PcReading> Pc => pc;

    void SetPc(IReadOnlyDictionary<string, PcReading> readings)
    {
        pc = readings;
        PcReceived?.Invoke(readings);
    }

    /// <summary>Asks the PC to carry out what a tile uses; false if it couldn't be asked or said no.</summary>
    public async Task<bool> Run(string? uses)
    {
        if (uses is null || !IsPaired || finder.Find(Preferences.Get(CompanionIdKey, "")) is not { } companion) return false;
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var ran = await client.Run(companion.Address, Preferences.Get(TokenKey, "")!, uses, limit.Token);
            Android.Util.Log.Info("EchoPanel", $"PC run {uses}: {(ran ? "ok" : "refused")}");
            return ran;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or SocketException or OperationCanceledException or NotPairedException)
        {
            Android.Util.Log.Info("EchoPanel", $"PC run {uses}: {e.GetType().Name} {e.Message}");
            return false;
        }
    }

    /// <summary>How to reach Home Assistant, or null: stop and forget the token (also raised when unpaired).</summary>
    public event Action<HomeAssistantAccess?>? HomeAssistantReceived;

    /// <summary>This Show's EchoMuse credentials, or null: stop being an EchoMuse device, and forget them (also raised when unpaired).</summary>
    public event Action<EchoPanel.Core.EchoMuse.EchoMuseAccess?>? EchoMuseReceived;

    /// <summary>Asks the PC to type what was said, then press Enter if <paramref name="enter"/>; false if it couldn't be asked or said no.</summary>
    public async Task<bool> Type(string text, bool enter = false)
    {
        if (!IsPaired || finder.Find(Preferences.Get(CompanionIdKey, "")) is not { } companion) return false;
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            return await client.Type(companion.Address, Preferences.Get(TokenKey, "")!, text, enter, limit.Token);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or SocketException or OperationCanceledException or NotPairedException)
        {
            Android.Util.Log.Info("EchoPanel", $"PC type: {e.GetType().Name} {e.Message}");
            return false;
        }
    }

    /// <summary>The settings the companion last sent, kept so the Show starts with them when the PC is off.</summary>
    public static PanelSettings Settings
    {
        get
        {
            try
            {
                return Preferences.Get(SettingsKey, null) is { } json
                    ? (System.Text.Json.JsonSerializer.Deserialize<PanelSettings>(json, LayoutJson.Options) ?? new()).Normalised()
                    : new PanelSettings();
            }
            catch (System.Text.Json.JsonException) { return new PanelSettings(); }
        }
        private set => Preferences.Set(SettingsKey, System.Text.Json.JsonSerializer.Serialize(value, LayoutJson.Options));
    }

    internal static string PanelId
    {
        get
        {
            var id = Preferences.Get(PanelIdKey, null);
            if (id is null) Preferences.Set(PanelIdKey, id = Guid.NewGuid().ToString("N"));
            return id;
        }
    }

    static bool IsPaired => Preferences.ContainsKey(TokenKey) && Preferences.ContainsKey(CompanionIdKey) && Preferences.ContainsKey(FingerprintKey);

    void Unpair(string? message)
    {
        streaming?.Cancel(); // stop following the PC it was paired with
        Preferences.Remove(TokenKey);
        Preferences.Remove(CompanionIdKey);
        Preferences.Remove(CompanionNameKey);
        Preferences.Remove(FingerprintKey);
        pinned = null;
        State = LinkState.Unpaired;
        Message = message;
        HomeAssistantReceived?.Invoke(null);
        EchoMuseReceived?.Invoke(null);
        SetPc(new Dictionary<string, PcReading>());
        watch.Reset();
        Lost = false;
    }

    public void Start()
    {
        finder.Changed += () => MainThread.BeginInvokeOnMainThread(() => Changed?.Invoke());
        finder.Start();
        // Paired over plain HTTP by an older build: the token may have been seen, and the PC's certificate isn't known.
        if (Preferences.ContainsKey(TokenKey) && !Preferences.ContainsKey(FingerprintKey))
            Unpair($"The link to {CompanionName ?? "your PC"} is now encrypted. Pair again to keep getting its layout.");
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

        // Its own client: it takes whichever certificate the PC shows first, and only that one, until it is done.
        using var http = new HttpClient(LinkTls.Pairing(out var seen)) { Timeout = TimeSpan.FromSeconds(15) };
        var pairer = new CompanionClient(http);
        try
        {
            var started = await pairer.StartPairing(companion.Address, new PairRequest { PanelId = PanelId, Name = Settings.Name },
                () => seen.Fingerprint, cts.Token);
            Code = started.Code;
            Changed?.Invoke();

            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), cts.Token);
                var answer = await pairer.CheckPairing(companion.Address, started.RequestId, cts.Token);
                if (answer.Status == PairStatus.Pending) continue;
                if (answer is { Status: PairStatus.Approved, Token: { } token })
                {
                    Preferences.Set(CompanionIdKey, answer.CompanionId ?? companion.Id);
                    Preferences.Set(CompanionNameKey, answer.CompanionName ?? companion.Name);
                    Preferences.Set(FingerprintKey, started.Fingerprint);
                    pinned = started.Fingerprint;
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
        catch (PairingException e)
        {
            Message = e.Message;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or SocketException or System.Text.Json.JsonException
                                      or OperationCanceledException)
        {
            Message = $"Couldn't reach {companion.Name}. Is EchoPanel Companion running, and up to date?";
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
                    watch.Disconnected(DateTimeOffset.UtcNow);
                    UpdateLost();
                    // Not seen on the LAN yet, or switched off: keep drawing the last layout and look again.
                    await Task.Delay(TimeSpan.FromSeconds(3));
                    if (++failures % 10 == 0) finder.Restart();
                    continue;
                }

                // Not disposed: Unpair may cancel it at any time, and it holds no timer.
                var stream = streaming = new CancellationTokenSource();
                try
                {
                    await foreach (var update in client.Follow(companion.Address, Preferences.Get(TokenKey, "")!, ct: stream.Token))
                    {
                        if (stream.IsCancellationRequested) break; // forgotten: nothing more from that PC
                        failures = 0;
                        SetConnected(true);
                        switch (update)
                        {
                            case LayoutUpdate { Layout: var layout }:
                                LayoutReceived?.Invoke(layout);
                                break;
                            case SettingsUpdate { Settings: var settings }:
                                Settings = settings;
                                SettingsReceived?.Invoke(settings);
                                break;
                            case HomeAssistantUpdate { Access: var access }:
                                HomeAssistantReceived?.Invoke(access);
                                break;
                            case EchoMuseUpdate { Access: var access }:
                                EchoMuseReceived?.Invoke(access);
                                break;
                            case PcUpdate { Readings: var readings }:
                                SetPc(readings);
                                break;
                        }
                    }
                }
                catch (NotPairedException)
                {
                    Unpair($"{companion.Name} forgot this panel. Pair again to get its layout.");
                }
                catch (HttpRequestException e) when (e.InnerException is AuthenticationException)
                {
                    // Not the certificate it paired with: the PC's was replaced, or something else is answering.
                    // Pairing again needs a person at the PC to approve it, so there is nothing to lose by asking.
                    Unpair($"{companion.Name} answered with a different certificate, so this Show stopped trusting it. " +
                           "If EchoPanel Companion was reinstalled, pair again.");
                }
                catch (Exception e)
                {
                    // The PC went to sleep, the companion was closed, or its address changed: try again. Anything
                    // at all, as this loop ending would leave the Show unlinked until it restarts. A connect that
                    // runs past the handler's ConnectTimeout, for one, is a TaskCanceledException, not an HttpRequestException.
                    Android.Util.Log.Info("EchoPanel", $"link: {e.GetType().Name} {e.Message}");
                }
                SetConnected(false);
                if (!IsPaired) break;
                watch.Disconnected(DateTimeOffset.UtcNow);
                UpdateLost();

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

    void UpdateLost()
    {
        var lost = IsPaired && watch.IsLost(DateTimeOffset.UtcNow);
        if (lost == Lost) return;
        Lost = lost;
        Changed?.Invoke();
    }

    void SetConnected(bool connected)
    {
        if (connected)
        {
            watch.Connected();
            UpdateLost();
        }
        if (Connected == connected) return;
        Connected = connected;
        if (!connected && pc.Count > 0)
            SetPc(pc.ToDictionary(r => r.Key, _ => new PcReading { Available = false, Text = "PC offline" }));
        Changed?.Invoke();
    }
}
