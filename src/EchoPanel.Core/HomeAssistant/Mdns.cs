using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace EchoPanel.Core.HomeAssistant;

/// <summary>A resource record from a DNS message, the kinds DNS-SD uses.</summary>
public abstract record DnsRecord(string Name);
public sealed record PtrRecord(string Name, string Target) : DnsRecord(Name);
public sealed record SrvRecord(string Name, ushort Port, string Target) : DnsRecord(Name);
public sealed record TxtRecord(string Name, IReadOnlyDictionary<string, string> Values) : DnsRecord(Name);
public sealed record AddressRecord(string Name, IPAddress Address) : DnsRecord(Name);

/// <summary>
/// Just enough DNS (RFC 1035) to ask the local network who offers a service (RFC 6762 multicast DNS,
/// RFC 6763 service discovery) and read the answers. A one-shot query from a port other than 5353
/// is a "legacy unicast" query: responders answer it straight back to that port, so this needs no
/// share of the port Windows' own responder holds.
/// </summary>
public static class Mdns
{
    public static readonly IPEndPoint Group = new(IPAddress.Parse("224.0.0.251"), 5353);

    const ushort TypeA = 1, TypePtr = 12, TypeTxt = 16, TypeAaaa = 28, TypeSrv = 33, ClassIn = 1;
    const int MaxNameLength = 255, MaxPointerJumps = 32;

    /// <summary>A query for the PTR records of a service type such as "_home-assistant._tcp.local".</summary>
    public static byte[] Query(string serviceType, ushort id)
    {
        var message = new List<byte>(64);
        Span<byte> header = stackalloc byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(header, id);
        BinaryPrimitives.WriteUInt16BigEndian(header[4..], 1); // one question
        message.AddRange(header.ToArray());
        foreach (var label in serviceType.TrimEnd('.').Split('.'))
        {
            var bytes = Encoding.UTF8.GetBytes(label);
            if (bytes.Length is 0 or > 63) throw new ArgumentException($"“{label}” isn't a DNS label.", nameof(serviceType));
            message.Add((byte)bytes.Length);
            message.AddRange(bytes);
        }
        message.Add(0);
        message.AddRange([0, (byte)TypePtr, 0, (byte)ClassIn]);
        return message.ToArray();
    }

    /// <summary>
    /// The answer, authority and additional records of a DNS message. A message that is cut short or
    /// malformed gives the records read before the fault, never an exception: it came off the network.
    /// </summary>
    public static IReadOnlyList<DnsRecord> Parse(ReadOnlySpan<byte> message)
    {
        var records = new List<DnsRecord>();
        if (message.Length < 12) return records;
        int questions = BinaryPrimitives.ReadUInt16BigEndian(message[4..]);
        int count = BinaryPrimitives.ReadUInt16BigEndian(message[6..])
                  + BinaryPrimitives.ReadUInt16BigEndian(message[8..])
                  + BinaryPrimitives.ReadUInt16BigEndian(message[10..]);
        var at = 12;
        for (var i = 0; i < questions; i++)
        {
            if (ReadName(message, ref at) is null || at + 4 > message.Length) return records;
            at += 4;
        }
        for (var i = 0; i < count; i++)
        {
            if (ReadName(message, ref at) is not { } name || at + 10 > message.Length) return records;
            var type = BinaryPrimitives.ReadUInt16BigEndian(message[at..]);
            var length = BinaryPrimitives.ReadUInt16BigEndian(message[(at + 8)..]);
            at += 10;
            if (at + length > message.Length) return records;
            var dataStart = at;
            var data = message.Slice(at, length);
            at += length;

            switch (type)
            {
                case TypePtr:
                    var p = dataStart;
                    if (ReadName(message, ref p) is { } target) records.Add(new PtrRecord(name, target));
                    break;
                case TypeSrv when length >= 7:
                    var s = dataStart + 6;
                    if (ReadName(message, ref s) is { } host)
                        records.Add(new SrvRecord(name, BinaryPrimitives.ReadUInt16BigEndian(data[4..]), host));
                    break;
                case TypeTxt:
                    records.Add(new TxtRecord(name, ReadTxt(data)));
                    break;
                case TypeA when length == 4:
                case TypeAaaa when length == 16:
                    records.Add(new AddressRecord(name, new IPAddress(data)));
                    break;
            }
        }
        return records;
    }

    /// <summary>A name, following compression pointers (RFC 1035 4.1.4); null if it is malformed or loops.</summary>
    static string? ReadName(ReadOnlySpan<byte> message, ref int at)
    {
        var labels = new StringBuilder();
        var position = at;
        int? resume = null;
        var jumps = 0;
        while (true)
        {
            if (position >= message.Length) return null;
            int length = message[position];
            if ((length & 0xC0) == 0xC0)
            {
                if (position + 1 >= message.Length || ++jumps > MaxPointerJumps) return null;
                resume ??= position + 2;
                position = ((length & 0x3F) << 8) | message[position + 1];
                continue;
            }
            if ((length & 0xC0) != 0) return null; // the reserved label types
            if (length == 0)
            {
                at = resume ?? position + 1;
                return labels.Length == 0 ? "." : labels.ToString();
            }
            if (position + 1 + length > message.Length) return null;
            labels.Append(Encoding.UTF8.GetString(message.Slice(position + 1, length))).Append('.');
            if (labels.Length > MaxNameLength) return null;
            position += 1 + length;
        }
    }

