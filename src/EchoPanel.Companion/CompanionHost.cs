using System.Net.Sockets;
using EchoPanel.Core;
using EchoPanel.Core.Link;
using EchoPanel.Core.HomeAssistant;
using EchoPanel.Core.Pc;
using EchoPanel.Core.Prompts;
using EchoPanel.Core.Voice;
using EchoPanel.Core.Zoom;

namespace EchoPanel.Companion;

/// <summary>
/// What the companion's screens share: the layouts and their file, and the link to the panels (the
/// server, and the mDNS announcement on Windows). One for the life of the app.
/// </summary>
public sealed class CompanionHost
{
    public static CompanionHost Instance { get; } = new();

    readonly LayoutLibraryStore layoutStore = new(CompanionFiles.File("layouts.json"), CompanionFiles.File("layout.json"));
    readonly TileCatalogStore catalogStore = new(CompanionFiles.File("tiles.json"));

    /// <summary>The pictures icons can name: apps' own icons taken from this PC, and pictures added from files.</summary>
    public PictureStore PictureStore { get; } = new(CompanionFiles.File("pictures"));
#if WINDOWS
    Platforms.Windows.MdnsAdvertiser? advertiser;

    /// <summary>The Zoom app on this PC, read and worked for the Shows' Zoom tiles.</summary>
    public Platforms.Windows.ZoomControl Zoom { get; } = new();

    /// <summary>This PC, read and worked for the Shows' PC tiles and shortcuts.</summary>
    public Platforms.Windows.PcControl Pc { get; } = new();
#endif

    CompanionHost()
    {
        ShowUpdates = new ShowUpdater(() => Server?.Panels ?? [], Updates);
        ShowInstaller = new ShowInstaller(() => Server?.Panels ?? [], Updates, ShowUpdates, ShowTargetAsync, () => Server?.CompanionId);
        foreach (var picture in PictureStore.All())
            if (PictureStore.Load(picture.Id) is { } png) EchoPanel.UI.Pictures.Add(picture.Id, png);
        Layouts = LoadLayouts();
        if (layoutStore.ExistingPath is { } file) LastSaved = File.GetLastWriteTime(file);
        Catalog = LoadCatalog();

        // A catalog from before Zoom's parts were built in: its Zoom widgets become them, and their tiles stay where they were.
        var upgrading = Catalog.Version < TileCatalog.CurrentVersion;
        if (upgrading) (Catalog, Layouts) = Catalog.Upgrade(Layouts);

        // Tiles from before the catalog become widgets and actions of their own, so no layout loses one.
        var adopted = Catalog.Adopt(Layouts);
        if (adopted is not null) (Catalog, Layouts) = (adopted.Value.Catalog, adopted.Value.Library.Normalised());
        if (upgrading || adopted is not null)
        {
            try
            {
                catalogStore.Save(Catalog);
                layoutStore.Save(Layouts);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                LoadMessage = $"Couldn't save {catalogStore.Path}: {e.Message}";
            }
        }
    }

    /// <summary>The widgets and actions that tiles are made from.</summary>
    public TileCatalog Catalog { get; private set; }

    /// <summary>The catalog was saved. Raised on the main thread.</summary>
    public event EventHandler? CatalogSaved;

    TileCatalog LoadCatalog()
    {
        try
        {
            return catalogStore.Load() ?? new TileCatalog();
        }
        catch (LayoutException e)
        {
            var aside = Path.ChangeExtension(catalogStore.Path, ".unreadable.json");
            File.Move(catalogStore.Path, aside, overwrite: true);
            LoadMessage = $"{e.Message} It was kept as {aside}.";
            return new TileCatalog();
        }
    }

    /// <summary>
    /// The layouts as the Shows draw them, every tile filled in from its widget or action, and each
    /// carrying the pictures it draws.
    /// </summary>
    public LayoutLibrary Resolved
    {
        get
        {
            var resolved = Catalog.Resolve(Layouts);
            return resolved with { Layouts = resolved.Layouts.Select(l => l with { Layout = Icons.WithPictures(l.Layout, PictureStore.Load) }).ToList() };
        }
    }

