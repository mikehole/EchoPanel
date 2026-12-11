using System.Diagnostics;
using System.Runtime.InteropServices;
using EchoPanel.Core.Pc;

namespace EchoPanel.Companion.Platforms.Windows;

/// <summary>
/// The PC's sound outputs, and which one each app plays through, as Windows' Volume mixer sets it
/// ("App volume and device preferences"). Windows has no public way to do this: the mixer uses the
/// audio policy's own factory, which EarTrumpet and others use the same way. Its interface changed id in
/// Windows 11 (build 21390), so both are asked for. Nothing here throws: a failure reads as "can't tell".
/// </summary>
public static class SoundRouting
{
    // How the policy names an output: its Core Audio id wrapped as a device interface path.
    const string Token = @"\\?\SWD#MMDEVAPI#";
    const string RenderInterface = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";

    /// <summary>The outputs Windows can play through now (plugged in, or connected over Bluetooth), by name.</summary>
    public static IReadOnlyList<SoundOutput> Outputs()
    {
        var outputs = new List<SoundOutput>();
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            if (enumerator.EnumAudioEndpoints(0 /* render */, 1 /* active */, out var devices) != 0 || devices is null) return outputs;
            devices.GetCount(out var count);
            for (uint i = 0; i < count; i++)
            {
                if (devices.Item(i, out var device) != 0 || device is null) continue;
                if (device.GetId(out var idPointer) != 0) continue;
                var id = Marshal.PtrToStringUni(idPointer);
                Marshal.FreeCoTaskMem(idPointer);
                if (id is null) continue;
                outputs.Add(new SoundOutput(id, FriendlyName(device) ?? id));
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { Debug.WriteLine($"Sound: outputs {e.Message}"); }
        return outputs;
    }

    /// <summary>The output Windows plays through when an app has none of its own.</summary>
    public static string? DefaultOutput()
    {
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            if (enumerator.GetDefaultAudioEndpoint(0, 1 /* multimedia */, out var device) != 0 || device is null) return null;
            if (device.GetId(out var idPointer) != 0) return null;
            var id = Marshal.PtrToStringUni(idPointer);
            Marshal.FreeCoTaskMem(idPointer);
            return id;
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { Debug.WriteLine($"Sound: default {e.Message}"); return null; }
    }

    /// <summary>Whether <paramref name="app"/> is running, and the output it plays through (null for Windows' default).</summary>
    public static AppSound Read(string app)
    {
        var pids = Processes(app);
        if (pids.Count == 0) return new AppSound(app, false, null);
        if (Policy() is not { } policy) return new AppSound(app, true, null);
        // Windows keeps the choice per app, so any of its processes says; the first one set wins.
        foreach (var pid in pids)
        {
            try
            {
                if (policy.Get(policy.Factory, pid, 0 /* render */, 1 /* multimedia */, out var hstring) != 0) continue;
                var path = TakeString(hstring);
                if (!string.IsNullOrEmpty(path)) return new AppSound(app, true, Unwrap(path));
            }
            catch (Exception e) when (e is COMException or InvalidCastException) { }
        }
        return new AppSound(app, true, null);
    }

    /// <summary>
    /// Sends <paramref name="app"/>'s sound to <paramref name="outputId"/>, or back to Windows' default when
    /// null. Returns why it couldn't, or null.
    /// </summary>
    public static string? Move(string app, string? outputId)
    {
        var pids = Processes(app);
        if (pids.Count == 0) return $"{app} isn't open.";
        if (Policy() is not { } policy) return "This version of Windows doesn't let the companion choose an app's output.";
        var path = outputId is null ? null : Token + outputId + RenderInterface;
        var moved = 0;
        foreach (var pid in pids)
        {
            var hstring = IntPtr.Zero;
            try
            {
                if (path is not null && WindowsCreateString(path, (uint)path.Length, out hstring) != 0) continue;
                // Both roles, as the Volume mixer sets them: media players ask for either.
                var multimedia = policy.Set(policy.Factory, pid, 0, 1 /* multimedia */, hstring);
                var console = policy.Set(policy.Factory, pid, 0, 0 /* console */, hstring);
                if (multimedia == 0 && console == 0) moved++;
            }
            catch (Exception e) when (e is COMException or InvalidCastException) { Debug.WriteLine($"Sound: move {e.Message}"); }
            finally
            {
                if (hstring != IntPtr.Zero) WindowsDeleteString(hstring);
            }
        }
        return moved > 0 ? null : "Windows wouldn't move its sound.";
    }

    static List<uint> Processes(string app)
    {
        var pids = new List<uint>();
        foreach (var process in Process.GetProcessesByName(app))
        {
            pids.Add((uint)process.Id);
            process.Dispose();
        }
        return pids;
    }

    static string Unwrap(string path)
    {
        if (path.StartsWith(Token, StringComparison.OrdinalIgnoreCase)) path = path[Token.Length..];
        if (path.EndsWith(RenderInterface, StringComparison.OrdinalIgnoreCase)) path = path[..^RenderInterface.Length];
        return path;
    }

    static string? FriendlyName(IMMDevice device)
    {
        if (device.OpenPropertyStore(0 /* read */, out var store) != 0 || store is null) return null;
        var key = new PropertyKey { Format = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };   // PKEY_Device_FriendlyName
        var value = new PropVariant();
        try
        {
            if (store.GetValue(ref key, out value) != 0) return null;
            return value.Type == 31 /* VT_LPWSTR */ ? Marshal.PtrToStringUni(value.Pointer) : null;
        }
        finally
        {
            PropVariantClear(ref value);
        }
    }

    /// <summary>The audio policy's factory, and its two per-app methods.</summary>
    sealed record AudioPolicy(IntPtr Factory, SetEndpoint Set, GetEndpoint Get);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int SetEndpoint(IntPtr self, uint processId, int flow, int role, IntPtr deviceId);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int GetEndpoint(IntPtr self, uint processId, int flow, int role, out IntPtr deviceId);

    static AudioPolicy? policy;
    static bool policyAsked;
    static readonly Lock gate = new();

    /// <summary>
    /// The factory's interface, as Windows lays it out: IUnknown's three methods, IInspectable's three,
    /// nineteen this doesn't use, then SetPersistedDefaultAudioEndpoint (slot 25) and
    /// GetPersistedDefaultAudioEndpoint (26). The same in Windows 10 and 11, under different ids, so the
    /// methods are called through the table rather than a declared interface (which would ask for one id).
    /// </summary>
    static AudioPolicy? Policy()
    {
        lock (gate)
        {
            if (policyAsked) return policy;
            policyAsked = true;
            const string name = "Windows.Media.Internal.AudioPolicyConfig";
            if (WindowsCreateString(name, (uint)name.Length, out var className) != 0) return null;
            try
            {
                // Windows 11's id (build 21390 on), then Windows 10's.
                foreach (var iid in new[] { new Guid("ab3d4648-e242-459f-b02f-541c70306324"), new Guid("2a59116d-6c4f-45e0-a74f-707e3fef9258") })
                {
                    var wanted = iid;
                    if (RoGetActivationFactory(className, ref wanted, out var factory) != 0 || factory == IntPtr.Zero) continue;
                    // Kept for the companion's lifetime: the factory is a singleton of the audio service.
                    var table = Marshal.ReadIntPtr(factory);
                    policy = new AudioPolicy(factory,
                        Marshal.GetDelegateForFunctionPointer<SetEndpoint>(Marshal.ReadIntPtr(table, 25 * IntPtr.Size)),
                        Marshal.GetDelegateForFunctionPointer<GetEndpoint>(Marshal.ReadIntPtr(table, 26 * IntPtr.Size)));
                    return policy;
                }
            }
            catch (Exception e) when (e is COMException or ArgumentException) { Debug.WriteLine($"Sound: policy {e.Message}"); }
            finally { WindowsDeleteString(className); }
            return null;
        }
    }

    static string? TakeString(IntPtr hstring)
    {
        if (hstring == IntPtr.Zero) return null;
        try
        {
            var buffer = WindowsGetStringRawBuffer(hstring, out var length);
            return Marshal.PtrToStringUni(buffer, (int)length);
        }
        finally { WindowsDeleteString(hstring); }
    }

    [DllImport("combase.dll", PreserveSig = true)]
    static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);

    [DllImport("combase.dll", PreserveSig = true)]
    static extern int WindowsCreateString([MarshalAs(UnmanagedType.LPWStr)] string source, uint length, out IntPtr hstring);

    [DllImport("combase.dll", PreserveSig = true)]
    static extern int WindowsDeleteString(IntPtr hstring);

    [DllImport("combase.dll", PreserveSig = true)]
    static extern IntPtr WindowsGetStringRawBuffer(IntPtr hstring, out uint length);

    [DllImport("ole32.dll", PreserveSig = true)]
    static extern int PropVariantClear(ref PropVariant value);

    // Core Audio, shared with PcControl's volume: .NET allows one managed class per COM class, so a second
    // declaration of the enumerator elsewhere in the companion would fail to cast.
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    internal class MMDeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection? devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice? device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object? instance);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore? store);
        [PreserveSig] int GetId(out IntPtr id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PropertyKey
    {
        public Guid Format;
        public int Id;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct PropVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public IntPtr Pointer;
    }
}
