using System.Security.Cryptography;
using System.Text;

namespace EchoPanel.Core.Adb;

/// <summary>
/// A connection to adbd on a device, as the adb tool's own client makes one: the CNXN/AUTH handshake,
/// then one stream at a time, each opened by service name (<c>shell:…</c>, <c>exec:…</c>). Written from
/// AOSP's protocol.txt, so the companion needs neither Google's adb nor a server running on the PC.
/// </summary>
public sealed class AdbConnection : IAsyncDisposable
{
    const uint Version = 0x01000001;
    const int OurMaxData = 256 * 1024;

    /// <summary>
    /// How long a device may say nothing while it owes an answer, unless the caller says otherwise. Long
    /// enough for a Show to install an app (it says nothing until it's done); a Show that lost power or
    /// Wi-Fi never answers at all, and without a limit the companion would wait for it forever.
    /// </summary>
    public static readonly TimeSpan DefaultSilence = TimeSpan.FromMinutes(3);

    readonly Stream transport;
    readonly TimeSpan silence;
    readonly SemaphoreSlim gate = new(1, 1);
    uint nextId = 1;

    AdbConnection(Stream transport, TimeSpan silence)
    {
        this.transport = transport;
        this.silence = silence;
    }

    /// <summary>What the device said about itself in its CNXN, e.g. <c>device::ro.product.name=…;features=…</c>.</summary>
    public string Banner { get; private set; } = "";

    /// <summary>The most data the device takes in one message.</summary>
    public int MaxData { get; private set; } = 4096;

    /// <summary>
    /// Connects over <paramref name="transport"/>, which this connection then owns. Signs the device's
    /// challenge with <paramref name="key"/>; when the device doesn't know the key, offers it (named
    /// <paramref name="keyName"/>), calls <paramref name="onKeyOffered"/> so the person can be told to allow
    /// it on the device, and waits up to <paramref name="authTimeout"/> for them to.
    /// </summary>
    /// <exception cref="AdbAuthTimeoutException">The key was offered and not allowed in time.</exception>
    /// <exception cref="AdbTimeoutException">The device said nothing for longer than <paramref name="silence"/>
    /// (<see cref="DefaultSilence"/>) when it owed an answer, here or in any later command.</exception>
    /// <exception cref="UnauthorizedAccessException">The device refused the key.</exception>
    public static async Task<AdbConnection> ConnectAsync(Stream transport, RSA key, string keyName, TimeSpan authTimeout,
        Action? onKeyOffered, CancellationToken ct, TimeSpan? silence = null)
    {
        var connection = new AdbConnection(transport, silence ?? DefaultSilence);
        try
        {
            await connection.HandshakeAsync(key, keyName, authTimeout, onKeyOffered, ct);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// Learns whether the device on <paramref name="transport"/> (which this owns and closes) is adb, and
    /// whether it already allows <paramref name="key"/>, without ever offering the key: offering it is what
    /// makes a device ask its owner to allow this PC, so a search must never do it. Signs the device's
    /// challenge once; a device that knows the key answers with its banner, one that doesn't sends another
    /// challenge. Null when it isn't adb or says nothing within <paramref name="timeout"/>.
    /// </summary>
    public static async Task<AdbProbeResult?> ProbeAsync(Stream transport, RSA key, TimeSpan timeout, CancellationToken ct)
    {
        await using var connection = new AdbConnection(transport, timeout);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            await connection.SendConnectAsync(limit.Token);
            var signed = false;
            while (true)
            {
                var m = await AdbMessage.ReadAsync(transport, limit.Token);
                if (m.Command == AdbMessage.Cnxn)
                    return new AdbProbeResult(true, AdbBanner.Parse(Encoding.UTF8.GetString(m.Data)));
                if (m.Command != AdbMessage.Auth || m.Arg0 != 1) return null;
                // A second challenge: the signature wasn't known. Stop here; the key is never offered.
                if (signed) return new AdbProbeResult(false, new Dictionary<string, string>());
                await connection.SendAsync(AdbMessage.Auth, 2, 0, AdbKey.Sign(key, m.Data), limit.Token);
                signed = true;
            }
        }
        // Whatever goes wrong with one device (a challenge that can't be signed, a garbled banner, a dropped
        // connection, the timeout) means only "not a Show we can use"; it mustn't end the caller's search.
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested) { return null; }
    }

    Task SendConnectAsync(CancellationToken ct) => SendAsync(AdbMessage.Cnxn, Version, OurMaxData, "host::features=cmd\0"u8.ToArray(), ct);

    async Task HandshakeAsync(RSA key, string keyName, TimeSpan authTimeout, Action? onKeyOffered, CancellationToken ct)
    {
        await SendConnectAsync(ct);
        var signed = false;
        var offered = false;
        while (true)
        {
            AdbMessage m;
            if (!offered) m = await ReadAsync(ct);
            else
            {
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
                wait.CancelAfter(authTimeout);
                try { m = await AdbMessage.ReadAsync(transport, wait.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new AdbAuthTimeoutException("The device wasn't told to allow this PC in time.");
                }
            }

            if (m.Command == AdbMessage.Cnxn)
            {
                MaxData = (int)Math.Clamp(m.Arg1, 1u, (uint)OurMaxData);
                Banner = Encoding.UTF8.GetString(m.Data).TrimEnd('\0');
                return;
            }
            if (m.Command != AdbMessage.Auth || m.Arg0 != 1)
                throw new InvalidDataException($"Unexpected adb message {m.Command:x8} while connecting.");

            if (!signed)
            {
                await SendAsync(AdbMessage.Auth, 2, 0, AdbKey.Sign(key, m.Data), ct);
                signed = true;
            }
            else if (!offered)
            {
                await SendAsync(AdbMessage.Auth, 3, 0, Encoding.UTF8.GetBytes(AdbKey.AndroidPublicKey(key) + " " + keyName + "\0"), ct);
                offered = true;
                onKeyOffered?.Invoke();
            }
            else throw new UnauthorizedAccessException("The device refused this PC's key.");
        }
    }

    /// <summary>Runs a service and returns everything it wrote until it closed the stream.</summary>
    /// <exception cref="AdbRefusedException">The device refused to open the service.</exception>
    public async Task<string> RunAsync(string service, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            var stream = await OpenAsync(service, ct);
            var output = new MemoryStream();
            await ReadToCloseAsync(stream, output, ct);
            return Encoding.UTF8.GetString(output.ToArray());
        }
        finally { gate.Release(); }
    }

