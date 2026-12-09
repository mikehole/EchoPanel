using System.Text.Json;
using EchoPanel.Core;
using EchoPanel.Core.EchoMuse;
using EchoPanel.Core.HomeAssistant;

namespace EchoPanel.Companion;

/// <summary>
/// Each Show's EchoMuse credentials: fetched from the EchoMuse controller through Home Assistant, as the
/// companion's own Home Assistant user (<see cref="EchoMuseProvisioning"/>), kept here with the link token
/// readable only by this Windows user, and sent to that Show alone. Fetching a Show's credentials adds it
/// to EchoMuse as a pending device, which someone approves in the EchoMuse dashboard like a new Dot.
/// </summary>
public sealed class EchoMuseLink
{
    sealed record Saved
    {
        public IReadOnlyList<ShowCredentials> Shows { get; init; } = [];
    }

    sealed record ShowCredentials
    {
        public required string PanelId { get; init; }
        /// <summary>The Home Assistant they were fetched through: another one means another controller.</summary>
        public required Uri HomeAssistant { get; init; }
        /// <summary>The access, with the token protected.</summary>
        public required EchoMuseAccess Access { get; init; }
    }

    readonly string path;
    readonly HttpClient ingress = new(new SocketsHttpHandler { UseCookies = false }) { Timeout = TimeSpan.FromSeconds(20) };
    Saved saved;
    bool syncing, syncAgain;

    public EchoMuseLink(string path)
    {
        this.path = path;
        saved = Load();
    }

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EchoPanel", "echomuse.json");

    public event EventHandler? Changed;

    /// <summary>Why the last fetch failed, for a person; null when it didn't.</summary>
    public string? Problem { get; private set; }

    /// <summary>How many Shows have their credentials.</summary>
    public int ShowCount => saved.Shows.Count;

    /// <summary>The controller's device link the Shows were given, if any: "192.0.2.40:8770".</summary>
    public string? Controller => saved.Shows.FirstOrDefault() is { } s ? $"{s.Access.Host}:{s.Access.TlsPort}" : null;

    public bool HasCredentials(string panelId) => saved.Shows.Any(s => s.PanelId == panelId);

    /// <summary>The credentials to send to a Show, with its token readable; null if it has none.</summary>
    public EchoMuseAccess? AccessFor(string panelId) =>
        saved.Shows.FirstOrDefault(s => s.PanelId == panelId) is { } show && HomeAssistantLink.Unprotected(show.Access.Token) is { } token
            ? show.Access with { Token = token }
            : null;

    /// <summary>
    /// Fetches credentials for each Show in <paramref name="panelIds"/> that has none, and forgets those of
    /// Shows no longer there or fetched through another Home Assistant. Returns whether any changed.
    /// </summary>
    public async Task<bool> Sync(IReadOnlyList<string> panelIds, HomeAssistantLink homeAssistant)
    {
        if (syncing) { syncAgain = true; return false; }
        syncing = true;
        var changed = false;
        try
        {
            do
            {
                syncAgain = false;
                changed |= await SyncOnce(panelIds, homeAssistant);
            } while (syncAgain);
        }
        finally { syncing = false; }
        if (changed) Raise();
        return changed;
    }

    async Task<bool> SyncOnce(IReadOnlyList<string> panelIds, HomeAssistantLink homeAssistant)
    {
        var wanted = panelIds.ToHashSet(StringComparer.Ordinal);
        var keep = saved.Shows.Where(s => wanted.Contains(s.PanelId) && (homeAssistant.Address is null || s.HomeAssistant == homeAssistant.Address)).ToList();
        var changed = keep.Count != saved.Shows.Count;
        if (changed)
        {
            saved = saved with { Shows = keep };
            Save();
        }

        var missing = panelIds.Where(id => !HasCredentials(id)).ToList();
        if (missing.Count == 0 || homeAssistant.Status != HomeAssistantLink.State.Connected) return changed;
        try
        {
            await homeAssistant.WithSocket(async (socket, address) =>
            {
                foreach (var id in missing)
                {
                    var access = await EchoMuseProvisioning.Fetch(EchoMuseProvisioning.Over(socket), ingress, address, EchoMuseAccess.DeviceIdFor(id));
                    saved = saved with
                    {
                        Shows = [.. saved.Shows.Where(s => s.PanelId != id),
                            new ShowCredentials { PanelId = id, HomeAssistant = address, Access = access with { Token = HomeAssistantLink.Protect(access.Token) } }],
                    };
                    Save();
                    changed = true;
                }
                return true;
            });
            if (Problem is not null) { Problem = null; changed = true; }
        }
        catch (Exception e) when (e is EchoMuseSetupException or HaException or HttpRequestException or TaskCanceledException)
        {
            var problem = $"Couldn't get the Shows into EchoMuse: {e.Message}";
            if (problem != Problem) { Problem = problem; Raise(); }
        }
        return changed;
    }

    /// <summary>Forgets every Show's credentials, so the next sync fetches them again (after a Show was removed in EchoMuse).</summary>
    public void Forget()
    {
        saved = new Saved();
        Problem = null;
        Save();
        Raise();
    }

    Saved Load()
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<Saved>(File.ReadAllText(path), LayoutJson.Options) ?? new() : new();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(saved, LayoutJson.Options));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Problem = $"Couldn't save {path}: {e.Message}"; }
    }

    void Raise() => Changed?.Invoke(this, EventArgs.Empty);
}
