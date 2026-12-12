using System.Diagnostics;
using System.Net.Sockets;
using System.Text.Json;
using EchoPanel.Core.Adb;
using EchoPanel.Core.Link;
using EchoPanel.Core.Updates;

namespace EchoPanel.Companion;

/// <summary>What one Show's update is doing, for the Home and Panels pages.</summary>
public sealed record ShowUpdateStatus(string Text, bool Busy);

/// <summary>
/// Updates the Show app on paired Shows over adb on the network, one Show at a time: connects to the
/// address the Show links from, reads its processor and installed build, and installs the release's Show
/// app over the installed one (keeping its data, so its pairing and Home Assistant access), never an
/// older build over a newer one. EchoPanel stays the Show's home screen and is started again.
/// What it learns of each Show (its adb port, processor and build, and whether its app was signed
/// elsewhere) is kept in <c>show-updates.json</c>.
/// </summary>
public sealed class ShowUpdater(Func<IReadOnlyList<PanelInfo>> panels, CompanionUpdates updates)
{
    public const int DefaultAdbPort = 5555;
    const string MismatchText = "Installed from another PC's build: update it with that PC, or reinstall by hand";
    static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
    static readonly TimeSpan AllowTimeout = TimeSpan.FromMinutes(2);

    sealed class Record
    {
        public int AdbPort { get; set; } = DefaultAdbPort;
        public string? Abi { get; set; }
        public int? Installed { get; set; }
        public bool SignatureMismatch { get; set; }
        /// <summary>The build a failed update was for, tried again when the Show next connects.</summary>
        public int? Retry { get; set; }
    }

    static string FilePath => CompanionFiles.File("show-updates.json");

    readonly Dictionary<string, Record> records = Load();
    readonly Dictionary<string, ShowUpdateStatus> status = [];
    readonly SemaphoreSlim oneAtATime = new(1, 1);

    public IReadOnlyDictionary<string, ShowUpdateStatus> Status => status;

    public event Action? Changed;

    public int AdbPort(string panelId) => records.TryGetValue(panelId, out var r) ? r.AdbPort : DefaultAdbPort;

    public void SetAdbPort(string panelId, int port)
    {
        if (port is < 1 or > 65535) return;
        RecordFor(panelId).AdbPort = port;
        Save();
    }

    /// <summary>The build last read from the Show, or null until the companion has been to it over adb.</summary>
    public int? InstalledBuild(string panelId) => records.TryGetValue(panelId, out var r) ? r.Installed : null;

    /// <summary>Whether the Show is known to have an older build than <paramref name="target"/>, and could take it.</summary>
    public bool IsOutOfDate(string panelId, ReleaseVersion target) =>
        records.TryGetValue(panelId, out var r) && !r.SignatureMismatch && r.Installed is { } installed && installed < target.Build;

    /// <summary>The build a failed update should be tried again with, if any.</summary>
    public ReleaseVersion? RetryTarget(string panelId) =>
        records.TryGetValue(panelId, out var r) && r.Retry is { } build ? new ReleaseVersion(build) : null;

    /// <summary>Whether every paired Show has <paramref name="target"/> or newer, or can't take it (signed elsewhere).</summary>
    public bool AllHave(ReleaseVersion target) =>
        panels().Where(p => !p.NeedsPairing).All(p =>
            records.TryGetValue(p.Id, out var r) && (r.SignatureMismatch || r.Installed >= target.Build));

    /// <summary>The release's Show apps the paired Shows need; both until a Show's processor is known.</summary>
    public IReadOnlyList<string> AssetsNeeded()
    {
        var known = panels().Select(p => records.TryGetValue(p.Id, out var r) ? r.Abi : null).ToList();
        if (known.Count == 0 || known.Any(a => a is null)) return [ShowUpdatePlan.ArmAsset, ShowUpdatePlan.X64Asset];
        return known.Select(ShowUpdatePlan.AssetFor).Distinct().ToList();
    }

    /// <summary>Updates every connected Show to <paramref name="target"/>, one after another.</summary>
    public async Task UpdateAllAsync(ReleaseVersion target, CancellationToken ct)
    {
        foreach (var panel in panels().Where(p => p.Connected && !p.NeedsPairing).ToList())
            await UpdateAsync(panel.Id, target, ct);
    }

    /// <param name="byHand">Update was pressed: a Show marked as signed elsewhere is tried again.</param>
    public async Task UpdateAsync(string panelId, ReleaseVersion target, CancellationToken ct, bool byHand = false)
    {
        await oneAtATime.WaitAsync(ct);
        try { await UpdateOneAsync(panelId, target, byHand, ct); }
        finally
        {
            Save();
            oneAtATime.Release();
        }
    }

