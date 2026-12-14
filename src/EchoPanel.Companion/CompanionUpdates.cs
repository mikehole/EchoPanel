using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using EchoPanel.Core.Updates;
using Velopack;
using Velopack.Sources;

namespace EchoPanel.Companion;

/// <summary>
/// New releases of EchoPanel, from the repository's GitHub releases: whether one is newer than this
/// companion (checked at start and every 6 hours), updating the companion to it (Velopack downloads it
/// and restarts into it), and the Show app of any release, checked against the release's SHA256SUMS.txt.
/// Only a companion its Setup installed updates itself; any companion can fetch a release's Show app.
/// A debug build checks nothing on GitHub unless told: with <c>ECHOPANEL_RELEASES_DIR</c> set it uses
/// that folder instead (Velopack's files at the top, each release's Show apps and sums in <c>v1.0.&lt;n&gt;\</c>),
/// so updating can be tried without publishing anything.
/// </summary>
public sealed class CompanionUpdates
{
    public const string Repository = "https://github.com/mikehole/EchoPanel";
    public const string SumsAsset = "SHA256SUMS.txt";
    static readonly TimeSpan Every = TimeSpan.FromHours(6);

    static readonly HttpClient Http = CreateHttp();

    readonly string? localReleases;
    readonly UpdateManager? manager;
    UpdateInfo? info;

    public CompanionUpdates()
    {
#if DEBUG
        localReleases = Environment.GetEnvironmentVariable("ECHOPANEL_RELEASES_DIR") is { Length: > 0 } dir && Directory.Exists(dir) ? dir : null;
#endif
        try
        {
            if (localReleases is not null) manager = new UpdateManager(new SimpleFileSource(new DirectoryInfo(localReleases)));
            else if (!CompanionFiles.IsDebug) manager = new UpdateManager(new GithubSource(Repository, null, false));
        }
        catch (Exception e) { Debug.WriteLine($"Updates: no update manager: {e.Message}"); }
    }

    /// <summary>Where the companion keeps downloaded Show apps and the pending Show update.</summary>
    public static string Folder => CompanionFiles.File("updates");

    /// <summary>The Show update to carry out after restarting into a new companion.</summary>
    public static string PendingPath => Path.Combine(Folder, "pending.json");

    /// <summary>Whether this companion can update itself: installed by its Setup (a debug build only with a local folder of releases).</summary>
    public bool CanUpdateItself => manager is { IsInstalled: true };

    /// <summary>A release newer than this companion, once a check has found one.</summary>
    public ReleaseVersion? Available { get; private set; }

    /// <summary>What's new in <see cref="Available"/>, as written in the release (Markdown).</summary>
    public string? Notes { get; private set; }

    /// <summary>Why the last update didn't happen, for the Home page.</summary>
    public string? Problem { get; private set; }

    /// <summary>Downloading an update right now.</summary>
    public bool Busy { get; private set; }

    /// <summary>Looking for a newer release right now.</summary>
    public bool Checking { get; private set; }

    /// <summary>When the last check finished (local time), or null before the first.</summary>
    public DateTime? CheckedAt { get; private set; }

    /// <summary>Why the last check failed, or null.</summary>
    public string? CheckFailed { get; private set; }

    /// <summary>
    /// Whether this companion's own version was released, so its Show app can be installed from it. A
    /// companion built and installed locally usually wasn't, and then offers its Shows nothing.
    /// </summary>
    public bool OwnReleaseExists { get; private set; }

    public event Action? Changed;

    /// <summary>Checks now, and every 6 hours after, for as long as the app runs.</summary>
    public void Start(IDispatcher dispatcher)
    {
        if (!CanUpdateItself) return;
        _ = CheckAsync(CancellationToken.None);
        dispatcher.StartTimer(Every, () =>
        {
            _ = CheckAsync(CancellationToken.None);
            return true;
        });
    }

    /// <summary>
    /// Looks for a newer release, on a timer or when Check for updates is pressed. A failed check
    /// (offline, GitHub busy) only shows beside that button: the next one tries again.
    /// </summary>
    public async Task CheckAsync(CancellationToken ct)
    {
        if (!CanUpdateItself || Busy || Checking) return;
        Checking = true;
        Changed?.Invoke();
        try { await LookAsync(ct); }
        finally
        {
            Checking = false;
            CheckedAt = DateTime.Now;
            Changed?.Invoke();
        }
    }

    async Task LookAsync(CancellationToken ct)
    {
        if (!OwnReleaseExists && await ReleaseExistsAsync(CompanionFiles.Version, ct))
        {
            OwnReleaseExists = true;
            Changed?.Invoke();
        }
        try
        {
            var found = await manager!.CheckForUpdatesAsync();
            info = found;
            Available = found is not null && ReleaseVersion.TryParse(found.TargetFullRelease.Version.ToString(), out var v) && v > CompanionFiles.Version ? v : null;
            Notes = Available is null ? null : found!.TargetFullRelease.NotesMarkdown;
            CheckFailed = null;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Debug.WriteLine($"Updates: check failed: {e.Message}");
            CheckFailed = e.Message;
        }
    }

