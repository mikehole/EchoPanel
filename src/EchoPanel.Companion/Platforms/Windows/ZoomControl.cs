using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using EchoPanel.Core;
using EchoPanel.Core.Zoom;

namespace EchoPanel.Companion.Platforms.Windows;

/// <summary>
/// Reads and works the Zoom app on this PC. Zoom has no API for its desktop client, so this does what
/// a screen reader does: it reads the names Zoom gives its controls through MSAA (Zoom's UI Automation
/// tree is nearly empty) about once a second, and presses a control by its accessible default action,
/// falling back to Zoom's own keyboard shortcut when that changes nothing. What the names mean is
/// <see cref="ZoomReader"/>'s, which has them as recorded. Runs on a thread of its own.
/// </summary>
public sealed class ZoomControl : IDisposable
{
    static readonly TimeSpan Poll = TimeSpan.FromSeconds(1);
    static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(1500);

    readonly Thread thread;
    readonly CancellationTokenSource stop = new();
    readonly System.Threading.Channels.Channel<Func<Task>> work = System.Threading.Channels.Channel.CreateUnbounded<Func<Task>>();
    readonly Lock gate = new();
    ZoomState state = ZoomState.NotRunning;
    string? joining;            // the action that last joined, until that meeting ends
    DateTime joinedAt;
    bool diagnosed;

    public ZoomControl()
    {
        thread = new Thread(Run) { IsBackground = true, Name = "Zoom" };
        thread.SetApartmentState(ApartmentState.MTA);
    }

    /// <summary>Raised on the Zoom thread when what Zoom is doing changes.</summary>
    public event EventHandler<ZoomState>? Changed;

    public ZoomState State { get { lock (gate) return state; } }

    /// <summary>Whether to read Zoom at all: off while nothing in the catalog uses it.</summary>
    public bool Watching { get; set; }

    /// <summary>Where the last description of Zoom's windows was written, for checking the names against a new Zoom.</summary>
    public static string DiagnosticsPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EchoPanel", "zoom-diagnostics.txt");

    public void Start() => thread.Start();

    public void Toggle(ZoomPart part) => work.Writer.TryWrite(() => part switch
    {
        ZoomPart.Microphone => Press(ZoomReader.IsMicButton, s => s.Muted, Keys.A),
        ZoomPart.Camera => Press(ZoomReader.IsVideoButton, s => s.VideoOn, Keys.V),
        // Raise hand is inside the reactions panel, so Zoom's shortcut is the way in.
        ZoomPart.Hand => Shortcut(Keys.Y, keepFront: false),
        ZoomPart.Sharing => Share(),
        _ => Task.CompletedTask,
    });

    public void Join(ZoomMeeting meeting, string name) => work.Writer.TryWrite(() =>
    {
        lock (gate) { joining = name; joinedAt = DateTime.UtcNow; }
        Process.Start(new ProcessStartInfo(meeting.JoinUri.OriginalString) { UseShellExecute = true })?.Dispose();
        return Task.CompletedTask;
    });

    public void Leave() => work.Writer.TryWrite(LeaveMeeting);

