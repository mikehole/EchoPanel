using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;

namespace EchoPanel.Core.EchoMuse;

/// <summary>What a <see cref="Satellite"/> sends through: the control plane (JSON) and the data plane (binary frames).</summary>
public interface ISatelliteLink
{
    /// <summary>Queues a control message; sent in order. False once the link has ended.</summary>
    bool SendControl(string json);

    /// <summary>Queues a data frame; sent in order. False once the link has ended.</summary>
    bool SendData(byte[] frame);
}

/// <summary>
/// One connection to the EchoMuse controller, as a device: <c>/control</c> opened first and the Show
/// registered on it, then <c>/data</c> from the same address once the controller has accepted it. Both
/// carry the link token. A receive is always pending on each socket, so the controller's WebSocket
/// pings are answered (it drops a connection after 30 s without a pong), and its JSON pings are
/// answered here too. Both sockets also ping the controller themselves (<see cref="KeepAlive"/>) and end the
/// connection when it stops answering: a controller that vanished without closing (Wi-Fi dropped, its PC lost
/// power, an emulator snapshot restored) would otherwise leave the Show waiting on a dead link for ever.
/// Messages and frames are raised on the receiving thread; sends are queued and written in order by one writer
/// per socket. Losing either socket ends the whole connection.
/// </summary>
public sealed class EchoMuseConnection : ISatelliteLink, IAsyncDisposable
{
    readonly Uri controlUri, dataUri;
    readonly EchoMuseAccess access;
    readonly HttpMessageInvoker invoker;
    readonly ClientWebSocket control = new();
    readonly ClientWebSocket data = new();
    readonly Channel<string> controlOut = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
    readonly Channel<byte[]> dataOut = Channel.CreateBounded<byte[]>(
        new BoundedChannelOptions(256) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });
    readonly CancellationTokenSource stop = new();
    readonly TaskCompletionSource<string> ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    int dataOpened;

    readonly Lock messageGate = new();
    Action<ControllerMessage>? message;
    List<ControllerMessage>? held = [];

    /// <summary>
    /// A control message, after pings have been answered. On the receiving thread, except that messages
    /// read before the first handler was added (the controller can answer the registration before
    /// <see cref="Open"/> has returned) are held and handed to that handler, in order, as it is added.
    /// </summary>
    public event Action<ControllerMessage>? Message
    {
        add
        {
            lock (messageGate)
            {
                message += value;
                if (held is not { } early) return;
                held = null;
                foreach (var m in early) value?.Invoke(m);
            }
        }
        remove { lock (messageGate) message -= value; }
    }

    void Deliver(ControllerMessage m)
    {
        Action<ControllerMessage>? to;
        lock (messageGate)
        {
            if (held is not null) { held.Add(m); return; }
            to = message;
        }
        to?.Invoke(m);
    }

    /// <summary>A data frame: its type and payload. On the receiving thread.</summary>
    public event Action<byte, ReadOnlyMemory<byte>>? Frame;

    /// <summary>Completes, with why, when the connection has ended for any reason.</summary>
    public Task<string> Ended => ended.Task;

    /// <summary>How often each socket pings the controller, and how long it waits for the pong.</summary>
    public static readonly TimeSpan KeepAlive = TimeSpan.FromSeconds(15);

    EchoMuseConnection(Uri baseUri, EchoMuseAccess access, HttpMessageInvoker invoker, TimeSpan keepAlive)
    {
        this.access = access;
        this.invoker = invoker;
        controlUri = new Uri(baseUri, EchoMuseProtocol.ControlPath);
        dataUri = new Uri(baseUri, EchoMuseProtocol.DataPath);
        foreach (var socket in new[] { control, data })
        {
            socket.Options.SetRequestHeader(EchoMuseProtocol.TokenHeader, access.Token);
            socket.Options.KeepAliveInterval = keepAlive;
            socket.Options.KeepAliveTimeout = keepAlive;
        }
    }

    /// <summary>The controller's device link: wss to the address and TLS port it reported.</summary>
    public static Uri LinkUri(EchoMuseAccess access) => new UriBuilder("wss", access.Host, access.TlsPort).Uri;

    /// <summary>
    /// Opens the control plane at <paramref name="baseUri"/> and registers. The data plane follows when the
    /// controller acknowledges. <paramref name="invoker"/> decides which certificate to trust
    /// (<see cref="EchoMuseTls.Handler"/>); tests pass their own, and a shorter <paramref name="keepAlive"/>
    /// than <see cref="KeepAlive"/>.
    /// </summary>
    public static async Task<EchoMuseConnection> Open(Uri baseUri, EchoMuseAccess access, string version, HttpMessageInvoker invoker, CancellationToken ct = default,
        TimeSpan? keepAlive = null)
    {
        var connection = new EchoMuseConnection(baseUri, access, invoker, keepAlive ?? KeepAlive);
        try
        {
            await connection.control.ConnectAsync(connection.controlUri, invoker, ct);
        }
        catch
        {
            connection.control.Dispose();
            connection.data.Dispose();
            throw;
        }
        connection.SendControl(EchoMuseProtocol.Register(access.DeviceId, version));
        _ = connection.Write(connection.control, connection.controlOut.Reader, (s, m, t) => s.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(m)), WebSocketMessageType.Text, true, t));
        _ = connection.ReadControl();
        return connection;
    }

    public bool SendControl(string json) => !stop.IsCancellationRequested && controlOut.Writer.TryWrite(json);

    public bool SendData(byte[] frame) => !stop.IsCancellationRequested && Volatile.Read(ref dataOpened) == 2 && dataOut.Writer.TryWrite(frame);

    async Task ReadControl()
    {
        var buffer = new byte[16 * 1024];
        var message = new MemoryStream();
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var result = await control.ReceiveAsync(buffer, stop.Token);
                if (result.MessageType == WebSocketMessageType.Close) { End("the controller closed the connection"); return; }
                message.Write(buffer, 0, result.Count);
                if (!result.EndOfMessage) continue;
                var text = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
                message.SetLength(0);
                if (result.MessageType != WebSocketMessageType.Text) continue;

                var read = EchoMuseProtocol.Read(text);
                switch (read)
                {
                    case Ping { Id: var id }:
                        SendControl(EchoMuseProtocol.Pong(id, Environment.TickCount64));
                        continue;
                    case Acked:
                        if (Interlocked.CompareExchange(ref dataOpened, 1, 0) == 0) _ = OpenData();
                        break;
                }
                Deliver(read);
            }
        }
        catch (Exception e) // anything: a reader that died without ending the connection would leave it hanging
        {
            End(stop.IsCancellationRequested ? "stopped" : $"the control connection dropped ({e.Message})");
        }
    }

    async Task OpenData()
    {
        try
        {
            await data.ConnectAsync(dataUri, invoker, stop.Token);
            await data.SendAsync(Encoding.UTF8.GetBytes(EchoMuseProtocol.Identify(access.DeviceId)), WebSocketMessageType.Text, true, stop.Token);
            Volatile.Write(ref dataOpened, 2);
            _ = Write(data, dataOut.Reader, (s, f, t) => s.SendAsync(new ArraySegment<byte>(f), WebSocketMessageType.Binary, true, t));
            await ReadData();
        }
        catch (Exception e) // anything, as above
        {
            End(stop.IsCancellationRequested ? "stopped" : $"the audio connection failed ({e.Message})");
        }
    }

    async Task ReadData()
    {
        var buffer = new byte[64 * 1024];
        var message = new MemoryStream();
        while (!stop.IsCancellationRequested)
        {
            var result = await data.ReceiveAsync(buffer, stop.Token);
            if (result.MessageType == WebSocketMessageType.Close) { End("the controller closed the audio connection"); return; }
            message.Write(buffer, 0, result.Count);
            if (!result.EndOfMessage) continue;
            if (result.MessageType == WebSocketMessageType.Binary && message.Length > 0)
            {
                var bytes = message.ToArray();
                Frame?.Invoke(bytes[0], bytes.AsMemory(1));
            }
            message.SetLength(0);
        }
    }

    async Task Write<T>(ClientWebSocket socket, ChannelReader<T> queue, Func<ClientWebSocket, T, CancellationToken, Task> send)
    {
        try
        {
            await foreach (var item in queue.ReadAllAsync(stop.Token)) await send(socket, item, stop.Token);
        }
        catch (Exception e) // anything, as above
        {
            End(stop.IsCancellationRequested ? "stopped" : $"sending failed ({e.Message})");
        }
    }

    void End(string why)
    {
        if (!ended.TrySetResult(why)) return;
        stop.Cancel();
        controlOut.Writer.TryComplete();
        dataOut.Writer.TryComplete();
        control.Abort();
        data.Abort();
    }

    public async ValueTask DisposeAsync()
    {
        End("stopped");
        await Task.Yield();
        control.Dispose();
        data.Dispose();
        stop.Dispose();
    }
}
