using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using EchoPanel.Core.Adb;

namespace EchoPanel.Core.Tests;

/// <summary>
/// An adb device in memory, enough of adbd to test the companion's client against: the CNXN/AUTH
/// handshake, streams opened by service name, and output written back. Services run when their input
/// (if any) has arrived, then the device closes the stream.
/// </summary>
sealed class FakeAdbDevice : IAsyncDisposable
{
    readonly List<RSA> acceptedKeys = [];
    readonly Dictionary<uint, Open> streams = [];
    PipeEnd? end;
    Task? loop;
    long received, dropAfter = long.MaxValue;
    uint nextId = 100, lastClosedHostId;
    byte[] token = [];

    sealed record Open(string Service, uint HostId, MemoryStream Input);

    public bool RequireAuth { get; set; }
    public bool NeverAnswersKeyOffer { get; set; }
    /// <summary>Accepts the TCP connection and never answers CNXN, like a port that isn't adbd.</summary>
    public bool NeverAnswersConnect { get; set; }
    /// <summary>Takes a service's input, then says nothing more without closing: a Show that lost power or Wi-Fi.</summary>
    public bool GoesSilentAfterInput { get; set; }
    public bool SendLateCloseForPreviousStream { get; set; }
    public int MaxData { get; set; } = 256 * 1024;
    /// <summary>What the device says about itself in its CNXN.</summary>
    public string Banner { get; set; } = "device::ro.product.name=fake;features=cmd";

    /// <summary>What each service answers, given its input.</summary>
    public Dictionary<string, Func<byte[], string>> Services { get; } = [];

    /// <summary>How many bytes of input a service waits for before it answers (0 when absent).</summary>
    public Dictionary<string, int> InputLengths { get; } = [];

    public List<string> OpenedServices { get; } = [];
    public List<int> ReceivedWriteSizes { get; } = [];
    public int KeyOffers { get; private set; }

    /// <summary>Accepts signatures made with this key (in adb's own public key format).</summary>
    public void AcceptsKey(string androidPublicKey) => acceptedKeys.Add(FromAndroidPublicKey(androidPublicKey));

    /// <summary>Drops the connection once this many bytes of stream data have arrived from the host.</summary>
    public void DropAfterBytes(long bytes) => dropAfter = bytes;

    /// <summary>Starts the device and returns the host's end of the connection.</summary>
    public Stream Start()
    {
        var (host, device) = PipeEnd.Pair();
        end = device;
        loop = Task.Run(RunAsync);
        return host;
    }

    async Task RunAsync()
    {
        try
        {
            while (true)
            {
                var m = await AdbMessage.ReadAsync(end!, CancellationToken.None);
                await HandleAsync(m);
            }
        }
        catch (EndOfStreamException) { }
        catch (IOException) { }
    }

    async Task HandleAsync(AdbMessage m)
    {
        switch (m.Command)
        {
            case AdbMessage.Cnxn when NeverAnswersConnect:
                break;
            case AdbMessage.Cnxn when RequireAuth:
                await SendTokenAsync();
                break;
            case AdbMessage.Cnxn:
                await SendBannerAsync();
                break;
            case AdbMessage.Auth when m.Arg0 == 2:
                if (acceptedKeys.Any(k => k.VerifyHash(token, m.Data, HashAlgorithmName.SHA1, RSASignaturePadding.Pkcs1)))
                    await SendBannerAsync();
                else
                    await SendTokenAsync();
                break;
            case AdbMessage.Auth when m.Arg0 == 3:
                KeyOffers++;
                if (!NeverAnswersKeyOffer) await SendBannerAsync();
                break;
            case AdbMessage.Open:
                await OpenAsync(m.Arg0, Encoding.UTF8.GetString(m.Data).TrimEnd('\0'));
                break;
            case AdbMessage.Write:
                await WriteAsync(m);
                break;
            case AdbMessage.Close:
                if (streams.Remove(m.Arg1, out var closed)) lastClosedHostId = closed.HostId;
                break;
        }
    }

    Task SendBannerAsync() =>
        SendAsync(new AdbMessage(AdbMessage.Cnxn, 0x01000001, (uint)MaxData, Encoding.UTF8.GetBytes(Banner + "\0")));

    Task SendTokenAsync()
    {
        token = RandomNumberGenerator.GetBytes(20);
        return SendAsync(new AdbMessage(AdbMessage.Auth, 1, 0, token));
    }