    void Run()
    {
        var next = DateTime.MinValue;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                while (work.Reader.TryRead(out var job)) job().GetAwaiter().GetResult();
                if (DateTime.UtcNow >= next)
                {
                    next = DateTime.UtcNow + Poll;
                    Update(Watching ? Read() : ZoomState.NotRunning);
                }
            }
            catch (Exception e)
            {
                // Zoom closed a window under us, answered something unexpected, or isn't installed: try again next
                // time. Nothing Zoom does may take the companion down with it, so this thread never lets one out.
                Debug.WriteLine($"Zoom: {e.GetType().Name} {e.Message}");
            }
            WaitHandle.WaitAny([stop.Token.WaitHandle], 150);
        }
    }

    void Update(ZoomState read)
    {
        ZoomState now;
        lock (gate)
        {
            // The meeting keeps the name of the action that joined it; a join that came to nothing is forgotten after a minute.
            if (read.InMeeting && joining is not null) read = read with { Meeting = joining };
            else if (!read.InMeeting && (state.InMeeting || DateTime.UtcNow - joinedAt > TimeSpan.FromMinutes(1))) joining = null;
            if (read == state) return;
            state = now = read;
        }
        if (now.InMeeting && !diagnosed && (now.Muted is null || now.VideoOn is null))
        {
            diagnosed = true;
            WriteDiagnostics();
        }
        if (!now.InMeeting) diagnosed = false;
        Changed?.Invoke(this, now);
    }

    // ---- Reading

    ZoomState Read()
    {
        var windows = ZoomWindows();
        if (windows.Count == 0) return new ZoomState { Running = Process.GetProcessesByName("Zoom").Length > 0 };
        var nodes = new List<ZoomNode>();
        foreach (var w in windows.Where(w => w.InMeeting))
            Walk(w.Handle, w.Class, (_, node) => nodes.Add(node));
        return ZoomReader.Read(nodes, running: true);
    }

    sealed record Win(IntPtr Handle, string Class, string Title, bool InMeeting);

    /// <summary>Zoom's visible windows, with the meeting's child windows (its toolbar and video) after it.</summary>
    static List<Win> ZoomWindows()
    {
        var pids = Process.GetProcessesByName("Zoom").Select(p => { using (p) return (uint)p.Id; }).ToHashSet();
        var found = new List<Win>();
        if (pids.Count == 0) return found;
        Native.EnumWindows((h, _) =>
        {
            Native.GetWindowThreadProcessId(h, out var pid);
            if (!pids.Contains(pid) || !Native.IsWindowVisible(h)) return true;
            var cls = ClassOf(h);
            var meeting = ZoomReader.IsMeetingWindow(cls);
            found.Add(new Win(h, cls, TitleOf(h), meeting || cls == ZoomReader.LeaveWindow));
            if (meeting)
                Native.EnumChildWindows(h, (c, _) =>
                {
                    if (Native.IsWindowVisible(c)) found.Add(new Win(c, ClassOf(c), TitleOf(c), true));
                    return true;
                }, IntPtr.Zero);
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>Visits every accessible object in a window, with the object itself and the child id it answers for.</summary>
    static void Walk(IntPtr window, string windowClass, Action<(IAccessible Acc, object Child), ZoomNode> visit)
    {
        var iid = typeof(IAccessible).GUID;
        if (Native.AccessibleObjectFromWindow(window, Native.ObjidClient, ref iid, out var root) != 0 || root is not IAccessible acc) return;
        Walk(acc, windowClass, visit, 0);
    }

    static void Walk(IAccessible acc, string windowClass, Action<(IAccessible, object), ZoomNode> visit, int depth)
    {
        Visit(acc, Self, windowClass, visit);
        if (depth > 30) return;
        int count;
        try { count = acc.accChildCount; } catch (Exception e) when (Refused(e)) { return; }
        if (count <= 0) return;
        var children = new object[count];
        int got;
        try { if (Native.AccessibleChildren(acc, 0, count, children, out got) != 0) return; }
        catch (Exception e) when (Refused(e)) { return; }
        for (var i = 0; i < got; i++)
        {
            if (children[i] is IAccessible child) Walk(child, windowClass, visit, depth + 1);
            else if (children[i] is int id) Visit(acc, id, windowClass, visit);
        }
    }

    /// <summary>
    /// An object that wouldn't answer. Zoom answers E_NOTIMPL for some (which .NET raises as
    /// NotImplementedException), and an object can vanish mid-walk; either way it is skipped.
    /// </summary>
    static bool Refused(Exception e) => e is COMException or NotImplementedException or InvalidCastException or ArgumentException
        or InvalidOperationException or UnauthorizedAccessException or InvalidComObjectException;

    const int Self = 0;
    const int RolePushButton = 0x2B;
    const int StateInvisible = 0x8000;

    static void Visit(IAccessible acc, object child, string windowClass, Action<(IAccessible, object), ZoomNode> visit)
    {
        string? name = null;
        object? role = null, state = null;
        try { name = acc.get_accName(child); } catch (Exception e) when (Refused(e)) { }
        if (string.IsNullOrEmpty(name)) return;
        try { role = acc.get_accRole(child); } catch (Exception e) when (Refused(e)) { }
        try { state = acc.get_accState(child); } catch (Exception e) when (Refused(e)) { }
        visit((acc, child), new ZoomNode(windowClass, name, role is int r && r == RolePushButton, state is int st && (st & StateInvisible) != 0));
    }

    /// <summary>The first button in Zoom's meeting windows whose name passes <paramref name="match"/>.</summary>
    static (IAccessible Acc, object Child, IntPtr Window)? Find(Func<string, bool> match, Func<Win, bool>? where = null)
    {
        foreach (var w in ZoomWindows().Where(w => w.InMeeting && (where?.Invoke(w) ?? true)))
        {
            (IAccessible, object)? hit = null;
            Walk(w.Handle, w.Class, (target, node) => { if (hit is null && node.IsButton && match(node.Name)) hit = target; });
            if (hit is { } h) return (h.Item1, h.Item2, w.Handle);
        }
        return null;
    }

    static IntPtr MeetingWindow() =>
        ZoomWindows().FirstOrDefault(w => w.Class == ZoomReader.MeetingWindow)?.Handle
        ?? ZoomWindows().FirstOrDefault(w => ZoomReader.IsMeetingWindow(w.Class))?.Handle ?? IntPtr.Zero;

    // ---- Acting

    /// <summary>Presses a toolbar button and waits to see it work; if it didn't, sends Zoom's shortcut instead.</summary>
    async Task Press(Func<string, bool> button, Func<ZoomState, bool?> reading, Keys key)
    {
        var before = reading(Read());
        if (before is not null && Find(button) is { } found && DoDefault(found.Acc, found.Child))
        {
            var until = DateTime.UtcNow + Settle;
            while (DateTime.UtcNow < until)
            {
                await Task.Delay(150);
                var now = Read();
                if (reading(now) != before) { Update(now); return; }
            }
        }
        await Shortcut(key, keepFront: false);
    }

    async Task Share()
    {
        if (State.Sharing == true)
        {
            if (Find(ZoomReader.IsStopShareButton) is { } stopShare && DoDefault(stopShare.Acc, stopShare.Child)) return;
            await Shortcut(Keys.S, keepFront: false);
            return;
        }
        // Zoom's picker opens in front of the meeting, so the meeting comes to the front first and stays there.
        var meeting = MeetingWindow();
        if (meeting == IntPtr.Zero) return;
        BringToFront(meeting);
        if (Find(ZoomReader.IsShareButton) is { } share && DoDefault(share.Acc, share.Child) &&
            await Appears(ShareWindow, Settle)) return;
        await Shortcut(Keys.S, keepFront: true);
    }

    async Task LeaveMeeting()
    {
        if (!State.InMeeting) return;
        if (Find(ZoomReader.IsEndButton) is not { } end || !DoDefault(end.Acc, end.Child) ||
            !await Appears(ZoomReader.LeaveWindow, Settle))
            await Shortcut(Keys.Q, keepFront: true);

        // Zoom asks: "End meeting or leave meeting?" The answer is always to leave, never to end it for everyone.
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(4);
        while (DateTime.UtcNow < until)
        {
            await Task.Delay(200);
            if (Find(ZoomReader.IsLeaveConfirmButton, w => w.Class == ZoomReader.LeaveWindow) is { } leave)
            {
                if (!DoDefault(leave.Acc, leave.Child)) Click(leave.Acc, leave.Child);
                return;
            }
            if (!Read().InMeeting) return; // left without asking
        }
    }

    const string ShareWindow = "ZPShareEntranceClass";

    /// <summary>Whether a Zoom window of this class shows up within <paramref name="wait"/>.</summary>
    static async Task<bool> Appears(string windowClass, TimeSpan wait)
    {
        var until = DateTime.UtcNow + wait;
        while (DateTime.UtcNow < until)
        {
            if (ZoomWindows().Any(w => w.Class == windowClass)) return true;
            await Task.Delay(150);
        }
        return false;
    }

    static bool DoDefault(IAccessible acc, object child)
    {
        try { acc.accDoDefaultAction(child); return true; }
        catch (Exception e) when (Refused(e)) { return false; }
    }

    /// <summary>Clicks the middle of an accessible object, then puts the pointer back where it was.</summary>
    static void Click(IAccessible acc, object child)
    {
        try { acc.accLocation(out var x, out var y, out var w, out var h, child); Native.ClickAt(x + w / 2, y + h / 2); }
        catch (Exception e) when (Refused(e)) { }
    }

    /// <summary>Sends Alt+key to the meeting window: Zoom's shortcuts only work while it has the focus.</summary>
    async Task Shortcut(Keys key, bool keepFront)
    {
        var meeting = MeetingWindow();
        if (meeting == IntPtr.Zero) return;
        var before = Native.GetForegroundWindow();
        BringToFront(meeting);
        await Task.Delay(120);
        if (Native.GetForegroundWindow() != meeting && Native.GetAncestor(Native.GetForegroundWindow(), 2) != meeting) return; // Windows refused the focus: send nothing to whatever has it
        Native.AltChord((ushort)key);
        await Task.Delay(120);
        if (!keepFront && before != IntPtr.Zero && before != meeting) BringToFront(before);
    }

    static void BringToFront(IntPtr window)
    {
        if (Native.IsIconic(window)) Native.ShowWindow(window, 9 /* SW_RESTORE */);
        // Windows lets the app that last had input give the focus away; a tap of Alt counts as input for that rule.
        Native.TapAlt();
        Native.SetForegroundWindow(window);
    }

    enum Keys : ushort { A = 0x41, Q = 0x51, S = 0x53, V = 0x56, Y = 0x59 }

    // ---- Diagnostics

    /// <summary>Writes what Zoom's windows say about themselves, for matching the names against a Zoom that has changed them.</summary>
    public void WriteDiagnostics() => work.Writer.TryWrite(() =>
    {
        var text = new StringBuilder($"EchoPanel: Zoom's windows at {DateTime.Now:yyyy-MM-dd HH:mm:ss}{Environment.NewLine}");
        foreach (var w in ZoomWindows())
        {
            text.AppendLine($"## {w.Class} '{w.Title}'{(w.InMeeting ? " (meeting)" : "")}");
            if (w.InMeeting) Walk(w.Handle, w.Class, (_, node) => text.AppendLine($"  {(node.IsButton ? "button" : "      ")} {node.Name}"));
        }
        text.AppendLine($"Read as: {State}");
        Directory.CreateDirectory(Path.GetDirectoryName(DiagnosticsPath)!);
        File.WriteAllText(DiagnosticsPath, text.ToString());
        return Task.CompletedTask;
    });

    static string ClassOf(IntPtr h) { var s = new StringBuilder(256); Native.GetClassName(h, s, s.Capacity); return s.ToString(); }
    static string TitleOf(IntPtr h) { var s = new StringBuilder(256); Native.GetWindowText(h, s, s.Capacity); return s.ToString(); }

    public void Dispose()
    {
        stop.Cancel();
        thread.Join(TimeSpan.FromSeconds(2));
        stop.Dispose();
    }

    static class Native
    {
        public const uint ObjidClient = 0xFFFFFFFC;

        public delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
        [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent, EnumProc proc, IntPtr lParam);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hwnd, int cmd);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out Point p);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, Input[] inputs, int size);

        [DllImport("oleacc.dll")]
        public static extern int AccessibleObjectFromWindow(IntPtr hwnd, uint id, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? acc);

        [DllImport("oleacc.dll")]
        public static extern int AccessibleChildren(IAccessible container, int start, int count,
            [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.Struct, SizeParamIndex = 2)] object[] children, out int got);

        [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        struct Input { public uint Type; public InputUnion U; }

        [StructLayout(LayoutKind.Explicit)]
        struct InputUnion { [FieldOffset(0)] public MouseInput Mouse; [FieldOffset(0)] public KeyInput Key; }

        [StructLayout(LayoutKind.Sequential)]
        struct MouseInput { public int Dx, Dy; public uint Data, Flags, Time; public IntPtr Extra; }

        [StructLayout(LayoutKind.Sequential)]
        struct KeyInput { public ushort Vk, Scan; public uint Flags, Time; public IntPtr Extra; }

        const ushort VkMenu = 0x12;
        const uint KeyUp = 0x2;

        static Input Key(ushort vk, bool up) => new() { Type = 1, U = new InputUnion { Key = new KeyInput { Vk = vk, Flags = up ? KeyUp : 0 } } };
        static Input Mouse(uint flags) => new() { Type = 0, U = new InputUnion { Mouse = new MouseInput { Flags = flags } } };
        static void Send(params Input[] inputs) => SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());

        public static void TapAlt() => Send(Key(VkMenu, false), Key(VkMenu, true));
        public static void AltChord(ushort vk) => Send(Key(VkMenu, false), Key(vk, false), Key(vk, true), Key(VkMenu, true));

        public static void ClickAt(int x, int y)
        {
            GetCursorPos(out var was);
            SetCursorPos(x, y);
            Send(Mouse(0x2 /* left down */), Mouse(0x4 /* left up */));
            SetCursorPos(was.X, was.Y);
        }
    }
}

