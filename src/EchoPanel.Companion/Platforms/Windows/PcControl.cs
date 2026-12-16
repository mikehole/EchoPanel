using System.Diagnostics;
using System.Runtime.InteropServices;
using EchoPanel.Core.Pc;
using Windows.Media.Control;

namespace EchoPanel.Companion.Platforms.Windows;

/// <summary>
/// Reads this PC for the Shows' PC tiles (what is playing, the volume, how busy it is, whether anyone is
/// using it) and does what they ask: media keys, mute, lock, sleep, restart, shut down, and shortcuts.
/// Reads once a second while <see cref="Watching"/>. Nothing here may take the companion down.
/// </summary>
public sealed class PcControl : IDisposable
{
    static readonly TimeSpan Poll = TimeSpan.FromSeconds(1);

    readonly Lock gate = new();
    readonly Timer timer;
    PcState state = PcState.Unknown;
    int reading;    // 1 while a read is under way
    GlobalSystemMediaTransportControlsSessionManager? media;
    bool mediaAsked;
    (ulong Idle, ulong Kernel, ulong User)? lastTimes;
    (uint Pid, string Name)? lastApp;

    public PcControl() => timer = new Timer(_ => _ = Tick(), null, Timeout.InfiniteTimeSpan, Poll);

    /// <summary>Raised on a pool thread when what the PC is doing changes.</summary>
    public event EventHandler<PcState>? Changed;

    public PcState State { get { lock (gate) return state; } }

    /// <summary>Whether to read the PC at all: off while nothing in the catalog uses it.</summary>
    public bool Watching { get; set; }

    /// <summary>The apps whose output to read, for the shortcuts that move an app's sound ("Spotify").</summary>
    public IReadOnlyList<string> SoundApps { get; set; } = [];

    public void Start() => timer.Change(TimeSpan.Zero, Poll);

    public void Dispose() => timer.Dispose();

    // ---- Doing

    /// <summary>Does what a part's tile does. Power parts act at once: the Show and the page ask first.</summary>
    /// <summary>
    /// Types <paramref name="text"/> into whatever has the focus, as if from the keyboard: each character as
    /// itself (Unicode input, so any keyboard layout and any language), a line break as Enter. False when the
    /// PC is locked, since typing then would go nowhere a person could see.
    /// </summary>
    /// <summary>Types <paramref name="text"/> into the app in front, then presses Enter if <paramref name="enter"/>.</summary>
    public bool Type(string text, bool enter = false)
    {
        if (Native.IsLocked()) return false;
        _ = Task.Run(() =>
        {
            Native.Type(text);
            if (enter) Native.Tap(0x0D);   // VK_RETURN
        });
        return true;
    }

    public void Do(PcPart part) => _ = Task.Run(async () =>
    {
        try
        {
            switch (part)
            {
                case PcPart.PlayPause: if (!await Media(s => s.TryTogglePlayPauseAsync().AsTask())) Native.Tap(0xB3); break;
                case PcPart.Next: if (!await Media(s => s.TrySkipNextAsync().AsTask())) Native.Tap(0xB0); break;
                case PcPart.Previous: if (!await Media(s => s.TrySkipPreviousAsync().AsTask())) Native.Tap(0xB1); break;
                case PcPart.Volume: if (!Audio.ToggleMute()) Native.Tap(0xAD); break;
                case PcPart.VolumeUp: Native.Tap(0xAF); break;
                case PcPart.VolumeDown: Native.Tap(0xAE); break;
                case PcPart.Lock: Native.LockWorkStation(); break;
                case PcPart.Sleep: Native.SetSuspendState(false, false, false); break;
                case PcPart.Restart: Shutdown("/r"); break;
                case PcPart.ShutDown: Shutdown("/s"); break;
                case var keyed when PcParts.Of(keyed).Keys is { } keys: Native.Press(KeyCombo.Parse(keys, out _)!); break;
            }
            await Task.Delay(250);
            await Tick();
        }
        catch (Exception e)
        {
            Debug.WriteLine($"PC: {part} {e.GetType().Name} {e.Message}");
        }
    });

