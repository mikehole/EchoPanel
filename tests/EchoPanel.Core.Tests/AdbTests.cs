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

    internal static Task<AdbConnection> ConnectAsync(FakeAdbDevice device, RSA key, Action? onKeyOffered = null, int authTimeoutMs = 5000,
        int silenceMs = 5000) =>
        AdbConnection.ConnectAsync(device.Start(), key, "test", TimeSpan.FromMilliseconds(authTimeoutMs), onKeyOffered, CancellationToken.None,
            TimeSpan.FromMilliseconds(silenceMs));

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
    public async Task Listener_that_never_answers_the_connect_times_out()
    {
        using var key = LoadTestKey();
        await using var device = new FakeAdbDevice { NeverAnswersConnect = true };
        var clock = Stopwatch.StartNew();

        var e = await Assert.ThrowsAsync<AdbTimeoutException>(() => ConnectAsync(device, key, silenceMs: 200));

        Assert.IsAssignableFrom<TimeoutException>(e);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), $"took {clock.Elapsed}");
    }

    [Fact]
    public async Task Device_that_goes_silent_during_a_command_times_out()
    {
        using var key = LoadTestKey();
        await using var device = new FakeAdbDevice();
        device.Services["exec:cmd package install -r -S 10"] = _ => "Success";
        device.InputLengths["exec:cmd package install -r -S 10"] = 10;
        device.GoesSilentAfterInput = true;
        await using var adb = await ConnectAsync(device, key, silenceMs: 200);
        var clock = Stopwatch.StartNew();

        await Assert.ThrowsAsync<AdbTimeoutException>(() =>
            adb.RunWithInputAsync("exec:cmd package install -r -S 10", new MemoryStream(new byte[10]), 10, CancellationToken.None));

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), $"took {clock.Elapsed}");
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

    // AdbDevice: the only operations the companion runs on a Show.

    const string Home = "shell:cmd package resolve-activity --brief -a android.intent.action.MAIN -c android.intent.category.HOME";

    static async Task<(FakeAdbDevice Fake, AdbConnection Connection, AdbDevice Device)> DeviceAsync(Action<FakeAdbDevice> setup)
    {
        var fake = new FakeAdbDevice();
        setup(fake);
        var key = LoadTestKey();
        var connection = await ConnectAsync(fake, key);
        return (fake, connection, new AdbDevice(connection));
    }

    [Fact]
    public async Task Reads_the_installed_version_code()
    {
        var (fake, connection, device) = await DeviceAsync(f =>
        {
            f.Services["shell:dumpsys package com.mikehole.echopanel"] = _ => "Packages:\n  Package [com.mikehole.echopanel] (1a2b):\n    versionCode=57 minSdk=30 targetSdk=36\n";
            f.Services["shell:dumpsys package com.example.absent"] = _ => "";
        });
        await using (fake) await using (connection)
        {
            Assert.Equal(57, await device.GetInstalledVersionCodeAsync(AdbDevice.Package, CancellationToken.None));
            Assert.Null(await device.GetInstalledVersionCodeAsync("com.example.absent", CancellationToken.None));
        }
    }

    [Fact]
    public async Task Install_streams_the_apk_and_reports_success()
    {
        var apk = RandomNumberGenerator.GetBytes(10_000);
        byte[]? received = null;
        var (fake, connection, device) = await DeviceAsync(f =>
        {
            f.MaxData = 4096;
            f.Services[$"exec:cmd package install -r -S {apk.Length}"] = bytes => { received = bytes; return "Success\n"; };
            f.InputLengths[$"exec:cmd package install -r -S {apk.Length}"] = apk.Length;
        });
        await using (fake) await using (connection)
        {
            var result = await device.InstallAsync(new MemoryStream(apk), apk.Length, CancellationToken.None);

            Assert.Equal(InstallOutcome.Installed, result.Outcome);
            Assert.Equal(apk, received);
        }
    }

    [Fact]
    public async Task Signature_mismatch_is_reported_as_such()
    {
        const string android = "Failure [INSTALL_FAILED_UPDATE_INCOMPATIBLE: Package com.mikehole.echopanel signatures do not match previously installed version; ignoring!]";
        var (fake, connection, device) = await DeviceAsync(f =>
        {
            f.Services["exec:cmd package install -r -S 10"] = _ => android + "\n";
            f.InputLengths["exec:cmd package install -r -S 10"] = 10;
        });
        await using (fake) await using (connection)
        {
            var result = await device.InstallAsync(new MemoryStream(new byte[10]), 10, CancellationToken.None);

            Assert.Equal(InstallOutcome.SignatureMismatch, result.Outcome);
            Assert.Contains("INSTALL_FAILED_UPDATE_INCOMPATIBLE", result.Message);
        }
    }

    [Fact]
    public async Task Other_install_failures_are_reported_as_failed()
    {
        var (fake, connection, device) = await DeviceAsync(f =>
        {
            f.Services["exec:cmd package install -r -S 10"] = _ => "Failure [INSTALL_FAILED_INSUFFICIENT_STORAGE]\n";
            f.InputLengths["exec:cmd package install -r -S 10"] = 10;
        });
        await using (fake) await using (connection)
        {
            var result = await device.InstallAsync(new MemoryStream(new byte[10]), 10, CancellationToken.None);

            Assert.Equal(InstallOutcome.Failed, result.Outcome);
            Assert.Contains("INSUFFICIENT_STORAGE", result.Message);
        }
    }

    [Fact]
    public async Task Install_that_loses_the_connection_reports_failure_and_sends_nothing_else()
    {
        var apk = new byte[20_000];
        var (fake, connection, device) = await DeviceAsync(f =>
        {
            f.MaxData = 4096;
            f.Services[$"exec:cmd package install -r -S {apk.Length}"] = _ => "Success\n";
            f.InputLengths[$"exec:cmd package install -r -S {apk.Length}"] = apk.Length;
            f.DropAfterBytes(apk.Length / 2);
        });
        await using (fake) await using (connection)
        {
            var result = await device.InstallAsync(new MemoryStream(apk), apk.Length, CancellationToken.None);

            Assert.Equal(InstallOutcome.Failed, result.Outcome);
            Assert.Equal([$"exec:cmd package install -r -S {apk.Length}"], fake.OpenedServices);
        }
    }

    [Fact]
    public async Task Never_asks_for_uninstall_clear_or_downgrade()
    {
        var (fake, connection, device) = await DeviceAsync(f =>
        {
            f.Services["shell:getprop ro.product.cpu.abi"] = _ => "armeabi-v7a\n";
            f.Services["shell:dumpsys package com.mikehole.echopanel"] = _ => "versionCode=57\n";
            f.Services["exec:cmd package install -r -S 4"] = _ => "Success\n";
            f.InputLengths["exec:cmd package install -r -S 4"] = 4;
            f.Services[Home] = _ => "com.mikehole.echopanel/.MainActivity\n";
            f.Services[$"shell:cmd package set-home-activity {AdbDevice.MainActivity}"] = _ => "Success\n";
            f.Services[$"shell:am start -n {AdbDevice.MainActivity}"] = _ => "Starting: Intent\n";
            f.Services[$"shell:am start -n {AdbDevice.MainActivity} --es echopanel.pair 9f0ffa489b7f4c56a9159e4587959322"] = _ => "Starting: Intent\n";
        });
        await using (fake) await using (connection)
        {
            await device.GetPropertyAsync("ro.product.cpu.abi", CancellationToken.None);
            await device.GetInstalledVersionCodeAsync(AdbDevice.Package, CancellationToken.None);
            await device.InstallAsync(new MemoryStream(new byte[4]), 4, CancellationToken.None);
            await device.GetHomeActivityAsync(CancellationToken.None);
            await device.SetHomeActivityAsync(AdbDevice.MainActivity, CancellationToken.None);
            await device.StartActivityAsync(AdbDevice.MainActivity, CancellationToken.None);
            await device.OfferPairingAsync("9f0ffa489b7f4c56a9159e4587959322", CancellationToken.None);

            Assert.Equal(7, fake.OpenedServices.Count);
            foreach (var service in fake.OpenedServices)
                foreach (var forbidden in new[] { "uninstall", " clear", "pm clear", " -d", "rm " })
                    Assert.DoesNotContain(forbidden, service);
        }
    }

    [Fact]
    public async Task Refuses_unsafe_names()
    {
        var (fake, connection, device) = await DeviceAsync(_ => { });
        await using (fake) await using (connection)
        {
            await Assert.ThrowsAsync<ArgumentException>(() => device.GetPropertyAsync("x; reboot", CancellationToken.None));
            await Assert.ThrowsAsync<ArgumentException>(() => device.SetHomeActivityAsync("a b", CancellationToken.None));
            await Assert.ThrowsAsync<ArgumentException>(() => device.StartActivityAsync("com.x/.Y && reboot", CancellationToken.None));
            await Assert.ThrowsAsync<ArgumentException>(() => device.OfferPairingAsync("abc; reboot", CancellationToken.None));
            await Assert.ThrowsAsync<ArgumentException>(() => device.GetInstalledVersionCodeAsync("com.x; rm -r /", CancellationToken.None));
            Assert.Empty(fake.OpenedServices);
        }
    }

    [Fact]
    public async Task Home_activity_round_trips()
    {
        var (fake, connection, device) = await DeviceAsync(f =>
            f.Services[Home] = _ => "priority=0 preferredOrder=0 match=0x108000 specificIndex=-1 isDefault=true\ncom.mikehole.echopanel/.MainActivity\n");
        await using (fake) await using (connection)
        {
            Assert.Equal("com.mikehole.echopanel/.MainActivity", await device.GetHomeActivityAsync(CancellationToken.None));
        }
    }

    // ---- Who signed an APK, and the app on a Show; the uninstall Replace uses

    [Fact]
    public void Java_hash_matches_arrays_hashcode()
    {
        Assert.Equal(30817u, ApkSigner.JavaHash([1, 2, 3]));
        Assert.Equal(30u, ApkSigner.JavaHash([0xFF]));
    }

    static byte[] Pkcs7With(byte[] certificate)
    {
        var w = new System.Formats.Asn1.AsnWriter(System.Formats.Asn1.AsnEncodingRules.DER);
        var context0 = new System.Formats.Asn1.Asn1Tag(System.Formats.Asn1.TagClass.ContextSpecific, 0, isConstructed: true);
        using (w.PushSequence())
        {
            w.WriteObjectIdentifier("1.2.840.113549.1.7.2");
            using (w.PushSequence(context0))
            using (w.PushSequence())
            {
                w.WriteInteger(1);
                using (w.PushSetOf()) { }
                using (w.PushSequence()) w.WriteObjectIdentifier("1.2.840.113549.1.7.1");
                using (w.PushSetOf(context0)) w.WriteEncodedValue(certificate);
                using (w.PushSetOf()) { }
            }
        }
        return w.Encode();
    }

    static MemoryStream Zip(params (string Name, byte[] Data)[] entries)
    {
        var stream = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, data) in entries)
                using (var entry = zip.CreateEntry(name).Open()) entry.Write(data);
        stream.Position = 0;
        return stream;
    }

    [Fact]
    public void Signer_hash_reads_the_v1_certificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        using var apk = Zip(("AndroidManifest.xml", [1, 2, 3]), ("META-INF/MANIFEST.MF", [4]), ("META-INF/CERT.RSA", Pkcs7With(certificate.RawData)));

        Assert.Equal(ApkSigner.JavaHash(certificate.RawData), ApkSigner.SignerHash(apk));
    }

    [Fact]
    public void Signer_hash_of_an_apk_without_v1_is_null()
    {
        using var apk = Zip(("AndroidManifest.xml", [1, 2, 3]), ("META-INF/androidx.core_core.version", [4]));
        Assert.Null(ApkSigner.SignerHash(apk));
    }

    [Fact]
    public async Task Reads_the_installed_signer()
    {
        var (fake, connection, device) = await DeviceAsync(f =>
        {
            f.Services["shell:dumpsys package com.mikehole.echopanel"] = _ =>
                "    versionCode=61 minSdk=21 targetSdk=36\n    signatures=PackageSignatures{5fd2022 version:3, signatures:[3d8e88da], past signatures:[]}\n";
            f.Services["shell:dumpsys package com.example.short"] = _ =>
                "    signatures=PackageSignatures{1 version:3, signatures:[8e88da], past signatures:[]}\n";
            f.Services["shell:dumpsys package com.example.absent"] = _ => "";
        });
        await using (fake) await using (connection)
        {
            Assert.Equal(0x3d8e88dau, await device.GetInstalledSignerAsync(AdbDevice.Package, CancellationToken.None));
            Assert.Equal(0x008e88dau, await device.GetInstalledSignerAsync("com.example.short", CancellationToken.None));
            Assert.Null(await device.GetInstalledSignerAsync("com.example.absent", CancellationToken.None));
        }
    }

    [Fact]
    public async Task Uninstall_reports_success()
    {
        var answer = "Success\n";
        var (fake, connection, device) = await DeviceAsync(f => f.Services["shell:pm uninstall com.mikehole.echopanel"] = _ => answer);
        await using (fake) await using (connection)
        {
            Assert.True(await device.UninstallAsync(AdbDevice.Package, CancellationToken.None));
            answer = "Failure [DELETE_FAILED_INTERNAL_ERROR]\n";
            Assert.False(await device.UninstallAsync(AdbDevice.Package, CancellationToken.None));
            await Assert.ThrowsAsync<ArgumentException>(() => device.UninstallAsync("com.x; reboot", CancellationToken.None));
        }
    }

    [Fact]
    public async Task Installs_wait_for_the_session_in_use()
    {
        var gate = new AdbSessionGate();
        var release = new TaskCompletionSource();
        var first = gate.RunAsync(async _ => { await release.Task; return 1; }, () => { }, CancellationToken.None);
        var waited = false;
        var secondStarted = false;

        var second = gate.RunAsync(_ => { secondStarted = true; return Task.FromResult(2); }, () => waited = true, CancellationToken.None);
        await Task.Delay(100);

        Assert.True(waited);
        Assert.False(secondStarted);
        release.SetResult();
        Assert.Equal(1, await first);
        Assert.Equal(2, await second);
        Assert.True(secondStarted);
    }

    // ---- The quiet probe: who a device is, without ever asking it to allow this PC

    static Task<AdbProbeResult?> ProbeAsync(Stream transport, RSA key, int timeoutMs = 2000) =>
        AdbConnection.ProbeAsync(transport, key, TimeSpan.FromMilliseconds(timeoutMs), CancellationToken.None);

    [Fact]
    public async Task Probe_of_a_device_that_allows_the_key_reads_its_banner()
    {
        using var key = LoadTestKey();
        await using var device = new FakeAdbDevice
        {
            RequireAuth = true,
            Banner = "device::ro.product.model=Echo Show 5;ro.product.device=checkers;features=cmd",
        };
        device.AcceptsKey(AdbKey.AndroidPublicKey(key));

        var result = await ProbeAsync(device.Start(), key);

        Assert.NotNull(result);
        Assert.True(result.Allowed);
        Assert.Equal("checkers", result.Properties["ro.product.device"]);
        Assert.Equal("Echo Show 5", result.Properties["ro.product.model"]);
        Assert.Equal(0, device.KeyOffers);
    }

    [Fact]
    public async Task Probe_never_offers_the_key()
    {
        using var key = LoadTestKey();
        await using var device = new FakeAdbDevice { RequireAuth = true };

        var result = await ProbeAsync(device.Start(), key);

        Assert.NotNull(result);
        Assert.False(result.Allowed);
        Assert.Empty(result.Properties);
        Assert.Equal(0, device.KeyOffers);
    }

    [Fact]
    public async Task Probe_of_something_that_isnt_adb_is_null()
    {
        using var key = LoadTestKey();
        var (host, far) = PipeEnd.Pair();
        await far.WriteAsync("HTTP/1.1 400 Bad Request\r\n\r\n"u8.ToArray());

        Assert.Null(await ProbeAsync(host, key));
    }

    [Fact]
    public async Task Probe_of_a_device_with_an_odd_challenge_is_null()
    {
        // adb's challenge is a 20-byte SHA-1-sized token; anything else can't be signed. One such
        // device mustn't throw, or it would end a whole search.
        using var key = LoadTestKey();
        var (host, far) = PipeEnd.Pair();
        await far.WriteAsync(new AdbMessage(AdbMessage.Auth, 1, 0, new byte[7]).ToBytes());

        Assert.Null(await ProbeAsync(host, key));
    }

    [Fact]
    public async Task Probe_of_a_silent_listener_is_null()
    {
        using var key = LoadTestKey();
        await using var device = new FakeAdbDevice { NeverAnswersConnect = true };
        var clock = Stopwatch.StartNew();

        Assert.Null(await ProbeAsync(device.Start(), key, timeoutMs: 200));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), $"took {clock.Elapsed}");
    }

    [Fact]
    public void Banner_parse_reads_the_properties()
    {
        var properties = AdbBanner.Parse("device::ro.product.model=Echo Show 5;ro.product.device=checkers;features=cmd,shell_v2");
        Assert.Equal(3, properties.Count);
        Assert.Equal("Echo Show 5", properties["ro.product.model"]);
        Assert.Equal("cmd,shell_v2", properties["features"]);
        Assert.Empty(AdbBanner.Parse("device::"));
        Assert.Empty(AdbBanner.Parse("garbage"));
    }
}
