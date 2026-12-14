using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using EchoPanel.Core.Adb;
using EchoPanel.Core.Link;
using EchoPanel.Core.Updates;

namespace EchoPanel.Companion;

/// <summary>A device found by Add a Show's search, labelled from what it said about itself.</summary>
public sealed record FoundDevice(string Address, int Port, DeviceKind Kind, string? Model, bool Allowed, bool PairedAlready);

/// <summary>Asks the person a question: title, text and the button that agrees. True when they agree.</summary>
public delegate Task<bool> Confirm(string title, string text, string accept);

/// <summary>
/// Add a Show: finds devices with adb over Wi-Fi on the PC's own network, without making any of them ask
/// to allow this PC (a quiet probe never offers the key), and installs EchoPanel on the one the person
/// picks or types: the release that matches this companion, as the Show's home screen, ready to pair.
/// </summary>
public sealed class ShowInstaller(
    Func<IReadOnlyList<PanelInfo>> panels,
    CompanionUpdates updates,
    ShowUpdater showUpdates,
    Func<CancellationToken, Task<ReleaseVersion?>> showTarget,
    Func<string?> companionId)
{
    const int Parallel = 64;
    static readonly TimeSpan SweepTimeout = TimeSpan.FromMilliseconds(800);
    static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(2);

    readonly SearchRun<FoundDevice> run = new();

    public IReadOnlyList<FoundDevice> Found => run.Items;
    public bool Searching { get; private set; }
    public string? Status { get; private set; }
    public bool Busy { get; private set; }

    /// <summary>Raised on any thread when what's found, the search or the status changes.</summary>
    public event Action? Changed;

    /// <summary>Searches the network again, stopping any search before.</summary>
    public async Task SearchAsync()
    {
        var token = run.Start();
        Searching = true;
        Changed?.Invoke();
        try
        {
            // One key for the whole search: loading it per device made 64 at once race to create it on a first run.
            using var key = AdbKeyStore.LoadOrCreate();
            var addresses = ShowInstallPlan.SweepAddresses(Adapters());
            await System.Threading.Tasks.Parallel.ForEachAsync(addresses,
                new ParallelOptions { MaxDegreeOfParallelism = Parallel, CancellationToken = token },
                async (address, ct) =>
                {
                    if (await ProbeAsync(address.ToString(), ShowInstallPlan.DefaultPort, key, ct) is { } found && run.Add(token, found.Address, found))
                        Changed?.Invoke();
                });
        }
        catch (OperationCanceledException) { }
        // The key file or this PC's adapters couldn't be read: say so, rather than "Nothing found".
        catch (Exception e) { Status = $"Couldn't search: {e.Message}"; }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                Searching = false;
                Changed?.Invoke();
            }
        }
    }

    /// <summary>Stops the search (leaving the page), keeping what it found.</summary>
    public void StopSearch()
    {
        run.Stop();
        Searching = false;
        Changed?.Invoke();
    }

    static IEnumerable<AdapterInfo> Adapters()
    {
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            IPInterfaceProperties properties;
            try { properties = adapter.GetIPProperties(); }
            catch (NetworkInformationException) { continue; }
            var gateway = properties.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
            foreach (var unicast in properties.UnicastAddresses.Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork))
                yield return new AdapterInfo(unicast.Address, unicast.PrefixLength, adapter.OperationalStatus == OperationalStatus.Up, gateway);
        }
    }

    async Task<FoundDevice?> ProbeAsync(string address, int port, System.Security.Cryptography.RSA key, CancellationToken ct)
    {
        using var tcp = new TcpClient { NoDelay = true };
        try
        {
            using (var connecting = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                connecting.CancelAfter(SweepTimeout);
                await tcp.ConnectAsync(address, port, connecting.Token);
            }
            if (await AdbConnection.ProbeAsync(tcp.GetStream(), key, ProbeTimeout, ct) is not { } probe) return null;
            var device = probe.Properties.GetValueOrDefault("ro.product.device");
            return new FoundDevice(address, port,
                probe.Allowed ? ShowInstallPlan.Kind(device, null) : DeviceKind.Other,
                probe.Properties.GetValueOrDefault("ro.product.model"), probe.Allowed, IsPaired(address));
        }
        // Nothing about one address may end the search: it just isn't listed.
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    bool IsPaired(string address) =>
        panels().Any(p => p.Address is { } a && IPAddress.TryParse(a, out var ip) && IPAddress.TryParse(address, out var other) &&
            (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).Equals(other));

    /// <summary>
    /// Installs EchoPanel on the device at <paramref name="host"/>:<paramref name="port"/>, asking through
    /// <paramref name="confirm"/> before installing on something that isn't a Show and before replacing an
    /// EchoPanel from another build. Reports through <see cref="Status"/>.
    /// </summary>
    public async Task InstallAsync(string host, int port, Confirm confirm, CancellationToken ct)
    {
        if (Busy) return;
        Busy = true;
        Set("Connecting…");
        try
        {
            await ShowAdb.Gate.RunAsync(c => InstallOneAsync(host, port, confirm, c), () => Set("Waiting for a Show update to finish…"), ct);
        }
        finally
        {
            Busy = false;
            Changed?.Invoke();
        }
    }

    async Task InstallOneAsync(string host, int port, Confirm confirm, CancellationToken ct)
    {
        Set("Connecting…");
        try
        {
            await using var session = await ShowAdb.OpenAsync(host, port, () => Set(ShowAdb.AllowText), ct);
            var device = session.Device;
            var address = session.RemoteAddress ?? host;
            var deviceName = (await device.GetPropertyAsync("ro.product.device", ct)).Trim();
            var abi = (await device.GetPropertyAsync("ro.product.cpu.abi", ct)).Trim();
            var kind = ShowInstallPlan.Kind(deviceName, abi);
            if (kind == DeviceKind.Other && !await confirm("Not an Echo Show 5",
                    $"This doesn't look like an Echo Show 5 (it says {(deviceName.Length > 0 ? deviceName : "nothing")}). " +
                    "Install EchoPanel on it anyway? It goes on as an ordinary app, not as its home screen.", "Install anyway"))
            {
                Set("Nothing was installed.");
                return;
            }

            if (await showTarget(ct) is not { } target)
            {
                Set("No release of EchoPanel to install from");
                return;
            }
            Set($"Downloading EchoPanel {target}…");
            if (await updates.DownloadShowApkAsync(target, ShowUpdatePlan.AssetFor(abi), ct) is not { } apk)
            {
                Set("No release of EchoPanel to install from");
                return;
            }
            uint? releaseSigner;
            await using (var file = File.OpenRead(apk)) releaseSigner = ApkSigner.SignerHash(file);

            var installed = await device.GetInstalledVersionCodeAsync(AdbDevice.Package, ct);
            var installedSigner = installed is null ? null : await device.GetInstalledSignerAsync(AdbDevice.Package, ct);
            var step = ShowInstallPlan.Decide(target, installed, installedSigner, releaseSigner);
            var paired = IsPaired(address);
            var replaced = false;

            if (step == InstallStep.Replace)
            {
                if (!await ReplaceAsync(device, confirm, ct)) return;
                replaced = true;
            }
            if (step != InstallStep.AlreadyHas)
            {
                Set($"Installing EchoPanel {target}…");
                var result = await InstallApkAsync(device, apk, ct);
                // A signer that couldn't be read beforehand shows up here instead.
                if (result.Outcome == InstallOutcome.SignatureMismatch && !replaced)
                {
                    if (!await ReplaceAsync(device, confirm, ct)) return;
                    replaced = true;
                    Set($"Installing EchoPanel {target}…");
                    result = await InstallApkAsync(device, apk, ct);
                }
                if (result.Outcome != InstallOutcome.Installed)
                {
                    Set($"Install failed: {result.Message}");
                    return;
                }
            }

            if (kind != DeviceKind.Other &&
                (await device.GetHomeActivityAsync(ct))?.StartsWith(AdbDevice.Package + "/", StringComparison.Ordinal) != true)
                await device.SetHomeActivityAsync(AdbDevice.MainActivity, ct);
            // Not paired with this PC: open it asking to pair with this one, which also gets a Show still
            // paired with a companion that's gone (reinstalled, say) out of waiting for it.
            var pairedBefore = paired;
            if (replaced) paired = false; // removing it removed its pairing too
            var offerId = paired ? null : companionId();
            var offered = offerId is not null;
            if (offerId is not null) await device.OfferPairingAsync(offerId, ct);
            else await device.StartActivityAsync(AdbDevice.MainActivity, ct);
            const string approve = "On the Show, tap Pair if it asks, then approve the code here.";

            var hint = kind == DeviceKind.EchoShow5;
            showUpdates.RememberInstalled(address, port, rootHintShown: hint);

            var text = kind == DeviceKind.Other
                ? (step == InstallStep.AlreadyHas ? "EchoPanel was already on it, and it's started." : "Installed and started, as an ordinary app.") +
                  (offered ? " " + approve : "")
                : step switch
                {
                    InstallStep.AlreadyHas when paired => $"This Show already has EchoPanel {installed}: it's its home screen again, and open.",
                    InstallStep.AlreadyHas when offered => $"EchoPanel {installed} was already on it, and it's open. {approve}",
                    InstallStep.AlreadyHas => $"EchoPanel {installed} was already on it, and it's open. On the Show, choose this PC to pair.",
                    InstallStep.Update when paired => $"Updated to EchoPanel {target}, keeping its pairing and settings.",
                    InstallStep.Update when offered => $"Updated to EchoPanel {target}, keeping its settings. {approve}",
                    InstallStep.Update => $"Updated to EchoPanel {target}, keeping its settings. If it isn't paired with this PC, choose this PC on the Show.",
                    _ when offered => $"Installed. {approve}",
                    _ => "Installed. On the Show, choose this PC to pair.",
                };
            if (replaced && pairedBefore) text += " Its old entry in Panels can be forgotten there.";
            if (hint) text += "\n\n" + ShowAdb.RootedHint;
            Set(text);
        }
        catch (ShowUnreachableException)
        {
            Set($"Can't reach adb on {host}:{port}. Check adb over Wi-Fi is on (setup guide, stage 4).");
        }
        catch (AdbAuthTimeoutException)
        {
            Set("Not allowed on the Show in time: choose it again to ask again.");
        }
        catch (UnauthorizedAccessException)
        {
            Set("The Show refused this PC's adb key.");
        }
        catch (AdbTimeoutException)
        {
            Set("The Show stopped answering. Try again.");
        }
        catch (Exception e) when (e is IOException or SocketException or InvalidDataException)
        {
            Debug.WriteLine($"Add a Show {host}:{port}: {e}");
            Set($"Lost the connection to the Show ({e.Message}).");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Never leave the view busy, or let an Install click take the companion down.
            Debug.WriteLine($"Add a Show {host}:{port}: {e}");
            Set($"Install failed: {e.Message}");
        }
    }

    async Task<bool> ReplaceAsync(AdbDevice device, Confirm confirm, CancellationToken ct)
    {
        if (!await confirm("Replace EchoPanel?",
                "EchoPanel on this Show came from another build. Replacing it removes it and its pairing and settings, " +
                "then installs the release. Replace it?", "Replace"))
        {
            Set("Left as it was: nothing was removed or installed.");
            return false;
        }
        Set("Removing the other build…");
        if (await device.UninstallAsync(AdbDevice.Package, ct)) return true;
        Set("Couldn't remove the other build from the Show.");
        return false;
    }

    static async Task<InstallResult> InstallApkAsync(AdbDevice device, string apk, CancellationToken ct)
    {
        await using var file = File.OpenRead(apk);
        return await device.InstallAsync(file, file.Length, ct);
    }

    void Set(string text)
    {
        Status = text;
        Changed?.Invoke();
    }
}
