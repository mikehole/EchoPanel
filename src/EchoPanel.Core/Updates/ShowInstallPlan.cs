using System.Net;
using System.Net.Sockets;

namespace EchoPanel.Core.Updates;

/// <summary>One of the PC's network adapters, as Add a Show's search sees it.</summary>
public sealed record AdapterInfo(IPAddress Address, int PrefixLength, bool IsUp, bool HasGateway);

public enum DeviceKind { EchoShow5, Emulator, Other }

public enum InstallStep
{
    /// <summary>EchoPanel isn't on the device.</summary>
    Install,
    /// <summary>An older build from the same signer: install over it, keeping its data.</summary>
    Update,
    /// <summary>Signed by another build: only removing it (and its data) first lets the release on.</summary>
    Replace,
    /// <summary>The same signer with this build or a newer one: nothing to install.</summary>
    AlreadyHas,
}

/// <summary>Add a Show's decisions: which addresses to search, what a device is, and what installing on it means.</summary>
public static class ShowInstallPlan
{
    public const int DefaultPort = 5555;

    /// <summary>
    /// The addresses to try: the hosts of each IPv4 adapter that is up and has a default gateway (Docker, WSL
    /// and Hyper-V switches have none), its subnet cut to the /24 around the PC when bigger, without the
    /// subnet's network and broadcast addresses or the PC's own.
    /// </summary>
    public static IReadOnlyList<IPAddress> SweepAddresses(IEnumerable<AdapterInfo> adapters)
    {
        var usable = adapters.Where(a => a.IsUp && a.HasGateway && a.Address.AddressFamily == AddressFamily.InterNetwork).ToList();
        var own = usable.Select(a => a.Address).ToHashSet();
        var found = new List<IPAddress>();
        var seen = new HashSet<IPAddress>();
        foreach (var adapter in usable)
        {
            var prefix = Math.Clamp(adapter.PrefixLength, 24, 32);
            var address = ToUInt(adapter.Address);
            var mask = prefix == 32 ? uint.MaxValue : ~(uint.MaxValue >> prefix);
            var network = address & mask;
            var broadcast = network | ~mask;
            for (var host = network + 1; host < broadcast; host++)
            {
                var ip = FromUInt(host);
                if (!own.Contains(ip) && seen.Add(ip)) found.Add(ip);
            }
        }
        return found;
    }

    static uint ToUInt(IPAddress address)
    {
        var b = address.GetAddressBytes();
        return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
    }

    static IPAddress FromUInt(uint value) => new([(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value]);

    /// <summary>
    /// What a device is, from its <c>ro.product.device</c> and processor: an Echo Show 5 is <c>checkers</c>; an
    /// emulator is <c>generic…</c>, <c>emu…</c> or x86_64.
    /// </summary>
    public static DeviceKind Kind(string? device, string? abi)
    {
        device = device?.Trim();
        if (device == "checkers") return DeviceKind.EchoShow5;
        if (abi?.Trim() == "x86_64" ||
            device is not null && (device.StartsWith("generic", StringComparison.Ordinal) || device.StartsWith("emu", StringComparison.Ordinal)))
            return DeviceKind.Emulator;
        return DeviceKind.Other;
    }

    /// <summary>
    /// What to do with what's installed. The signer is checked before the build: a development build's number
    /// comes from the commit count just as a release's does, so one made after the latest release looks
    /// newer and would hide its different signer. An unknown signer on either side counts as the same; the
    /// install itself still reports a mismatch.
    /// </summary>
    public static InstallStep Decide(ReleaseVersion target, int? installedBuild, uint? installedSigner, uint? releaseSigner)
    {
        if (installedBuild is not { } installed) return InstallStep.Install;
        if (installedSigner is { } theirs && releaseSigner is { } ours && theirs != ours) return InstallStep.Replace;
        return installed < target.Build ? InstallStep.Update : InstallStep.AlreadyHas;
    }

    /// <summary>
    /// Checks a typed address and port: an IPv4 address or a host name, and a port from 1 to 65535 (empty
    /// means <see cref="DefaultPort"/>). A name is resolved when connecting.
    /// </summary>
    public static bool TryParseTarget(string address, string port, out string host, out int portNumber, out string? problem)
    {
        host = address.Trim();
        portNumber = DefaultPort;
        problem = null;
        if (host.Length == 0)
            problem = "Type the Show's address, from Settings → About tablet → IP address.";
        else if (host.All(c => char.IsAsciiDigit(c) || c == '.')
                 ? !(host.Split('.').Length == 4 && IPAddress.TryParse(host, out _))
                 : Uri.CheckHostName(host) != UriHostNameType.Dns)
            problem = $"“{host}” isn't an address. It looks like 192.168.1.111.";
        else if (port.Trim() is { Length: > 0 } typed && (!int.TryParse(typed, out portNumber) || portNumber is < 1 or > 65535))
            problem = "The port is a number from 1 to 65535; adb on a Show uses 5555.";
        if (problem is not null) portNumber = DefaultPort;
        return problem is null;
    }
}