    async Task UpdateOneAsync(string panelId, ReleaseVersion target, bool byHand, CancellationToken ct)
    {
        var record = RecordFor(panelId);
        if (!ShowUpdatePlan.WorthTrying(record.SignatureMismatch, byHand))
        {
            Set(panelId, MismatchText);
            return;
        }
        if (panels().FirstOrDefault(p => p.Id == panelId) is not { Connected: true, Address: { } address })
        {
            Fail(panelId, record, target, "Not connected: it's updated when it next connects");
            return;
        }

        Set(panelId, "Connecting…", busy: true);
        using var tcp = new TcpClient { NoDelay = true };
        // A Show that loses power mid-update sends nothing more: keepalive notices within a minute or so,
        // the adb connection's silence limit in any case.
        tcp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        tcp.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 30);
        tcp.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 5);
        try
        {
            using var connecting = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connecting.CancelAfter(ConnectTimeout);
            await tcp.ConnectAsync(address, record.AdbPort, connecting.Token);
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            Fail(panelId, record, target, $"Can't reach adb on {address}:{record.AdbPort}");
            return;
        }

        try
        {
            using var key = AdbKeyStore.LoadOrCreate();
            await using var adb = await AdbConnection.ConnectAsync(tcp.GetStream(), key, AdbKeyStore.Name, AllowTimeout,
                () => Set(panelId, "Accept on the Show: tick Always allow, then Allow", busy: true), ct);
            var device = new AdbDevice(adb);

            record.Abi = (await device.GetPropertyAsync("ro.product.cpu.abi", ct)).Trim();
            record.Installed = await device.GetInstalledVersionCodeAsync(AdbDevice.Package, ct);
            if (ShowUpdatePlan.Decide(target, true, record.Installed, record.Abi, false) == ShowAction.UpToDate)
            {
                record.Retry = null;
                // Checked by hand and nothing to do: whatever was signed elsewhere may have been put right.
                if (byHand) record.SignatureMismatch = false;
                Set(panelId, "Up to date");
                return;
            }

            Set(panelId, $"Downloading EchoPanel {target}…", busy: true);
            var apk = await updates.DownloadShowApkAsync(target, ShowUpdatePlan.AssetFor(record.Abi), ct);
            if (ShowUpdatePlan.Decide(target, apk is not null, record.Installed, record.Abi, false) == ShowAction.NoRelease)
            {
                // Not retried on reconnect: a missing release won't appear by reconnecting (a companion built locally).
                Fail(panelId, record, target, $"No release of EchoPanel {target} to install from", retry: false);
                return;
            }

            Set(panelId, $"Updating to {target}…", busy: true);
            InstallResult result;
            await using (var file = File.OpenRead(apk!))
                result = await device.InstallAsync(file, file.Length, ct);

            switch (result.Outcome)
            {
                case InstallOutcome.Installed:
                    record.Installed = target.Build;
                    record.Retry = null;
                    record.SignatureMismatch = false;
                    // Stay the Show's home screen, whatever the install did to Android's choice.
                    if ((await device.GetHomeActivityAsync(ct))?.StartsWith(AdbDevice.Package + "/", StringComparison.Ordinal) != true)
                        await device.SetHomeActivityAsync(AdbDevice.MainActivity, ct);
                    await device.StartActivityAsync(AdbDevice.MainActivity, ct);
                    Set(panelId, $"Updated to {target}");
                    break;
                case InstallOutcome.SignatureMismatch:
                    record.SignatureMismatch = true;
                    record.Retry = null;
                    Set(panelId, MismatchText);
                    break;
                default:
                    Fail(panelId, record, target, $"Update failed: {result.Message}");
                    break;
            }
        }
        catch (AdbAuthTimeoutException)
        {
            Fail(panelId, record, target, "Not allowed on the Show in time: press Update to ask again");
        }
        catch (UnauthorizedAccessException)
        {
            Fail(panelId, record, target, "The Show refused this PC's adb key");
        }
        catch (AdbTimeoutException)
        {
            Fail(panelId, record, target, "Update failed: the Show stopped answering. It's tried again when it reconnects");
        }
        catch (Exception e) when (e is IOException or SocketException or InvalidDataException)
        {
            Debug.WriteLine($"Show update {panelId}: {e}");
            Fail(panelId, record, target, $"Update failed: lost the connection to the Show ({e.Message})");
        }
        catch (Exception e)
        {
            // Never leave a Show marked busy, or let an Update click take the companion down.
            Debug.WriteLine($"Show update {panelId}: {e}");
            Fail(panelId, record, target, $"Update failed: {e.Message}");
        }
    }

    void Fail(string panelId, Record record, ReleaseVersion target, string text, bool retry = true)
    {
        record.Retry = retry ? target.Build : null;
        Set(panelId, text);
    }

    void Set(string panelId, string text, bool busy = false)
    {
        status[panelId] = new ShowUpdateStatus(text, busy);
        Changed?.Invoke();
    }

    Record RecordFor(string panelId)
    {
        if (!records.TryGetValue(panelId, out var record)) records[panelId] = record = new Record();
        return record;
    }

    static Dictionary<string, Record> Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Dictionary<string, Record>>(File.ReadAllText(FilePath)) ?? [];
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
        return [];
    }

    void Save()
    {
        try
        {
            Directory.CreateDirectory(CompanionFiles.Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(records, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Debug.WriteLine($"Couldn't save {FilePath}: {e.Message}"); }
    }
}