    /// <summary>Keeps a picture and makes it drawable here at once; its id, as an icon names it after "app:".</summary>
    public string AddPicture(byte[] png, string name, string? source)
    {
        var id = PictureStore.Add(png, name, source);
        EchoPanel.UI.Pictures.Add(id, png);
        return id;
    }

    /// <summary>
    /// Saves the catalog, and the layouts too when a change to it changed them (a deleted widget's
    /// tiles taken off), then sends each connected Show its layout if that changed what it draws.
    /// </summary>
    /// <returns>A status line saying what happened.</returns>
    public string SaveCatalog(TileCatalog catalog, LayoutLibrary? layouts = null)
    {
        Catalog = catalog;
        if (layouts is not null) Layouts = layouts.Normalised();
        Server?.Publish(Resolved);
        PublishPc();
        _ = SyncEchoMuse();
        _ = EnsurePromptScript();
        try
        {
            catalogStore.Save(Catalog);
            if (layouts is not null) layoutStore.Save(Layouts);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"Couldn't save {catalogStore.Path}: {e.Message}";
        }
        CatalogSaved?.Invoke(this, EventArgs.Empty);
        if (layouts is not null)
        {
            LastSaved = DateTime.Now;
            LayoutSaved?.Invoke(this, EventArgs.Empty);
        }
        return $"Saved {DateTime.Now:HH:mm:ss}";
    }

    public LayoutLibrary Layouts { get; private set; }

    /// <summary>Each Show's EchoMuse credentials, for the Assistant tile.</summary>
    public EchoMuseLink EchoMuse { get; } = new(EchoMuseLink.DefaultPath);

    /// <summary>The companion's own sign-in to Home Assistant.</summary>
    public HomeAssistantLink HomeAssistant { get; } = new(HomeAssistantLink.DefaultPath);

    /// <summary>What happened when the layouts were loaded, for the designer's status line.</summary>
    public string LoadMessage { get; private set; } = "";

    /// <summary>Null when the link couldn't start; <see cref="LinkProblem"/> says why.</summary>
    public CompanionServer? Server { get; private set; }

    public string? LinkProblem { get; private set; }

    /// <summary>When the layouts were last saved, by this run or an earlier one.</summary>
    public DateTime? LastSaved { get; private set; }

    /// <summary>The layouts were saved: one was edited, added, renamed or deleted. Raised on the main thread.</summary>
    public event EventHandler? LayoutSaved;

    /// <summary>A panel asked to pair. Raised on the main thread.</summary>
    public event EventHandler<PairingRequest>? PairingRequested;

    /// <summary>A panel was paired, forgotten or changed, or connected or went away. Raised on the main thread.</summary>
    public event EventHandler? PanelsChanged;

    LayoutLibrary LoadLayouts()
    {
        var file = layoutStore.ExistingPath;
        try
        {
            if (layoutStore.Load() is { } saved)
            {
                LoadMessage = file == layoutStore.LegacyPath
                    ? $"The layout from {file} is now “{saved.Default.Name}”."
                    : $"Layouts from {file}";
                return saved;
            }
            LoadMessage = "No layout saved yet: starting with an empty home page.";
        }
        catch (LayoutException e) when (file is not null)
        {
            // Keep the file that couldn't be read rather than saving over it.
            var aside = Path.ChangeExtension(file, ".unreadable.json");
            File.Move(file, aside, overwrite: true);
            LoadMessage = $"{e.Message} It was kept as {aside}; starting with an empty home page.";
        }
        return LayoutLibrary.Starter();
    }

