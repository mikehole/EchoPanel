using System.Runtime.InteropServices;
using System.Text;
using EchoPanel.Core.Pc;

namespace EchoPanel.Companion.Platforms.Windows;

/// <summary>Runs shell work on a single-threaded apartment, which shell extensions may expect.</summary>
static class Sta
{
    /// <summary>The result of <paramref name="work"/>, or the default when it takes longer than <paramref name="wait"/>.</summary>
    public static T? Run<T>(Func<T> work, TimeSpan wait)
    {
        T? result = default;
        var thread = new Thread(() => result = work()) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join(wait);
        return result;
    }
}

/// <summary>
/// An app's open window, found from what a shortcut opens, and brought to the front: so a tile that
/// opens an app switches to it when it is already open rather than starting a second copy.
/// </summary>
public static class AppWindows
{
    /// <summary>
    /// Brings the app <paramref name="target"/> opens to the front when one of its windows is open.
    /// False when none is, and the app is the caller's to start.
    /// </summary>
    public static bool SwitchTo(string target)
    {
        var window = Sta.Run(() => Find(target), TimeSpan.FromSeconds(5));
        if (window == IntPtr.Zero) return false;
        if (IsIconic(window)) ShowWindow(window, 9 /* SW_RESTORE */);
        // Windows lets the app that last had input give the focus away; a tap of Alt counts as input for that rule.
        TapAlt();
        return SetForegroundWindow(window);
    }

    /// <summary>
    /// The app's topmost window. A window is the app's when it says it is (its AppUserModelID, which
    /// a Store app's frame and many desktop apps carry), or when its program is the one the shortcut
    /// starts. Only windows on the taskbar count: visible, not owned by another, not a tool window,
    /// not cloaked (a Store app's frame left behind when it closed, or a window on another desktop).
    /// </summary>
    static IntPtr Find(string target)
    {
        var appId = PcApps.IdOf(target);
        var program = ProgramOf(target);
        if (appId is null && program is null) return IntPtr.Zero;
        var found = IntPtr.Zero;
        EnumWindows((window, _) =>
        {
            if (!OnTaskbar(window)) return true;
            if ((appId is not null && string.Equals(AppIdOf(window), appId, StringComparison.OrdinalIgnoreCase))
                || (program is not null && string.Equals(ProgramOf(window), program, StringComparison.OrdinalIgnoreCase)))
            {
                found = window;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>
    /// The program a target starts: a program's own path; a shortcut's, or a Start app's, target as the
    /// shell gives it (a Store app has none, and is found by its id); a bare name such as "notepad"
    /// found on the PATH. Null for anything else: a document, a folder, a web address.
    /// </summary>
    static string? ProgramOf(string target)
    {
        if (PcApps.IdOf(target) is not null || target.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            return LinkTarget(target) is { } linked && linked.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? linked : null;
        if (target.Contains("://", StringComparison.Ordinal)) return null;
        if (Path.IsPathRooted(target)) return target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(target) ? Path.GetFullPath(target) : null;
        var name = Path.HasExtension(target) ? target : target + ".exe";
        if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || name.IndexOfAny(['\\', '/']) >= 0) return null;
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var path = Path.Combine(folder, name);
                if (File.Exists(path)) return Path.GetFullPath(path);
            }
            catch (ArgumentException)
            {
            }
        }
        return null;
    }

    static readonly PropertyKey LinkTargetParsingPath = new(new Guid("b9b4b3fc-2b51-4a42-b5d8-324146afcf25"), 2);
    static readonly PropertyKey AppUserModelId = new(new Guid("9f4c2855-9f79-4b39-a8d0-e1d42de1d5f3"), 5);

    /// <summary>What a shortcut, or an app in the Applications folder, points at, as the shell says.</summary>
    static string? LinkTarget(string target)
    {
        if (SHGetPropertyStoreFromParsingName(target, IntPtr.Zero, 0 /* GPS_DEFAULT */, typeof(IPropertyStore).GUID, out var store) != 0 || store is null)
            return null;
        try { return Text(store, LinkTargetParsingPath); }
        finally { Marshal.ReleaseComObject(store); }
    }

    static string? AppIdOf(IntPtr window)
    {
        if (SHGetPropertyStoreForWindow(window, typeof(IPropertyStore).GUID, out var store) != 0 || store is null) return null;
        try { return Text(store, AppUserModelId); }
        finally { Marshal.ReleaseComObject(store); }
    }

    static string? Text(IPropertyStore store, PropertyKey key)
    {
        var value = new PropVariant();
        try
        {
            if (store.GetValue(ref key, ref value) != 0) return null;
            return value.Type == 31 /* VT_LPWSTR */ && value.Value != IntPtr.Zero ? Marshal.PtrToStringUni(value.Value) : null;
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            PropVariantClear(ref value);
        }
    }

    static string? ProgramOf(IntPtr window)
    {
        GetWindowThreadProcessId(window, out var processId);
        var process = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, processId);
        if (process == IntPtr.Zero) return null;
        try
        {
            var path = new StringBuilder(1024);
            var size = path.Capacity;
            return QueryFullProcessImageName(process, 0, path, ref size) ? path.ToString(0, size) : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    static bool OnTaskbar(IntPtr window)
    {
        if (!IsWindowVisible(window) || GetWindow(window, 4 /* GW_OWNER */) != IntPtr.Zero || GetWindowTextLength(window) == 0) return false;
        if ((GetWindowLongPtr(window, -20 /* GWL_EXSTYLE */).ToInt64() & 0x80 /* WS_EX_TOOLWINDOW */) != 0) return false;
        return DwmGetWindowAttribute(window, 14 /* DWMWA_CLOAKED */, out var cloaked, sizeof(int)) != 0 || cloaked == 0;
    }

    static void TapAlt()
    {
        const ushort VkMenu = 0x12;
        Input[] inputs = [Key(VkMenu, false), Key(VkMenu, true)];
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());

        static Input Key(ushort vk, bool up) => new() { Type = 1, Keyboard = new KeyboardInput { Vk = vk, Flags = up ? 2u : 0u } };
    }

    [StructLayout(LayoutKind.Sequential)]
    readonly struct PropertyKey(Guid format, uint id)
    {
        readonly Guid format = format;
        readonly uint id = id;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PropVariant
    {
        public ushort Type;
        ushort reserved1, reserved2, reserved3;
        public IntPtr Value;
        IntPtr more;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Input
    {
        public uint Type;
        public KeyboardInput Keyboard;
        // The union's largest member is the mouse input; pad to its size.
        long padding;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct KeyboardInput
    {
        public ushort Vk, Scan;
        public uint Flags, Time;
        public IntPtr Extra;
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, ref PropVariant value);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
        [PreserveSig] int Commit();
    }

    delegate bool EnumWindowsProc(IntPtr window, IntPtr data);

    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc callback, IntPtr data);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, uint relation);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextLength(IntPtr window);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int size);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant value);

    [DllImport("shell32.dll")]
    static extern int SHGetPropertyStoreForWindow(IntPtr window, [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? store);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr bindContext, int flags, [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? store);
}