    async Task OpenAsync(uint hostId, string service)
    {
        OpenedServices.Add(service);
        if (SendLateCloseForPreviousStream && lastClosedHostId != 0)
            await SendAsync(new AdbMessage(AdbMessage.Close, 0, lastClosedHostId, []));
        if (!Services.ContainsKey(service))
        {
            await SendAsync(new AdbMessage(AdbMessage.Close, 0, hostId, []));
            return;
        }
        var id = nextId++;
        var open = new Open(service, hostId, new MemoryStream());
        streams[id] = open;
        await SendAsync(new AdbMessage(AdbMessage.Okay, id, hostId, []));
        if (InputLengths.GetValueOrDefault(service) == 0) await AnswerAsync(id, open);
    }

    async Task WriteAsync(AdbMessage m)
    {
        ReceivedWriteSizes.Add(m.Data.Length);
        received += m.Data.Length;
        if (received > dropAfter)
        {
            end!.Dispose();
            return;
        }
        if (!streams.TryGetValue(m.Arg1, out var open)) return;
        open.Input.Write(m.Data);
        await SendAsync(new AdbMessage(AdbMessage.Okay, m.Arg1, open.HostId, []));
        if (open.Input.Length >= InputLengths.GetValueOrDefault(open.Service) && !GoesSilentAfterInput) await AnswerAsync(m.Arg1, open);
    }

    async Task AnswerAsync(uint id, Open open)
    {
        var output = Encoding.UTF8.GetBytes(Services[open.Service](open.Input.ToArray()));
        for (var at = 0; at < output.Length; at += MaxData)
            await SendAsync(new AdbMessage(AdbMessage.Write, id, open.HostId, output[at..Math.Min(output.Length, at + MaxData)]));
        await SendAsync(new AdbMessage(AdbMessage.Close, id, open.HostId, []));
    }

    async Task SendAsync(AdbMessage m) => await end!.WriteAsync(m.ToBytes());

    static RSA FromAndroidPublicKey(string text)
    {
        var raw = Convert.FromBase64String(text);
        var words = BitConverter.ToInt32(raw, 0);
        var modulus = raw.AsSpan(8, words * 4).ToArray();
        Array.Reverse(modulus);
        var e = BitConverter.ToUInt32(raw, 8 + words * 8);
        var exponent = new System.Numerics.BigInteger(e).ToByteArray(isUnsigned: true, isBigEndian: true);
        var rsa = RSA.Create();
        rsa.ImportParameters(new RSAParameters { Modulus = modulus, Exponent = exponent });
        return rsa;
    }

    public async ValueTask DisposeAsync()
    {
        end?.Dispose();
        if (loop is not null) await loop;
        foreach (var k in acceptedKeys) k.Dispose();
    }
}

/// <summary>One end of a two-way in-memory connection; disposing either end closes both directions.</summary>
sealed class PipeEnd : Stream
{
    readonly Channel<byte[]> incoming, outgoing;
    byte[] current = [];
    int offset;

    PipeEnd(Channel<byte[]> incoming, Channel<byte[]> outgoing) => (this.incoming, this.outgoing) = (incoming, outgoing);

    public static (PipeEnd A, PipeEnd B) Pair()
    {
        var ab = Channel.CreateUnbounded<byte[]>();
        var ba = Channel.CreateUnbounded<byte[]>();
        return (new PipeEnd(ba, ab), new PipeEnd(ab, ba));
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        while (offset == current.Length)
        {
            if (!await incoming.Reader.WaitToReadAsync(ct)) return 0;
            if (incoming.Reader.TryRead(out var next)) (current, offset) = (next, 0);
        }
        var n = Math.Min(buffer.Length, current.Length - offset);
        current.AsMemory(offset, n).CopyTo(buffer);
        offset += n;
        return n;
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) =>
        outgoing.Writer.TryWrite(buffer.ToArray()) ? ValueTask.CompletedTask : throw new IOException("The connection is closed.");

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
        ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
        WriteAsync(buffer.AsMemory(offset, count), ct).AsTask();
    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count, default).GetAwaiter().GetResult();
    public override void Write(byte[] buffer, int offset, int count) => WriteAsync(buffer, offset, count, default).GetAwaiter().GetResult();

    protected override void Dispose(bool disposing)
    {
        outgoing.Writer.TryComplete();
        incoming.Writer.TryComplete();
        base.Dispose(disposing);
    }

    public override bool CanRead => true;
    public override bool CanWrite => true;
    public override bool CanSeek => false;
    public override void Flush() { }
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