    public void Start(IDispatcher dispatcher)
    {
        // New releases: checked whatever happens to the link below.
        Updates.Changed += () => dispatcher.Dispatch(NotifyUpdateOnce);
        Updates.Start(dispatcher);

        var states = new CompanionStateStore(CompanionFiles.File("companion.json"));
        var certificate = LinkIdentity.Load(LinkIdentity.DefaultPath, out var certificateProblem);
        LinkProblem = certificateProblem;
        try
        {
            Server = new CompanionServer(states, Resolved, certificate, CompanionFiles.Port) { Name = CompanionFiles.Name };
        }
        catch (LayoutException e)
        {
            // An unreadable state file is kept aside; panels paired with it will need pairing again.
            File.Move(states.Path, Path.ChangeExtension(states.Path, ".unreadable.json"), overwrite: true);
            LinkProblem = $"{e.Message} Panels will need pairing again.";
            Server = new CompanionServer(states, Resolved, certificate, CompanionFiles.Port) { Name = CompanionFiles.Name };
        }

        Server.PairingRequested += (_, request) => dispatcher.Dispatch(() => PairingRequested?.Invoke(this, request));
        Server.PanelsChanged += (_, _) => dispatcher.Dispatch(() =>
        {
            ShowFirstPanel();
            PanelsChanged?.Invoke(this, EventArgs.Empty);
            UpdateShowsThatConnected();
            _ = SyncShowAccess();
            _ = SyncEchoMuse();
        });
        ShowFirstPanel();
        SendShowAccess(); // the tokens kept from last time, so a Show connecting now has its access at once
        HomeAssistant.Changed += (_, _) =>
        {
            if (HomeAssistant.Status == HomeAssistantLink.State.Connected)
            {
                _ = SyncShowAccess();
                _ = SyncEchoMuse();
                _ = EnsurePromptScript();
            }
            else if (HomeAssistant.Status == HomeAssistantLink.State.NotSet) SendShowAccess();
        };
        _ = HomeAssistant.Check();

        Server.Run = RunForShow;
        Server.Type = TypeForShow;
        EchoMuse.Changed += (_, _) => SendEchoMuse();
        SendEchoMuse();
#if WINDOWS
        Zoom.Changed += (_, _) => PublishPc();
        Zoom.Start();
        Pc.Changed += (_, _) => PublishPc();
        Pc.Start();
#endif
        PublishPc();
        try
        {
            Server.Start();
        }
        catch (SocketException e)
        {
            LinkProblem = $"Can't take port {CompanionFiles.Port} for the panels: {e.Message}";
            Server = null;
            return;
        }

#if WINDOWS
        advertiser = new Platforms.Windows.MdnsAdvertiser(Server.CompanionId, Server.Name, Server.Port);
        advertiser.Start();
        LinkProblem ??= advertiser.Problem;
#endif
    }

    /// <summary>
    /// Gives each Show paired over the secure link its own Home Assistant token, deletes the tokens of
    /// Shows that were forgotten, and sends each Show what it now has.
    /// </summary>
    async Task SyncShowAccess()
    {
        if (Server is null) return;
        var shows = Server.Panels.Where(p => !p.NeedsPairing).Select(p => (p.Id, p.Name)).ToList();
        if (HomeAssistant.Status == HomeAssistantLink.State.Connected || shows.Count < HomeAssistant.ShowCount)
            await HomeAssistant.SyncShows(shows);
        SendShowAccess();
    }

    void SendShowAccess()
    {
        if (Server is null) return;
        foreach (var panel in Server.Panels)
            Server.SetHomeAssistant(panel.Id, panel.NeedsPairing ? null : HomeAssistant.AccessFor(panel.Id));
    }

    /// <summary>
    /// While the Assistant tile is switched on, gets each Show paired over the secure link its EchoMuse
    /// credentials, then sends each Show what it has.
    /// </summary>
    public async Task SyncEchoMuse()
    {
        if (Server is null) return;
        if (Catalog.IsOn(VoicePart.Assistant))
            await EchoMuse.Sync(Server.Panels.Where(p => !p.NeedsPairing).Select(p => p.Id).ToList(), HomeAssistant);
        SendEchoMuse();
    }

