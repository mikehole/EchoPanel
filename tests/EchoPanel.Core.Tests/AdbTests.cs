using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using EchoPanel.Core.Adb;

namespace EchoPanel.Core.Tests;

public sealed class AdbTests
{
    static readonly string FixtureKey = Path.Combine(AppContext.BaseDirectory, "Fixtures", "adb", "test-adbkey");

    internal static RSA LoadTestKey()
    {
        var rsa = RSA.Create();
        rsa.ImportFromPem(File.ReadAllText(FixtureKey));
        return rsa;
    }

    internal static Task<AdbConnection> ConnectAsync(FakeAdbDevice device, RSA key, Action? onKeyOffered = null, int authTimeoutMs = 5000) =>
        AdbConnection.ConnectAsync(device.Start(), key, "test", TimeSpan.FromMilliseconds(authTimeoutMs), onKeyOffered, CancellationToken.None);

    [Fact]
    public void Public_key_matches_adbs_own_format()
    {
        using var key = LoadTestKey();
        var official = File.ReadAllText(FixtureKey + ".pub").Split(' ')[0];
        Assert.Equal(official, AdbKey.AndroidPublicKey(key));
    }

    [Fact]
    public void Header_carries_magic_and_byte_sum()
    {
        var payload = "shell:id\0"u8.ToArray();
        var bytes = new AdbMessage(AdbMessage.Open, 1, 0, payload).ToBytes();
        Assert.Equal(AdbMessage.Open ^ 0xFFFFFFFF, BitConverter.ToUInt32(bytes, 20));
        Assert.Equal((uint)payload.Sum(b => b), BitConverter.ToUInt32(bytes, 16));
        Assert.Equal(24 + payload.Length, bytes.Length);
    }

    [Fact]
    public async Task Connects_with_a_signature_the_device_accepts()
    {
        using var key = LoadTestKey();
        await using var device = new FakeAdbDevice { RequireAuth = true };
        device.AcceptsKey(AdbKey.AndroidPublicKey(key));
        var offered = 0;

        await using var adb = await ConnectAsync(device, key, () => offered++);

        Assert.Equal(0, offered);
        Assert.Equal(0, device.KeyOffers);
        Assert.StartsWith("device::", adb.Banner);
    }

    [Fact]
    public async Task Offers_the_key_when_the_signature_is_unknown()
    {
        using var key = LoadTestKey();
        await using var device = new FakeAdbDevice { RequireAuth = true };
        var offered = 0;

        await using var adb = await ConnectAsync(device, key, () => offered++);

        Assert.Equal(1, offered);
        Assert.Equal(1, device.KeyOffers);
        Assert.StartsWith("device::", adb.Banner);
    }

    [Fact]
    public async Task Key_offer_with_no_answer_times_out()
    {
        using var key = LoadTestKey();
        await using var device = new FakeAdbDevice { RequireAuth = true, NeverAnswersKeyOffer = true };
        var clock = Stopwatch.StartNew();

        await Assert.ThrowsAsync<AdbAuthTimeoutException>(() => ConnectAsync(device, key, authTimeoutMs: 200));

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), $"took {clock.Elapsed}");
    }

    [Fact]
    public async Task Runs_a_command_and_returns_its_output()
    {
        using var key = LoadTestKey();
        await using var device = new FakeAdbDevice();
        device.Services["shell:echo hi"] = _ => "hi\n";
        await using var adb = await ConnectAsync(device, key);

        Assert.Equal("hi\n", await adb.RunAsync("shell:echo hi", CancellationToken.None));
    }

    [Fact]
    public async Task Ignores_a_late_close_for_an_earlier_stream()
    {
        using var key = LoadTestKey();
        await using var device = new FakeAdbDevice { SendLateCloseForPreviousStream = true };
        device.Services["shell:echo one"] = _ => "one\n";
        device.Services["shell:echo two"] = _ => "two\n";
        await using var adb = await ConnectAsync(device, key);

        Assert.Equal("one\n", await adb.RunAsync("shell:echo one", CancellationToken.None));
        Assert.Equal("two\n", await adb.RunAsync("shell:echo two", CancellationToken.None));
    }

    [Fact]
    public async Task Refused_service_throws()
    {
        using var key = LoadTestKey();
        await using var device = new FakeAdbDevice();
        await using var adb = await ConnectAsync(device, key);

        await Assert.ThrowsAsync<AdbRefusedException>(() => adb.RunAsync("nonsense:", CancellationToken.None));
    }

    [Fact]
    public async Task Streams_input_in_pieces_no_bigger_than_maxdata()
    {
        using var key = LoadTestKey();
        await using var device = new FakeAdbDevice { MaxData = 4096 };
        var input = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Range(0, 2000).Select(i => $"{i % 10}abcdefghi")));
        Assert.Equal(20_000, input.Length);
        device.Services["exec:cat"] = bytes => Encoding.ASCII.GetString(bytes);
        device.InputLengths["exec:cat"] = input.Length;
        await using var adb = await ConnectAsync(device, key);

        var output = await adb.RunWithInputAsync("exec:cat", new MemoryStream(input), input.Length, CancellationToken.None);

        Assert.Equal(Encoding.ASCII.GetString(input), output);
        Assert.Equal(4096, adb.MaxData);
        Assert.All(device.ReceivedWriteSizes, size => Assert.True(size <= 4096, $"a write of {size} bytes"));
        Assert.Equal(5, device.ReceivedWriteSizes.Count);
    }
}