    static void Shutdown(string how)
    {
        var start = new ProcessStartInfo("shutdown.exe") { CreateNoWindow = true, UseShellExecute = false };
        foreach (var arg in new[] { how, "/t", "0" }) start.ArgumentList.Add(arg);
        Process.Start(start)?.Dispose();
    }

    /// <summary>Does what a shortcut does. Returns why it couldn't, or null when it was started.</summary>
    public string? Run(ShortcutDefinition shortcut)
    {
        if (shortcut.Problem() is { } problem) return problem;
        // The text as written: quotes and spaces are part of it.
        if (shortcut.Does == ShortcutKind.Type)
            return Type(shortcut.Target!, shortcut.PressEnter) ? null : "The PC is locked.";
        var target = shortcut.Target!.Trim().Trim('"');
        try
        {
            switch (shortcut.Does)
            {
                case ShortcutKind.Keys:
                    Native.Press(KeyCombo.Parse(target, out _)!);
                    return null;
                case ShortcutKind.Script:
                    if (!File.Exists(target)) return $"There's no script at {target}.";
                    if (Path.GetExtension(target).Equals(".ps1", StringComparison.OrdinalIgnoreCase))
                    {
                        // The path rides as its own argument, never inside a command line.
                        var ps = new ProcessStartInfo("powershell.exe") { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(target)! };
                        foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-File", target }) ps.ArgumentList.Add(arg);
                        Process.Start(ps)?.Dispose();
                    }
                    else Process.Start(new ProcessStartInfo(target) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(target)! })?.Dispose();
                    return null;
                case ShortcutKind.Sound:
                    return MoveSound(shortcut);
                default:
                    if (shortcut.SwitchTo && AppWindows.SwitchTo(target)) return null;
                    Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
                    return null;
            }
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return $"Windows couldn't do it: {e.Message}";
        }
    }

    /// <summary>Sends the shortcut's app to the output after the one it plays through now. Returns why it couldn't, or null.</summary>
    string? MoveSound(ShortcutDefinition shortcut)
    {
        var app = shortcut.App!;
        var sound = SoundRouting.Read(app);
        if (!sound.Running) return $"{app} isn't open.";
        var outputs = SoundRouting.Outputs().Select(o => o.Id).ToList();
        var now = PcReadings.PlayingOn(sound.Output, new PcState { Outputs = outputs, DefaultOutput = SoundRouting.DefaultOutput() });
        var next = shortcut.NextOutput(now)!;
        if (!outputs.Contains(next.Id)) return $"{next.Name} isn't connected.";
        var problem = SoundRouting.Move(app, next.Id);
        if (problem is null) _ = Task.Run(async () => { await Task.Delay(250); await Tick(); });
        return problem;
    }

    async Task<bool> Media(Func<GlobalSystemMediaTransportControlsSession, Task<bool>> act)
    {
        var session = (await MediaManager())?.GetCurrentSession();
        return session is not null && await act(session);
    }

    async Task<GlobalSystemMediaTransportControlsSessionManager?> MediaManager()
    {
        if (media is null && !mediaAsked)
        {
            mediaAsked = true;
            try { media = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync(); }
            catch (Exception e) { Debug.WriteLine($"PC: media {e.Message}"); }
        }
        return media;
    }

    // ---- Reading

    async Task Tick()
    {
        if (!Watching || Interlocked.Exchange(ref reading, 1) == 1) return;
        try
        {
            var read = await Read();
            bool changed;
            lock (gate)
            {
                changed = read != state;
                state = read;
            }
            if (changed) Changed?.Invoke(this, read);
        }
        catch (Exception e)
        {
            Debug.WriteLine($"PC: read {e.GetType().Name} {e.Message}");
        }
        finally
        {
            Volatile.Write(ref reading, 0);
        }
    }

    async Task<PcState> Read()
    {
        var (volume, muted) = Audio.Read();
        bool? playing = null;
        string? track = null;
        try
        {
            if ((await MediaManager())?.GetCurrentSession() is { } session)
            {
                var status = session.GetPlaybackInfo()?.PlaybackStatus;
                playing = status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                var properties = await session.TryGetMediaPropertiesAsync();
                if (!string.IsNullOrWhiteSpace(properties?.Title))
                    track = string.IsNullOrWhiteSpace(properties.Artist) ? properties.Title : $"{properties.Title} · {properties.Artist}";
            }
        }
        catch (Exception e) when (e is COMException or InvalidOperationException) { }

        var locked = Native.IsLocked();
        IReadOnlyList<string> outputs = [];
        IReadOnlyList<AppSound> sounds = [];
        string? defaultOutput = null;
        if (SoundApps is { Count: > 0 } apps)
        {
            outputs = SoundRouting.Outputs().Select(o => o.Id).ToList();
            defaultOutput = SoundRouting.DefaultOutput();
            sounds = apps.Select(SoundRouting.Read).ToList();
        }
        return new PcState
        {
            Outputs = outputs, DefaultOutput = defaultOutput, Sounds = sounds,
            Volume = volume, Muted = muted, Playing = playing, Track = track,
            Cpu = Cpu(), Memory = Native.MemoryLoad(),
            Locked = locked, Idle = Native.IdleFor(),
            App = locked ? null : FocusedApp(),
        };
    }

    int? Cpu()
    {
        if (!Native.GetSystemTimes(out var idle, out var kernel, out var user)) return null;
        var now = (idle, kernel, user);
        var last = lastTimes;
        lastTimes = now;
        if (last is not { } was) return null;
        // Kernel time includes idle time.
        var total = (kernel - was.Kernel) + (user - was.User);
        if (total == 0) return null;
        var busy = total - (idle - was.Idle);
        return (int)Math.Round(100.0 * busy / total);
    }

    string? FocusedApp()
    {
        var window = Native.GetForegroundWindow();
        if (window == IntPtr.Zero) return null;
        Native.GetWindowThreadProcessId(window, out var pid);
        if (lastApp is { } cached && cached.Pid == pid) return cached.Name;
        string name;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            name = process.ProcessName;
            try
            {
                if (process.MainModule?.FileVersionInfo.FileDescription is { Length: > 0 } description) name = description;
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        }
        catch (ArgumentException) { return null; }
        lastApp = (pid, name);
        return name;
    }

    /// <summary>The default speakers' volume, through Core Audio.</summary>
    static class Audio
    {
        public static (int? Volume, bool? Muted) Read()
        {
            try
            {
                var endpoint = Endpoint();
                if (endpoint is null) return (null, null);
                Marshal.ThrowExceptionForHR(endpoint.GetMasterVolumeLevelScalar(out var level));
                Marshal.ThrowExceptionForHR(endpoint.GetMute(out var mute));
                return ((int)Math.Round(level * 100), mute);
            }
            catch (Exception e) when (e is COMException or InvalidCastException) { return (null, null); }
        }

        public static bool ToggleMute()
        {
            try
            {
                var endpoint = Endpoint();
                if (endpoint is null) return false;
                Marshal.ThrowExceptionForHR(endpoint.GetMute(out var mute));
                var context = Guid.Empty;
                return endpoint.SetMute(!mute, ref context) == 0;
            }
            catch (Exception e) when (e is COMException or InvalidCastException) { return false; }
        }

        static IAudioEndpointVolume? Endpoint()
        {
            var enumerator = (SoundRouting.IMMDeviceEnumerator)new SoundRouting.MMDeviceEnumerator();
            if (enumerator.GetDefaultAudioEndpoint(0 /* render */, 1 /* multimedia */, out var device) != 0 || device is null) return null;
            var iid = typeof(IAudioEndpointVolume).GUID;
            if (device.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out var endpoint) != 0) return null;
            return endpoint as IAudioEndpointVolume;
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int GetChannelCount(out uint count);
            [PreserveSig] int SetMasterVolumeLevel(float levelDb, ref Guid context);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
            [PreserveSig] int GetMasterVolumeLevel(out float levelDb);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(uint channel, float levelDb, ref Guid context);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
            [PreserveSig] int GetChannelVolumeLevel(uint channel, out float levelDb);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }
    }

    static class Native
    {
        [DllImport("user32.dll")] public static extern bool LockWorkStation();
        [DllImport("powrprof.dll")] public static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("kernel32.dll")] public static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInputInfo info);
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
        [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll")] static extern bool SwitchDesktop(IntPtr desktop);
        [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, Input[] inputs, int size);

        [StructLayout(LayoutKind.Sequential)] struct LastInputInfo { public uint Size, Time; }

        [StructLayout(LayoutKind.Sequential)]
        struct MemoryStatus
        {
            public uint Length, Load;
            public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
        }

        public static TimeSpan? IdleFor()
        {
            var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
            if (!GetLastInputInfo(ref info)) return null;
            return TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.Time));
        }

        public static int? MemoryLoad()
        {
            var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            return GlobalMemoryStatusEx(ref status) ? (int)status.Load : null;
        }

        /// <summary>The lock screen owns the input desktop, which this process then can't switch to.</summary>
        public static bool IsLocked()
        {
            var desktop = OpenInputDesktop(0, false, 0x0100 /* DESKTOP_SWITCHDESKTOP */);
            if (desktop == IntPtr.Zero) return true;
            try { return !SwitchDesktop(desktop); }
            finally { CloseDesktop(desktop); }
        }

        [StructLayout(LayoutKind.Sequential)] struct Input { public uint Type; public InputUnion U; }
        [StructLayout(LayoutKind.Explicit)] struct InputUnion { [FieldOffset(0)] public MouseInput Mouse; [FieldOffset(0)] public KeyInput Key; }
        [StructLayout(LayoutKind.Sequential)] struct MouseInput { public int Dx, Dy; public uint Data, Flags, Time; public IntPtr Extra; }
        [StructLayout(LayoutKind.Sequential)] struct KeyInput { public ushort Vk, Scan; public uint Flags, Time; public IntPtr Extra; }

        static Input Key(ushort vk, bool up) => new()
        {
            Type = 1,
            U = new InputUnion { Key = new KeyInput { Vk = vk, Flags = (up ? 0x2u : 0) | (KeyCombo.IsExtended(vk) ? 0x1u : 0) } },
        };

        public static void Tap(ushort vk) => SendInput(2, [Key(vk, false), Key(vk, true)], Marshal.SizeOf<Input>());

        static Input Unicode(char c, bool up) => new()
        {
            Type = 1,
            U = new InputUnion { Key = new KeyInput { Vk = 0, Scan = c, Flags = 0x4u /* KEYEVENTF_UNICODE */ | (up ? 0x2u : 0) } },
        };

        /// <summary>Each character as a Unicode key press (a surrogate pair is two, as Windows wants), a line break as Enter.</summary>
        public static void Type(string text)
        {
            var inputs = new List<Input>(text.Length * 2);
            foreach (var c in text.Replace("\r\n", "\n"))
            {
                if (c == '\n') { inputs.Add(Key(0x0D, false)); inputs.Add(Key(0x0D, true)); }
                else if (!char.IsControl(c)) { inputs.Add(Unicode(c, false)); inputs.Add(Unicode(c, true)); }
            }
            // In pieces, so a long sentence doesn't arrive faster than a busy app takes it.
            foreach (var chunk in inputs.Chunk(64))
            {
                SendInput((uint)chunk.Length, chunk, Marshal.SizeOf<Input>());
                Thread.Sleep(5);
            }
        }

        /// <summary>Holds the modifiers, presses the key, and lets go in the reverse order.</summary>
        public static void Press(KeyCombo combo)
        {
            var inputs = combo.Modifiers.Select(m => Key(m, false))
                .Append(Key(combo.Key, false)).Append(Key(combo.Key, true))
                .Concat(combo.Modifiers.Reverse().Select(m => Key(m, true)))
                .ToArray();
            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
        }
    }
}