    /// <summary>
    /// Sends each Show its own EchoMuse credentials while the Assistant tile is switched on, and nothing
    /// otherwise, so a Show is an EchoMuse device only while it has a use for being one.
    /// </summary>
    void SendEchoMuse()
    {
        if (Server is null) return;
        var on = Catalog.IsOn(VoicePart.Assistant);
        foreach (var panel in Server.Panels)
            Server.SetEchoMuse(panel.Id, on && !panel.NeedsPairing ? EchoMuse.AccessFor(panel.Id) : null);
    }

    /// <summary>Why the reply script for prompt tiles couldn't be made in Home Assistant, or null.</summary>
    public string? PromptScriptProblem { get; private set; }

    bool promptScriptMade;

    /// <summary>
    /// Once there is a prompt, makes sure Home Assistant has the script the agent answers through
    /// (<see cref="PromptReply.ScriptConfig"/>). Asked again on each save and sign-in until it is there.
    /// </summary>
    async Task EnsurePromptScript()
    {
        if (promptScriptMade || Catalog.Prompts.Count == 0) return;
        try
        {
            if (await HomeAssistant.EnsureScript(PromptReply.ScriptId, PromptReply.ScriptConfig()))
                System.Diagnostics.Debug.WriteLine($"Made {PromptReply.Service} in Home Assistant.");
            promptScriptMade = HomeAssistant.Status == HomeAssistantLink.State.Connected;
            PromptScriptProblem = null;
        }
        catch (HaException e)
        {
            // The companion is signed in, so a refusal here is Home Assistant keeping scripts to administrators.
            PromptScriptProblem = e.SignInAgain
                ? $"Couldn't add {PromptReply.Service} to Home Assistant: only an administrator can, and prompts need one. Sign the companion in as a Home Assistant administrator."
                : $"Couldn't add {PromptReply.Service} to Home Assistant: {e.Message}";
        }
    }

    /// <summary>Types what a Show heard, while Dictate is switched on. Called on a connection's thread.</summary>
    bool TypeForShow(string panelId, string text, bool enter)
    {
#if WINDOWS
        return Catalog.IsOn(VoicePart.Dictate) && Pc.Type(text, enter);
#else
        return false;
#endif
    }

    /// <summary>
    /// Carries out what a Show's tile uses, when that runs on this PC: a part of Zoom or of the PC that is
    /// switched on, joining a meeting, or a shortcut. False for anything else, or anything that can't be
    /// done right now. Called on a connection's thread.
    /// </summary>
    bool RunForShow(string panelId, string uses) => RunOnPc(uses, onlyIfOn: true, out _);

    bool RunOnPc(string uses, bool onlyIfOn, out string? problem)
    {
        problem = null;
#if WINDOWS
        var catalog = Catalog;
        if (PcParts.Find(uses) is { Taps: true } pcPart && (!onlyIfOn || catalog.IsOn(pcPart.Part)))
        {
            Pc.Do(pcPart.Part);
            return true;
        }
        if (catalog.FindShortcut(uses) is { } shortcut)
        {
            problem = Pc.Run(shortcut);
            return problem is null;
        }
        var zoom = Zoom.State;
        if (ZoomParts.Find(uses) is { Taps: true } part && (!onlyIfOn || catalog.IsOn(part.Part)))
        {
            if (!zoom.InMeeting) return false;
            if (part.Part == ZoomPart.Leave) Zoom.Leave();
            else Zoom.Toggle(part.Part);
            return true;
        }
        if (catalog.FindMeeting(uses) is { } meeting && ZoomMeeting.Parse(meeting.Link, out _) is { } link && !zoom.InMeeting)
        {
            Zoom.Join(link, meeting.Name);
            return true;
        }
#endif
        return false;
    }