    /// <summary>
    /// The newest release, for a companion that can't update itself (a debug build updating its Shows),
    /// or null when it can't be found.
    /// </summary>
    async Task<bool> ReleaseExistsAsync(ReleaseVersion version, CancellationToken ct)
    {
        if (localReleases is not null) return Directory.Exists(Path.Combine(localReleases, version.Tag));
        try
        {
            using var response = await Http.GetAsync($"https://api.github.com/repos/mikehole/EchoPanel/releases/tags/{version.Tag}", ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return false;
        }
    }

    public async Task<ReleaseVersion?> LatestReleaseAsync(CancellationToken ct)
    {
        try
        {
            if (localReleases is not null)
            {
                var versions = Directory.EnumerateDirectories(localReleases)
                    .Select(d => ReleaseVersion.TryParse(Path.GetFileName(d), out var v) ? v : (ReleaseVersion?)null)
                    .OfType<ReleaseVersion>().ToList();
                return versions.Count == 0 ? null : versions.Max();
            }
            var latest = await Http.GetFromJsonAsync<GitHubRelease>("https://api.github.com/repos/mikehole/EchoPanel/releases/latest", ct);
            return ReleaseVersion.TryParse(latest?.TagName, out var version) ? version : null;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or System.Text.Json.JsonException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            Debug.WriteLine($"Updates: latest release unknown: {e.Message}");
            return null;
        }
    }

    sealed record GitHubRelease([property: JsonPropertyName("tag_name")] string? TagName);

    /// <summary>
    /// The Show app <paramref name="asset"/> of release <paramref name="version"/>, downloaded once into
    /// <c>updates\&lt;version&gt;\</c> and checked against that release's sums. Null when it can't be had,
    /// or doesn't match its sum (then nothing is kept).
    /// </summary>
    public async Task<string?> DownloadShowApkAsync(ReleaseVersion version, string asset, CancellationToken ct)
    {
        var folder = Path.Combine(Folder, version.ToString());
        var path = Path.Combine(folder, asset);
        try
        {
            Directory.CreateDirectory(folder);
            var sums = Sha256Sums.Parse(await FetchTextAsync(version, SumsAsset, ct));
            if (File.Exists(path) && Matches(sums, asset, path)) return path;

            var temp = path + ".download";
            await using (var target = File.Create(temp))
            await using (var source = await OpenAsync(version, asset, ct))
                await source.CopyToAsync(target, ct);
            if (!Matches(sums, asset, temp))
            {
                File.Delete(temp);
                Debug.WriteLine($"Updates: {asset} of {version} doesn't match its SHA-256; not used.");
                return null;
            }
            File.Move(temp, path, overwrite: true);
            return path;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            Debug.WriteLine($"Updates: couldn't download {asset} of {version}: {e.Message}");
            return null;
        }
    }

    static bool Matches(Sha256Sums sums, string asset, string path)
    {
        using var file = File.OpenRead(path);
        return sums.Verify(asset, file);
    }

    async Task<string> FetchTextAsync(ReleaseVersion version, string asset, CancellationToken ct)
    {
        using var reader = new StreamReader(await OpenAsync(version, asset, ct));
        return await reader.ReadToEndAsync(ct);
    }

    async Task<Stream> OpenAsync(ReleaseVersion version, string asset, CancellationToken ct)
    {
        if (localReleases is not null) return File.OpenRead(Path.Combine(localReleases, version.Tag, asset));
        var response = await Http.GetAsync($"{Repository}/releases/download/{version.Tag}/{asset}", HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStreamAsync(ct);
    }

    /// <summary>
    /// Updates the companion to <see cref="Available"/>: first fetches that release's Show apps for
    /// <paramref name="showAssets"/> (so the Shows can follow even if GitHub is unreachable after), notes
    /// the Show update to carry out after the restart, then has Velopack download the companion and
    /// restart into it. Nothing changes if any download fails.
    /// </summary>
    public async Task UpdateAsync(IEnumerable<string> showAssets, CancellationToken ct)
    {
        if (!CanUpdateItself || Busy || info is null || Available is not { } target) return;
        Busy = true;
        Problem = null;
        Changed?.Invoke();
        try
        {
            foreach (var asset in showAssets.Distinct())
                if (await DownloadShowApkAsync(target, asset, ct) is null)
                {
                    Problem = $"Couldn't download the Show app of EchoPanel {target}. Try again later.";
                    return;
                }
            new PendingShowUpdate(target).Save(PendingPath);
            await manager!.DownloadUpdatesAsync(info, null, ct);
            manager.ApplyUpdatesAndRestart(info.TargetFullRelease);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            PendingShowUpdate.Clear(PendingPath);
            Problem = $"Couldn't update to EchoPanel {target}: {e.Message}";
            Debug.WriteLine($"Updates: {Problem}");
        }
        finally
        {
            Busy = false;
            Changed?.Invoke();
        }
    }

    static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"EchoPanel-Companion/{CompanionFiles.Version}");
        return http;
    }
}
