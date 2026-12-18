using System.Text.Json;
using EchoPanel.Core;
using EchoPanel.Core.EchoMuse;

namespace EchoPanel.Panel;

/// <summary>
/// The Show as an EchoMuse device: keeps the credentials the companion sent (in secure storage, so it
/// joins the controller with the PC off), stays connected to the controller over wss, and dials again
/// after any drop, as a Dot does. The <see cref="Satellite"/> does the rest. Events are raised on the
/// main thread.
/// </summary>
public sealed class EchoMuseClient
{
    const string AccessKey = "echomuse.access";
    static readonly TimeSpan[] Backoff = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30)];

    readonly SatelliteAudio audio = new();
    readonly Lock gate = new();
    Satellite? satellite;
    EchoMuseAccess? access;
    CancellationTokenSource? running;
    string? admission;

    /// <summary>What the satellite is doing.</summary>
    public event Action<SatelliteState>? StateChanged;

    /// <summary>The voice's loudness while listening, 0 to 1.</summary>
    public event Action<double>? Level;

    /// <summary>Something the person should know (the microphone wouldn't open).</summary>
    public event Action<string>? Trouble;

    public SatelliteState State => satellite?.State ?? SatelliteState.Offline;

    public bool InConversation => satellite?.InConversation ?? false;

    /// <summary>Why a press can't do anything now, for the person; null when it can.</summary>
    public string? Unavailable => access is null
        ? "This Show isn't an EchoMuse device yet. Switch the Assistant tile on in EchoPanel Companion, with Home Assistant linked."
        : State == SatelliteState.Offline ? admission ?? Problem ?? "Connecting to EchoMuse…" : null;

    /// <summary>Why the last connection failed, if it did.</summary>
    public string? Problem { get; private set; }

    /// <summary>Starts with the credentials kept from last time, if any.</summary>
    public async Task Start()
    {
        try
        {
            if (await SecureStorage.Default.GetAsync(AccessKey) is { } json &&
                JsonSerializer.Deserialize<EchoMuseAccess>(json, LayoutJson.Options) is { } saved)
                Run(saved);
        }
        catch (Exception e) when (e is JsonException or Java.Lang.Exception) { SecureStorage.Default.Remove(AccessKey); }
    }

    /// <summary>Takes the credentials the companion sent; null: stop, and forget them.</summary>
    public async Task Use(EchoMuseAccess? next)
    {
        if (next == access) return;
        if (next is null) SecureStorage.Default.Remove(AccessKey);
        else await SecureStorage.Default.SetAsync(AccessKey, JsonSerializer.Serialize(next, LayoutJson.Options));
        Run(next);
    }

    /// <summary>The action button: starts a conversation, or ends the one going on. False if it couldn't be sent.</summary>
    public bool Press() => satellite?.Press() ?? false;

    /// <summary>Whether the Show is an EchoMuse device, so the mute means something.</summary>
    public bool Joined => access is not null;

    /// <summary>The person's mute, kept across restarts: while on, the Assistant never opens the microphone.</summary>
    public bool Muted { get; private set; } = Preferences.Default.Get(MutedKey, false);

    /// <summary><see cref="Muted"/> or <see cref="Joined"/> changed; on the main thread.</summary>
    public event Action? MuteChanged;

    public void SetMuted(bool value)
    {
        if (Muted == value) return;
        Muted = value;
        Preferences.Default.Set(MutedKey, value);
        satellite?.SetMuted(value);
        MuteChanged?.Invoke();
    }

    const string MutedKey = "echomuse.muted";

    void Run(EchoMuseAccess? next)
    {
        CancellationTokenSource cts;
        lock (gate)
        {
            running?.Cancel();
            running = null;
            access = next;
            admission = Problem = null;
            MainThread.BeginInvokeOnMainThread(() => MuteChanged?.Invoke());
            if (next is null) { satellite?.OnLinkLost(); return; }
            cts = running = new CancellationTokenSource();
        }
        _ = Loop(next, cts.Token);
    }

    async Task Loop(EchoMuseAccess target, CancellationToken ct)
    {
        var version = AppInfo.Current.VersionString;
        var failures = 0;
        while (!ct.IsCancellationRequested)
        {
            EchoMuseConnection? connection = null;
            try
            {
                using var invoker = new HttpMessageInvoker(EchoMuseTls.Handler(target.CaPem));
                connection = await EchoMuseConnection.Open(EchoMuseConnection.LinkUri(target), target, version, invoker, ct);
                var s = new Satellite(connection, audio);
                s.SetMuted(Muted);   // before any message: it says so when admitted
                s.StateChanged += state => MainThread.BeginInvokeOnMainThread(() => StateChanged?.Invoke(state));
                s.Level += level => MainThread.BeginInvokeOnMainThread(() => Level?.Invoke(level));
                s.MicFailed += why => MainThread.BeginInvokeOnMainThread(() => Trouble?.Invoke(why));
                s.Admission += why =>
                {
                    admission = why;
                    if (why is null) failures = 0;
                };
                connection.Message += s.OnMessage;
                connection.Frame += s.OnFrame;
                lock (gate)
                {
                    if (ct.IsCancellationRequested) return;
                    satellite = s;
                }
                s.SetMuted(Muted);   // in case it changed while this one was being set up
                Problem = null;
                await using (ct.Register(() => _ = connection.DisposeAsync()))
                {
                    var why = await connection.Ended;
                    Android.Util.Log.Info("EchoPanel", $"echomuse: {why}");
                }
                s.OnLinkLost();
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                Problem = $"Can't reach the EchoMuse controller at {target.Host}:{target.TlsPort} ({e.Message}).";
                Android.Util.Log.Info("EchoPanel", $"echomuse: {e.GetType().Name} {e.Message}");
            }
            finally
            {
                if (connection is not null) await connection.DisposeAsync();
            }
            if (ct.IsCancellationRequested) return;
            try { await Task.Delay(Backoff[Math.Min(failures++, Backoff.Length - 1)], ct); }
            catch (OperationCanceledException) { return; }
        }
    }
}