    /// <summary>Does what a part, meeting or shortcut does on this PC, as a Show's tap would, switched on or not, and says what happened.</summary>
    public string Test(string id)
    {
        if (RunOnPc(id, onlyIfOn: false, out var problem))
            return ZoomParts.Find(id) is not null || Catalog.FindMeeting(id) is not null
                ? $"Sent to Zoom at {DateTime.Now:HH:mm:ss}."
                : $"Done at {DateTime.Now:HH:mm:ss}.";
        if (problem is not null) return problem;
#if WINDOWS
        if (ZoomParts.Find(id) is { Taps: false } || PcParts.Find(id) is { Taps: false }) return "It only shows: tapping it does nothing.";
        if (Catalog.FindMeeting(id) is { } meeting && ZoomMeeting.Parse(meeting.Link, out var linkProblem) is null)
            return linkProblem ?? "There's no meeting link.";
        var zoom = Zoom.State;
        if (Catalog.FindMeeting(id) is not null) return "Already in a meeting.";
        return !zoom.Running ? "Zoom isn't running." : !zoom.InMeeting ? "There's no meeting to do that in." : "That can't be done now.";
#else
        return "The PC is worked from the companion on Windows.";
#endif
    }

    /// <summary>How each part of Zoom and of the PC, each meeting and each shortcut should look now, by id, as the Shows are sent it.</summary>
    public IReadOnlyDictionary<string, PcReading> PcReadings
    {
        get
        {
#if WINDOWS
            var readings = ZoomReadings.For(Catalog, Zoom.State);
            foreach (var (id, reading) in Core.Pc.PcReadings.For(Catalog, Pc.State)) readings[id] = reading;
            return readings;
#else
            return new Dictionary<string, PcReading>();
#endif
        }
    }

    /// <summary>Sends the Shows what Zoom and the PC are doing, as their tiles should show it; reads each only while something uses it.</summary>
    void PublishPc()
    {
#if WINDOWS
        Zoom.Watching = Catalog.UsesZoom || liveOnScreen;
        Pc.Watching = Catalog.UsesPc || liveOnScreen;
        Pc.SoundApps = Catalog.Shortcuts.Select(x => x.App).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Server?.PublishPc(PcReadings);
#endif
    }

    bool liveOnScreen;

    /// <summary>A part of Zoom or the PC, a meeting or a shortcut is open in the companion, so they are read even when no tile uses them.</summary>
    public bool LiveOnScreen
    {
        get => liveOnScreen;
        set
        {
            liveOnScreen = value;
#if WINDOWS
            Zoom.Watching = Catalog.UsesZoom || value;
            Pc.Watching = Catalog.UsesPc || value;
#endif
        }
    }

    /// <summary>New releases of EchoPanel, and updating to them.</summary>
    public CompanionUpdates Updates { get; } = new();

    /// <summary>The Show apps to fetch before the companion updates itself, so its Shows can follow.</summary>
    public IEnumerable<string> ShowAssetsForUpdate() => ShowUpdates.AssetsNeeded();

    /// <summary>Updating the Show app on the paired Shows.</summary>
    public ShowUpdater ShowUpdates { get; }

    /// <summary>Panels → Add a Show: finds Shows on the network and installs EchoPanel on one.</summary>
    public ShowInstaller ShowInstaller { get; }

    /// <summary>
    /// The build the Shows should have: this companion's own (each release carries both), or for a debug
    /// companion, which is no release, the newest release. Null when that can't be found.
    /// </summary>
    public async Task<Core.Updates.ReleaseVersion?> ShowTargetAsync(CancellationToken ct) =>
        CompanionFiles.IsDebug ? await Updates.LatestReleaseAsync(ct) : CompanionFiles.Version;

    readonly HashSet<string> connectedShows = [];