/// <summary>MSAA's IAccessible, declared here so the companion needs no WPF or Accessibility.dll reference. Order is the vtable's.</summary>
[ComImport, Guid("618736E0-3C3D-11CF-810C-00AA00389B71"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
public interface IAccessible
{
    [return: MarshalAs(UnmanagedType.IDispatch)] object get_accParent();
    int accChildCount { get; }
    [return: MarshalAs(UnmanagedType.IDispatch)] object get_accChild([MarshalAs(UnmanagedType.Struct)] object child);
    string get_accName([MarshalAs(UnmanagedType.Struct)] object child);
    string get_accValue([MarshalAs(UnmanagedType.Struct)] object child);
    string get_accDescription([MarshalAs(UnmanagedType.Struct)] object child);
    [return: MarshalAs(UnmanagedType.Struct)] object get_accRole([MarshalAs(UnmanagedType.Struct)] object child);
    [return: MarshalAs(UnmanagedType.Struct)] object get_accState([MarshalAs(UnmanagedType.Struct)] object child);
    string get_accHelp([MarshalAs(UnmanagedType.Struct)] object child);
    int get_accHelpTopic(out string helpFile, [MarshalAs(UnmanagedType.Struct)] object child);
    string get_accKeyboardShortcut([MarshalAs(UnmanagedType.Struct)] object child);
    [return: MarshalAs(UnmanagedType.Struct)] object get_accFocus();
    [return: MarshalAs(UnmanagedType.Struct)] object get_accSelection();
    string get_accDefaultAction([MarshalAs(UnmanagedType.Struct)] object child);
    void accSelect(int flags, [MarshalAs(UnmanagedType.Struct)] object child);
    void accLocation(out int left, out int top, out int width, out int height, [MarshalAs(UnmanagedType.Struct)] object child);
    [return: MarshalAs(UnmanagedType.Struct)] object accNavigate(int direction, [MarshalAs(UnmanagedType.Struct)] object start);
    [return: MarshalAs(UnmanagedType.Struct)] object accHitTest(int left, int top);
    void accDoDefaultAction([MarshalAs(UnmanagedType.Struct)] object child);
}
