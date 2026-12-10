using System.Text;
using Android.Content;
using Android.Net.Nsd;
using EchoPanel.Core.Link;

namespace EchoPanel.Panel;

/// <summary>A companion seen on the LAN: its id from the TXT record, which pairing remembers it by.</summary>
public sealed record FoundCompanion(string Id, string Name, Uri Address);

/// <summary>
/// Finds companions on the LAN with Android's own DNS-SD (NsdManager), keyed by the id in their
/// TXT record so a PC whose address changes is still the same companion. Android 11 resolves one
/// service at a time, so resolves queue behind each other.
/// </summary>
public sealed class CompanionFinder
{
    readonly NsdManager nsd = (NsdManager)global::Android.App.Application.Context.GetSystemService(Context.NsdService)!;
    readonly Lock gate = new();
    readonly Dictionary<string, FoundCompanion> byId = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> idByServiceName = new(StringComparer.Ordinal);
    readonly SemaphoreSlim resolving = new(1, 1);
    DiscoveryListener? listener;

    /// <summary>The list changed. Raised on whatever thread Android reports on.</summary>
    public event Action? Changed;

#if EMULATOR
    // emulator.ps1's builds: mDNS doesn't cross the emulator's NAT, but 10.0.2.2 is always the PC running
    // it. So the debug companion on that PC (its own port, beside an installed one) is listed as found from
    // the start, and whichever id pairing learns for it is found there too. The certificate is still
    // pinned at pairing, as on a Show.
    static readonly Uri EmulatorHost = new($"https://10.0.2.2:{PanelLink.DebugPort}/");

    public IReadOnlyList<FoundCompanion> Companions => [new("emulator-host", "This PC (debug companion)", EmulatorHost)];

    public FoundCompanion? Find(string id) => string.IsNullOrEmpty(id) ? null : new(id, "your PC", EmulatorHost);
#else
    public IReadOnlyList<FoundCompanion> Companions
    {
        get { lock (gate) return byId.Values.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList(); }
    }

    public FoundCompanion? Find(string id)
    {
        lock (gate) return byId.GetValueOrDefault(id);
    }
#endif

    public void Start()
    {
        DiscoveryListener l;
        lock (gate)
        {
            if (listener is not null) return;
            listener = l = new DiscoveryListener(this);
        }
        nsd.DiscoverServices(PanelLink.ServiceType, NsdProtocol.DnsSd, l);
    }

    public void Stop()
    {
        DiscoveryListener? l;
        lock (gate) { l = listener; listener = null; }
        if (l is null) return;
        try { nsd.StopServiceDiscovery(l); }
        catch (Java.Lang.IllegalArgumentException) { /* already stopped */ }
    }

    /// <summary>Looks again from scratch: what was found stays until it is found at a new address.</summary>
    public void Restart()
    {
        Stop();
        Start();
    }

    async void OnFound(NsdServiceInfo info)
    {
        await resolving.WaitAsync();
        try
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var done = new TaskCompletionSource<NsdServiceInfo?>(TaskCreationOptions.RunContinuationsAsynchronously);
                nsd.ResolveService(info, new ResolveListener(done));
                NsdServiceInfo? resolved;
                try { resolved = await done.Task.WaitAsync(TimeSpan.FromSeconds(10)); }
                catch (TimeoutException) { resolved = null; }
                if (resolved is not null) { Add(resolved); return; }
                await Task.Delay(500 * (attempt + 1));
            }
        }
        finally
        {
            resolving.Release();
        }
    }

    void Add(NsdServiceInfo info)
    {
        var attributes = info.Attributes;
        string? Text(string key) =>
            attributes is not null && attributes.TryGetValue(key, out var value) && value is not null ? Encoding.UTF8.GetString(value) : null;

        var id = Text(PanelLink.IdKey);
        var host = info.Host?.HostAddress;
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(host)) return;
        if (host.Contains(':')) host = $"[{host.Split('%')[0]}]";

        var companion = new FoundCompanion(id, Text(PanelLink.NameKey) ?? info.ServiceName ?? "PC", new Uri($"https://{host}:{info.Port}/"));
        lock (gate)
        {
            byId[id] = companion;
            idByServiceName[info.ServiceName ?? id] = id;
        }
        Changed?.Invoke();
    }

    void OnLost(NsdServiceInfo info)
    {
        lock (gate)
        {
            if (info.ServiceName is not { } name || !idByServiceName.Remove(name, out var id)) return;
            byId.Remove(id);
        }
        Changed?.Invoke();
    }

    void OnDiscoveryFailed()
    {
        lock (gate) listener = null;
    }

    sealed class DiscoveryListener(CompanionFinder finder) : Java.Lang.Object, NsdManager.IDiscoveryListener
    {
        public void OnDiscoveryStarted(string? serviceType) { }
        public void OnDiscoveryStopped(string? serviceType) { }
        public void OnServiceFound(NsdServiceInfo? serviceInfo) { if (serviceInfo is not null) finder.OnFound(serviceInfo); }
        public void OnServiceLost(NsdServiceInfo? serviceInfo) { if (serviceInfo is not null) finder.OnLost(serviceInfo); }
        public void OnStartDiscoveryFailed(string? serviceType, NsdFailure errorCode) => finder.OnDiscoveryFailed();
        public void OnStopDiscoveryFailed(string? serviceType, NsdFailure errorCode) { }
    }

    sealed class ResolveListener(TaskCompletionSource<NsdServiceInfo?> done) : Java.Lang.Object, NsdManager.IResolveListener
    {
        public void OnResolveFailed(NsdServiceInfo? serviceInfo, NsdFailure errorCode) => done.TrySetResult(null);
        public void OnServiceResolved(NsdServiceInfo? serviceInfo) => done.TrySetResult(serviceInfo);
    }
}