    /// <summary>
    /// A Show that has just connected is updated if the companion has just updated itself (a pending Show
    /// update) or the Show's last update failed. The pending update is done with once every paired Show has it.
    /// </summary>
    void UpdateShowsThatConnected()
    {
        var now = (Server?.Panels ?? []).Where(p => p.Connected).Select(p => p.Id).ToHashSet();
        var arrived = now.Except(connectedShows).ToList();
        connectedShows.Clear();
        connectedShows.UnionWith(now);
        foreach (var id in arrived) _ = UpdateArrivedShowAsync(id);
    }

    async Task UpdateArrivedShowAsync(string panelId)
    {
        var pending = Core.Updates.PendingShowUpdate.Load(CompanionUpdates.PendingPath);
        // Only once this companion is that release: a pending update whose restart failed waits.
        if (pending is not null && pending.Version > CompanionFiles.Version) pending = null;
        if ((pending?.Version ?? ShowUpdates.RetryTarget(panelId)) is not { } target) return;
        try
        {
            await ShowUpdates.UpdateAsync(panelId, target, CancellationToken.None);
            if (pending is not null && ShowUpdates.AllHave(pending.Version)) Core.Updates.PendingShowUpdate.Clear(CompanionUpdates.PendingPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine($"Show update after connecting: {e.Message}");
        }
    }

    /// <summary>A tray notification for each new release, once: the Home page shows it for as long as it's there.</summary>
    void NotifyUpdateOnce()
    {
        if (Updates.Available is not { } version) return;
        var notified = Path.Combine(CompanionUpdates.Folder, "notified.txt");
        try
        {
            if (File.Exists(notified) && File.ReadAllText(notified).Trim() == version.ToString()) return;
            Directory.CreateDirectory(CompanionUpdates.Folder);
            File.WriteAllText(notified, version.ToString());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
#if WINDOWS
        Platforms.Windows.TrayIcon.Notify($"EchoPanel {version} is available", "Open the companion to update it and your Shows.");
#endif
    }

    /// <summary>The previews draw the first paired Show's name and clock, as that Show would.</summary>
    void ShowFirstPanel()
    {
        if (Server?.Panels.FirstOrDefault() is not { } panel) return;
        EchoPanel.UI.PanelName.Instance.Text = panel.Name;
        EchoPanel.UI.Clock.Instance.Use24Hour = panel.Settings.Clock24Hour;
    }

    public void Stop()
    {
#if WINDOWS
        advertiser?.Dispose();
        Zoom.Dispose();
        Pc.Dispose();
#endif
        _ = Server?.DisposeAsync().AsTask();
    }

    /// <summary>The Shows that use a layout: those that chose it, and, for the default, those that chose none.</summary>
    public IReadOnlyList<PanelInfo> ShowsUsing(string layoutId) =>
        (Server?.Panels ?? []).Where(p => Layouts.For(p.Settings.LayoutId).Id == layoutId).ToList();

    /// <summary>Saves the layouts and sends each connected Show its own if it changed.</summary>
    /// <param name="edited">The layout just edited, for the status line; null for a change to the set itself.</param>
    /// <returns>A status line saying what happened.</returns>
    public string Save(LayoutLibrary layouts, string? edited = null)
    {
        Layouts = layouts.Normalised();
        Server?.Publish(Resolved);
        string sent = "";
        if (edited is not null)
        {
            var connected = ShowsUsing(edited).Count(p => p.Connected);
            sent = connected switch { 0 => "", 1 => " · sent to 1 Show", _ => $" · sent to {connected} Shows" };
        }
        try
        {
            layoutStore.Save(Layouts);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"Couldn't save {layoutStore.Path}: {e.Message}";
        }
        LastSaved = DateTime.Now;
        LayoutSaved?.Invoke(this, EventArgs.Empty);
        IReadOnlyList<string> problems = edited is null ? [] : LayoutRules.Problems(Layouts.For(edited).Layout);
        return problems.Count == 0 ? $"Saved {DateTime.Now:HH:mm:ss}{sent}" : $"Saved{sent}, but: {string.Join(" ", problems)}";
    }
}