    /// <summary>
    /// Runs a service that reads input (such as <c>exec:cmd package install -S &lt;length&gt;</c>): writes
    /// <paramref name="length"/> bytes of <paramref name="input"/> in pieces of at most <see cref="MaxData"/>,
    /// waiting for the device to take each, then returns everything the service wrote until it closed.
    /// </summary>
    public async Task<string> RunWithInputAsync(string service, Stream input, long length, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            var stream = await OpenAsync(service, ct);
            var output = new MemoryStream();
            var buffer = new byte[MaxData];
            for (long sent = 0; sent < length;)
            {
                var piece = (int)Math.Min(buffer.Length, length - sent);
                await input.ReadExactlyAsync(buffer.AsMemory(0, piece), ct);
                await SendAsync(AdbMessage.Write, stream.Local, stream.Remote, buffer[..piece], ct);
                sent += piece;
                while (true)
                {
                    var m = await ReadForAsync(stream.Local, ct);
                    if (m.Command == AdbMessage.Okay) break;
                    if (m.Command == AdbMessage.Write)
                    {
                        output.Write(m.Data);
                        await SendAsync(AdbMessage.Okay, stream.Local, stream.Remote, [], ct);
                        continue;
                    }
                    if (m.Command == AdbMessage.Close)
                    {
                        await SendAsync(AdbMessage.Close, stream.Local, stream.Remote, [], ct);
                        throw new IOException($"The device closed {service} after {sent:N0} of {length:N0} bytes: " +
                            Encoding.UTF8.GetString(output.ToArray()).Trim());
                    }
                }
            }
            await ReadToCloseAsync(stream, output, ct);
            return Encoding.UTF8.GetString(output.ToArray());
        }
        finally { gate.Release(); }
    }

    readonly record struct OpenStream(uint Local, uint Remote);

    async Task<OpenStream> OpenAsync(string service, CancellationToken ct)
    {
        var local = nextId++;
        await SendAsync(AdbMessage.Open, local, 0, Encoding.UTF8.GetBytes(service + "\0"), ct);
        var m = await ReadForAsync(local, ct);
        if (m.Command == AdbMessage.Close) throw new AdbRefusedException($"The device refused {service}.");
        if (m.Command != AdbMessage.Okay) throw new InvalidDataException($"Unexpected adb message {m.Command:x8} opening {service}.");
        return new OpenStream(local, m.Arg0);
    }

    async Task ReadToCloseAsync(OpenStream stream, MemoryStream into, CancellationToken ct)
    {
        while (true)
        {
            var m = await ReadForAsync(stream.Local, ct);
            if (m.Command == AdbMessage.Write)
            {
                into.Write(m.Data);
                await SendAsync(AdbMessage.Okay, stream.Local, stream.Remote, [], ct);
            }
            else if (m.Command == AdbMessage.Close)
            {
                await SendAsync(AdbMessage.Close, stream.Local, stream.Remote, [], ct);
                return;
            }
        }
    }

    /// <summary>
    /// The next message for stream <paramref name="local"/>. Others are dropped: a device may still send
    /// a CLSE for a stream that has already closed, and it must not be read as an answer to this one.
    /// </summary>
    async Task<AdbMessage> ReadForAsync(uint local, CancellationToken ct)
    {
        while (true)
        {
            var m = await ReadAsync(ct);
            if (m.Arg1 == local) return m;
        }
    }

    /// <summary>The next message, if the device sends one within the silence limit.</summary>
    async Task<AdbMessage> ReadAsync(CancellationToken ct)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
        wait.CancelAfter(silence);
        try { return await AdbMessage.ReadAsync(transport, wait.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new AdbTimeoutException($"The device said nothing for {silence.TotalSeconds:0.#} s.");
        }
    }

    Task SendAsync(uint command, uint arg0, uint arg1, byte[] data, CancellationToken ct) =>
        transport.WriteAsync(new AdbMessage(command, arg0, arg1, data).ToBytes(), ct).AsTask();

    public async ValueTask DisposeAsync()
    {
        await transport.DisposeAsync();
        gate.Dispose();
    }
}

/// <summary>A device offered this PC's key to allow, and nobody allowed it in time.</summary>
public sealed class AdbAuthTimeoutException(string message) : TimeoutException(message);

/// <summary>The device said nothing for longer than the connection's silence limit while it owed an answer.</summary>
public sealed class AdbTimeoutException(string message) : TimeoutException(message);

/// <summary>The device refused to open a service (it answered OPEN with CLSE).</summary>
public sealed class AdbRefusedException(string message) : IOException(message);