    /// <summary>TXT strings as key=value pairs (RFC 6763 6.3): keys are case-insensitive, and the first of a repeated key wins.</summary>
    static Dictionary<string, string> ReadTxt(ReadOnlySpan<byte> data)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var at = 0;
        while (at < data.Length)
        {
            int length = data[at];
            if (at + 1 + length > data.Length) break;
            var entry = Encoding.UTF8.GetString(data.Slice(at + 1, length));
            at += 1 + length;
            var equals = entry.IndexOf('=');
            var key = equals < 0 ? entry : entry[..equals];
            if (key.Length > 0) values.TryAdd(key, equals < 0 ? "" : entry[(equals + 1)..]);
        }
        return values;
    }

    /// <summary>
    /// Asks the local network once and gathers every record that comes back within <paramref name="listen"/>.
    /// It asks two ways at once, because responders differ: as a full participant on port 5353 (shared
    /// with Windows' own responder), hearing the multicast answers; and from a port of its own, which a
    /// responder that supports legacy unicast answers directly.
    /// </summary>
    public static async Task<IReadOnlyList<DnsRecord>> AskAsync(string serviceType, TimeSpan listen, CancellationToken ct = default)
    {
        // Asked on every interface: left to itself, Windows sends multicast out of one it chooses,
        // which on a PC with WSL, Hyper-V or a disconnected Ethernet port is often not the LAN.
        var interfaces = Interfaces();
        var sockets = new List<UdpClient>();
        try
        {
            try
            {
                var shared = new UdpClient(AddressFamily.InterNetwork);
                shared.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                shared.Client.Bind(new IPEndPoint(IPAddress.Any, Group.Port));
                foreach (var (_, address) in interfaces)
                {
                    try { shared.JoinMulticastGroup(Group.Address, address); }
                    catch (SocketException) { }
                }
                sockets.Add(shared);
                await SendOnEach(shared, Query(serviceType, 0), interfaces, ct); // a multicast query has id 0 (RFC 6762 18.1)
            }
            catch (SocketException) { } // the port can't be shared here: legacy unicast alone

            var own = new UdpClient(new IPEndPoint(IPAddress.Any, 0));
            sockets.Add(own);
            await SendOnEach(own, Query(serviceType, (ushort)Random.Shared.Next(1, ushort.MaxValue)), interfaces, ct);

            using var window = CancellationTokenSource.CreateLinkedTokenSource(ct);
            window.CancelAfter(listen);
            var heard = await Task.WhenAll(sockets.Select(s => Listen(s, window.Token)));
            ct.ThrowIfCancellationRequested();
            return heard.SelectMany(r => r).ToList();
        }
        finally
        {
            foreach (var s in sockets) s.Dispose();
        }
    }

    /// <summary>The IPv4 interfaces that are up and can multicast, with an address on each.</summary>
    static List<(int Index, IPAddress Address)> Interfaces()
    {
        var found = new List<(int, IPAddress)>();
        try
        {
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    !n.SupportsMulticast || !n.Supports(NetworkInterfaceComponent.IPv4))
                    continue;
                var props = n.GetIPProperties();
                var v4 = props.GetIPv4Properties();
                var address = props.UnicastAddresses.Select(a => a.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
                if (v4 is not null && address is not null) found.Add((v4.Index, address));
            }
        }
        catch (NetworkInformationException) { }
        return found;
    }

    static async Task SendOnEach(UdpClient udp, byte[] query, List<(int Index, IPAddress Address)> interfaces, CancellationToken ct)
    {
        if (interfaces.Count == 0)
        {
            await udp.SendAsync(query, Group, ct);
            return;
        }
        foreach (var (index, _) in interfaces)
        {
            try
            {
                // IP_MULTICAST_IF takes an interface index in network byte order when it is below 2^24.
                udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, IPAddress.HostToNetworkOrder(index));
                await udp.SendAsync(query, Group, ct);
            }
            catch (SocketException) { } // an interface that can't send: the others still can
        }
    }

    static async Task<List<DnsRecord>> Listen(UdpClient udp, CancellationToken until)
    {
        var records = new List<DnsRecord>();
        try
        {
            while (true)
            {
                var reply = await udp.ReceiveAsync(until);
                records.AddRange(Parse(reply.Buffer));
            }
        }
        catch (OperationCanceledException) { }
        catch (SocketException) { }
        return records;
    }
}
