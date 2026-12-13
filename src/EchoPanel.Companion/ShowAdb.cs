using System.Net;
using System.Net.Sockets;
using EchoPanel.Core.Adb;

namespace EchoPanel.Companion;

/// <summary>
/// The companion's adb sessions with Shows, for updates and for Add a Show: one at a time (<see cref="Gate"/>),
/// each a TCP connection to the Show's adb port with this PC's key.
/// </summary>
public static class ShowAdb
{
    static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
    static readonly TimeSpan AllowTimeout = TimeSpan.FromMinutes(2);

    public const string AllowText = "Accept on the Show: tick Always allow, then Allow";

    /// <summary>Told once per Show, after its first install or update from this PC.</summary>
    public const string RootedHint = "If you turned on Rooted debugging during setup, turn it off now: " +
        "Settings → System → Advanced → Developer options. EchoPanel doesn't need it.";

    public static AdbSessionGate Gate { get; } = new();

    /// <summary>
    /// Connects to adb on <paramref name="host"/> (an address or a name) and signs in with this PC's key; when
    /// the Show doesn't know the key yet, <paramref name="onKeyOffered"/> is called while it asks its owner.
    /// </summary>
    /// <exception cref="ShowUnreachableException">Nothing answered on that address and port.</exception>
    /// <exception cref="AdbAuthTimeoutException">Not allowed on the Show in time.</exception>
    /// <exception cref="UnauthorizedAccessException">The Show refused the key.</exception>
    public static async Task<ShowSession> OpenAsync(string host, int port, Action onKeyOffered, CancellationToken ct)
    {
        var tcp = new TcpClient { NoDelay = true };
        try
        {
            // A Show that loses power mid-update sends nothing more: keepalive notices within a minute or so,
            // the adb connection's silence limit in any case.
            tcp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            tcp.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 30);
            tcp.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 5);
            try
            {
                using var connecting = CancellationTokenSource.CreateLinkedTokenSource(ct);
                connecting.CancelAfter(ConnectTimeout);
                await tcp.ConnectAsync(host, port, connecting.Token);
            }
            catch (Exception e) when (e is SocketException or OperationCanceledException && !ct.IsCancellationRequested)
            {
                throw new ShowUnreachableException($"Can't reach adb on {host}:{port}");
            }

            using var key = AdbKeyStore.LoadOrCreate();
            var adb = await AdbConnection.ConnectAsync(tcp.GetStream(), key, AdbKeyStore.Name, AllowTimeout, onKeyOffered, ct);
            return new ShowSession(tcp, adb);
        }
        catch
        {
            tcp.Dispose();
            throw;
        }
    }
}

/// <summary>An open adb session with a Show.</summary>
public sealed class ShowSession(TcpClient tcp, AdbConnection adb) : IAsyncDisposable
{
    public AdbDevice Device { get; } = new(adb);

    /// <summary>The address actually reached, for a Show typed by name.</summary>
    public string? RemoteAddress => (tcp.Client.RemoteEndPoint as IPEndPoint)?.Address is { } a
        ? (a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a).ToString()
        : null;

    public async ValueTask DisposeAsync()
    {
        await adb.DisposeAsync();
        tcp.Dispose();
    }
}

/// <summary>Nothing answered on a Show's adb address and port.</summary>
public sealed class ShowUnreachableException(string message) : IOException(message);
