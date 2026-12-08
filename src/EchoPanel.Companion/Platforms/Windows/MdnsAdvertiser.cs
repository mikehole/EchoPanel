using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using EchoPanel.Core.Link;

namespace EchoPanel.Companion.Platforms.Windows;

/// <summary>
/// Announces the companion on the LAN as <see cref="PanelLink.ServiceType"/>, through Windows' own
/// DNS-SD API (dnsapi, Windows 10 1809 and later), so no mDNS responder of our own has to share
/// port 5353 with the one Windows already runs. Re-announces when the PC's address changes.
/// </summary>
public sealed class MdnsAdvertiser(string companionId, string name, int port) : IDisposable
{
    const uint DnsQueryRequestVersion1 = 1;
    const uint DnsRequestPending = 9506;

    // Kept in a field so the delegate outlives every registration that can call it.
    static readonly RegisterComplete Completed = (_, _, instance) => { if (instance != IntPtr.Zero) DnsServiceFreeInstance(instance); };

    readonly Lock gate = new();
    IntPtr request;   // DNS_SERVICE_REGISTER_REQUEST, unmanaged: Windows holds on to it until deregistration
    IntPtr instance;  // DNS_SERVICE_INSTANCE
    bool disposed;

    public string? Problem { get; private set; }

    public void Start()
    {
        NetworkChange.NetworkAddressChanged += OnAddressChanged;
        Register();
    }

    void OnAddressChanged(object? sender, EventArgs e) => Register();

    void Register()
    {
        lock (gate)
        {
            if (disposed) return;
            Deregister();
            if (LanAddress() is not { } ip) { Problem = "No network address to announce."; return; }

            var machine = Environment.MachineName;
            var keys = new[] { PanelLink.IdKey, PanelLink.NameKey };
            var values = new[] { companionId, name };
            var ip4 = BitConverter.ToUInt32(ip.GetAddressBytes()); // IP4_ADDRESS is in network order, as the bytes are
            instance = DnsServiceConstructInstance(
                $"EchoPanel on {machine}.{PanelLink.ServiceType}.local", $"{machine}.local",
                ref ip4, IntPtr.Zero, (ushort)port, 0, 0, (uint)keys.Length, keys, values);
            if (instance == IntPtr.Zero) { Problem = "Windows couldn't build the mDNS announcement."; return; }

            request = Marshal.AllocHGlobal(Marshal.SizeOf<RegisterRequest>());
            Marshal.StructureToPtr(new RegisterRequest
            {
                Version = DnsQueryRequestVersion1,
                InterfaceIndex = 0,
                ServiceInstance = instance,
                Callback = Marshal.GetFunctionPointerForDelegate(Completed),
            }, request, fDeleteOld: false);

            var status = DnsServiceRegister(request, IntPtr.Zero);
            Problem = status == DnsRequestPending ? null : $"Windows refused the mDNS announcement (error {status}).";
        }
    }

    void Deregister()
    {
        if (request == IntPtr.Zero) return;
        DnsServiceDeRegister(request, IntPtr.Zero);
        // Windows may still be finishing with the request, so it is left allocated: a few bytes
        // per address change is the price of never freeing memory it can still read.
        request = IntPtr.Zero;
        instance = IntPtr.Zero;
    }

    /// <summary>The IPv4 address of the interface the default route goes out of.</summary>
    static IPAddress? LanAddress() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
        .Select(n => n.GetIPProperties())
        .Where(p => p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
        .SelectMany(p => p.UnicastAddresses)
        .Select(a => a.Address)
        .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);

    public void Dispose()
    {
        NetworkChange.NetworkAddressChanged -= OnAddressChanged;
        lock (gate)
        {
            Deregister();
            disposed = true;
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate void RegisterComplete(uint status, IntPtr context, IntPtr instance);

    [StructLayout(LayoutKind.Sequential)]
    struct RegisterRequest
    {
        public uint Version;
        public uint InterfaceIndex;
        public IntPtr ServiceInstance;
        public IntPtr Callback;
        public IntPtr Context;
        public IntPtr Credentials;
        public int UnicastEnabled;
    }

    [DllImport("dnsapi.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr DnsServiceConstructInstance(string serviceName, string hostName, ref uint ip4, IntPtr ip6,
        ushort port, ushort priority, ushort weight, uint propertiesCount, string[] keys, string[] values);

    [DllImport("dnsapi.dll")]
    static extern uint DnsServiceRegister(IntPtr request, IntPtr cancel);

    [DllImport("dnsapi.dll")]
    static extern uint DnsServiceDeRegister(IntPtr request, IntPtr cancel);

    [DllImport("dnsapi.dll")]
    static extern void DnsServiceFreeInstance(IntPtr instance);
}
