using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using EchoPanel.Core.Link;

namespace EchoPanel.Core.Tests;

/// <summary>Pairing and the layout stream, the real server and client over TLS on a loopback socket.</summary>
public sealed class LinkTests : IAsyncDisposable
{
    static readonly byte[] Certificate = LinkCertificate.Create();
    static readonly byte[] OtherCertificate = LinkCertificate.Create();

    readonly string dir = Directory.CreateTempSubdirectory("echopanel-link-").FullName;
    readonly CompanionServer server;
    readonly LayoutLibrary layouts = LayoutLibrary.Of(SampleLayout.Create());
    readonly HttpClient http;
    readonly FingerprintSeen seen;
    readonly CompanionClient client;
    readonly Uri companion;
    static readonly PairRequest Me = new() { PanelId = "panel-1", Name = "Echo Show" };

    public LinkTests()
    {
        server = new CompanionServer(new CompanionStateStore(Path.Combine(dir, "companion.json")), layouts,
            LinkCertificate.Load(Certificate), port: 0) { Name = "TEST-PC" };
        server.Start();
        companion = new Uri($"https://127.0.0.1:{server.Port}");
        http = new HttpClient(LinkTls.Pairing(out seen)) { Timeout = TimeSpan.FromSeconds(10) };
        client = new CompanionClient(http);
    }

    public async ValueTask DisposeAsync()
    {
        http.Dispose();
        await server.DisposeAsync();
        Directory.Delete(dir, recursive: true);
    }

    async Task<string> Pair(bool approve = true)
    {
        var asked = new TaskCompletionSource<PairingRequest>();
        server.PairingRequested += (_, r) => asked.TrySetResult(r);

        var started = await client.StartPairing(companion, Me, () => seen.Fingerprint);
        Assert.Matches("^[0-9]{6}$", started.Code);
        Assert.Equal(server.Fingerprint, started.Fingerprint);

        var request = await asked.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(started.Code, request.Code);          // both screens show the same code
        Assert.Equal("Echo Show", request.Name);
        Assert.Equal(PairStatus.Pending, (await client.CheckPairing(companion, started.RequestId)).Status);

        if (approve) request.Approve(); else request.Refuse();
        var answer = await client.CheckPairing(companion, started.RequestId);
        if (!approve)
        {
            Assert.Equal(PairStatus.Refused, answer.Status);
            Assert.Null(answer.Token);
            return "";
        }
        Assert.Equal(PairStatus.Approved, answer.Status);
        Assert.Equal(server.CompanionId, answer.CompanionId);
        Assert.Equal("TEST-PC", answer.CompanionName);

        // The token is handed over once.
        var again = await client.CheckPairing(companion, started.RequestId);
        Assert.Equal(PairStatus.Expired, again.Status);
        Assert.Null(again.Token);
        return answer.Token!;
    }

    [Fact]
    public async Task A_paired_panel_gets_the_layout_and_every_change()
    {
        var token = await Pair();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var stream = client.Follow(companion, token, ct: cts.Token).GetAsyncEnumerator(cts.Token);

        // On connect: the panel's settings, how to reach Home Assistant and its EchoMuse credentials (nothing yet), the layout, then the PC's readings.
        Assert.True(await stream.MoveNextAsync());
        Assert.Equal("Echo Show", Assert.IsType<SettingsUpdate>(stream.Current).Settings.Name);
        Assert.True(await stream.MoveNextAsync());
        Assert.Null(Assert.IsType<HomeAssistantUpdate>(stream.Current).Access);
        Assert.True(await stream.MoveNextAsync());
        Assert.Null(Assert.IsType<EchoMuseUpdate>(stream.Current).Access);
        Assert.True(await stream.MoveNextAsync());
        Assert.Equal(SampleLayout.Create().Pages.Count, Assert.IsType<LayoutUpdate>(stream.Current).Layout.Pages.Count);
        Assert.True(await stream.MoveNextAsync());
        Assert.Empty(Assert.IsType<PcUpdate>(stream.Current).Readings);
        Assert.True(server.Panels.Single().Connected);

        var changed = SampleLayout.Create() with { Pages = [new PageDefinition { Id = "only", Title = "Only page" }] };
        server.Publish(layouts.Replace(layouts.DefaultId, changed)!);
        Assert.True(await stream.MoveNextAsync());
        Assert.Equal("Only page", Assert.IsType<LayoutUpdate>(stream.Current).Layout.Pages.Single().Title);
    }

    [Fact]
    public async Task A_settings_change_reaches_its_panel_and_is_kept()
    {
        var token = await Pair();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var stream = client.Follow(companion, token, ct: cts.Token).GetAsyncEnumerator(cts.Token);
        await PastConnect(stream);

        var stored = server.UpdateSettings(Me.PanelId, new PanelSettings { Name = "  Kitchen  ", Brightness = 0, Clock24Hour = false });
        Assert.Equal("Kitchen", stored.Name); // normalised before it is kept or sent
        Assert.Equal(PanelSettings.MinBrightness, stored.Brightness);

        Assert.True(await stream.MoveNextAsync());
        Assert.Equal(stored, Assert.IsType<SettingsUpdate>(stream.Current).Settings);
        Assert.Equal("Kitchen", server.Panels.Single().Name);
        Assert.Equal(stored, new CompanionStateStore(Path.Combine(dir, "companion.json")).Load().Panels.Single().Settings);
    }

    [Fact]
    public async Task A_burst_of_layouts_never_pushes_out_a_settings_change()
    {
        var token = await Pair();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var stream = client.Follow(companion, token, ct: cts.Token).GetAsyncEnumerator(cts.Token);
        await PastConnect(stream);

        server.UpdateSettings(Me.PanelId, new PanelSettings { Name = "Hall" });
        for (var i = 0; i < 50; i++)
            server.Publish(layouts.Replace(layouts.DefaultId, Titled($"Page {i}"))!);

        string? name = null, title = null;
        while (title != "Page 49")
        {
            Assert.True(await stream.MoveNextAsync());
            if (stream.Current is SettingsUpdate s) name = s.Settings.Name;
            if (stream.Current is LayoutUpdate l) title = l.Layout.Pages[0].Title;
        }
        Assert.Equal("Hall", name);
    }

    /// <summary>Reads what a panel is sent on connect: up to the layout, and the PC's readings after it.</summary>
    static async Task PastConnect(IAsyncEnumerator<LinkUpdate> stream)
    {
        do Assert.True(await stream.MoveNextAsync());
        while (stream.Current is not LayoutUpdate);
        Assert.True(await stream.MoveNextAsync());
        Assert.IsType<PcUpdate>(stream.Current);
    }

    static PanelLayout Titled(string title) => new() { Pages = [new PageDefinition { Id = "p", Title = title }] };

    static async Task<string> NextLayoutTitle(IAsyncEnumerator<LinkUpdate> stream)
    {
        while (true)
        {
            Assert.True(await stream.MoveNextAsync());
            if (stream.Current is LayoutUpdate l) return l.Layout.Pages[0].Title;
        }
    }

    [Fact]
    public async Task Home_assistant_access_reaches_its_panel_only_and_can_be_taken_away()
    {
        var token = await Pair();
        var access = new HomeAssistantAccess { Url = new Uri("https://ha.example:8123/"), LanAddress = "192.0.2.10", Token = "ha-token" };
        server.SetHomeAssistant("someone-else", access with { Token = "not-yours" });
        server.SetHomeAssistant(Me.PanelId, access);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var stream = client.Follow(companion, token, ct: cts.Token).GetAsyncEnumerator(cts.Token);
        Assert.True(await stream.MoveNextAsync()); // settings
        Assert.True(await stream.MoveNextAsync());
        Assert.Equal(access, Assert.IsType<HomeAssistantUpdate>(stream.Current).Access);
        Assert.True(await stream.MoveNextAsync()); // EchoMuse
        Assert.True(await stream.MoveNextAsync()); // layout
        Assert.True(await stream.MoveNextAsync()); // the PC's readings

        server.SetHomeAssistant(Me.PanelId, null);
        Assert.True(await stream.MoveNextAsync());
        Assert.Null(Assert.IsType<HomeAssistantUpdate>(stream.Current).Access);

        // Forgetting the panel drops its access too: paired again, it gets none until it is given some.
        server.SetHomeAssistant(Me.PanelId, access);
        server.Forget(Me.PanelId);
        var again = await Pair();
        await using var after = client.Follow(companion, again, ct: cts.Token).GetAsyncEnumerator(cts.Token);
        Assert.True(await after.MoveNextAsync());
        Assert.True(await after.MoveNextAsync());
        Assert.Null(Assert.IsType<HomeAssistantUpdate>(after.Current).Access);
    }

    [Fact]
    public async Task Pc_readings_reach_every_panel_now_and_on_connect()
    {
        var token = await Pair();
        var mic = new PcReading { On = true, Text = "Live" };
        server.PublishPc(new Dictionary<string, PcReading> { ["w-mic"] = mic });

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var stream = client.Follow(companion, token, ct: cts.Token).GetAsyncEnumerator(cts.Token);
        do Assert.True(await stream.MoveNextAsync());
        while (stream.Current is not PcUpdate);
        Assert.Equal(mic, ((PcUpdate)stream.Current).Readings["w-mic"]);

        var none = new PcReading { Available = false, Text = "No meeting" };
        server.PublishPc(new Dictionary<string, PcReading> { ["w-mic"] = none });
        Assert.True(await stream.MoveNextAsync());
        Assert.Equal(none, Assert.IsType<PcUpdate>(stream.Current).Readings["w-mic"]);
    }

    [Fact]
    public async Task Run_carries_out_what_a_tile_uses_for_a_paired_panel_only()
    {
        var token = await Pair();
        var ran = new List<(string Panel, string Uses)>();
        server.Run = (panel, uses) => { lock (ran) ran.Add((panel, uses)); return uses == "a-leave"; };

        Assert.True(await client.Run(companion, token, "a-leave"));
        Assert.False(await client.Run(companion, token, "nothing-like-it"));
        await Assert.ThrowsAsync<NotPairedException>(() => client.Run(companion, "made-up", "a-leave"));
        Assert.Equal([(Me.PanelId, "a-leave"), (Me.PanelId, "nothing-like-it")], ran);
    }

    [Fact]
    public async Task EchoMuse_credentials_reach_only_their_own_panel_now_and_on_connect()
    {
        var token = await Pair();
        var access = new EchoPanel.Core.EchoMuse.EchoMuseAccess
        {
            DeviceId = "echopanel-" + Me.PanelId, CaPem = "-----BEGIN CERTIFICATE-----", Token = "link-token", Host = "192.0.2.30", TlsPort = 8770,
        };
        server.SetEchoMuse("someone-else", access with { Token = "not-yours" });
        server.SetEchoMuse(Me.PanelId, access);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var stream = client.Follow(companion, token, ct: cts.Token).GetAsyncEnumerator(cts.Token);
        do Assert.True(await stream.MoveNextAsync());
        while (stream.Current is not EchoMuseUpdate);
        Assert.Equal(access, ((EchoMuseUpdate)stream.Current).Access);

        server.SetEchoMuse("someone-else", null);
        server.SetEchoMuse(Me.PanelId, null);
        do Assert.True(await stream.MoveNextAsync());
        while (stream.Current is not EchoMuseUpdate);
        Assert.Null(((EchoMuseUpdate)stream.Current).Access);
    }

    [Fact]
    public async Task Type_types_what_a_paired_panel_heard_and_refuses_anyone_else()
    {
        var token = await Pair();
        var typed = new List<(string Panel, string Text, bool Enter)>();
        server.Type = (panel, text, enter) => { lock (typed) typed.Add((panel, text, enter)); return true; };

        Assert.True(await client.Type(companion, token, "Dear Sam, café at three."));
        Assert.True(await client.Type(companion, token, "What's the weather", enter: true));
        Assert.False(await client.Type(companion, token, new string('x', PanelLink.MaxTypeLength + 1)));
        await Assert.ThrowsAsync<NotPairedException>(() => client.Type(companion, "made-up", "hi"));
        Assert.Equal([(Me.PanelId, "Dear Sam, café at three.", false), (Me.PanelId, "What's the weather", true)], typed);
    }

    [Fact]
    public async Task Each_panel_gets_the_layout_it_uses()
    {
        var both = layouts.Replace(layouts.DefaultId, Titled("Main page"))!.Add("Bedside", Titled("Bedside page"), out var bedside);
        server.Publish(both);
        var token = await Pair();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var stream = client.Follow(companion, token, ct: cts.Token).GetAsyncEnumerator(cts.Token);
        Assert.Equal("Main page", await NextLayoutTitle(stream)); // no choice made: the default

        // Moving it to another layout sends that layout.
        server.UpdateSettings(Me.PanelId, server.Panels.Single().Settings with { LayoutId = bedside });
        Assert.Equal("Bedside page", await NextLayoutTitle(stream));

        // A change to a layout it doesn't use isn't sent; the next one it gets is its own.
        server.Publish(both.Replace(both.DefaultId, Titled("Main, changed"))!);
        server.Publish(both.Replace(both.DefaultId, Titled("Main, changed"))!.Replace(bedside, Titled("Bedside, changed"))!);
        Assert.Equal("Bedside, changed", await NextLayoutTitle(stream));
    }

    [Fact]
    public async Task A_panel_whose_layout_is_deleted_moves_to_the_default()
    {
        var both = layouts.Replace(layouts.DefaultId, Titled("Main page"))!.Add("Bedside", Titled("Bedside page"), out var bedside);
        server.Publish(both);
        var token = await Pair();
        server.UpdateSettings(Me.PanelId, server.Panels.Single().Settings with { LayoutId = bedside });
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var stream = client.Follow(companion, token, ct: cts.Token).GetAsyncEnumerator(cts.Token);
        Assert.Equal("Bedside page", await NextLayoutTitle(stream));

        server.Publish(both.Delete(bedside)!);
        Assert.Equal("Main page", await NextLayoutTitle(stream));
        Assert.Equal(both.DefaultId, server.Panels.Single().Settings.LayoutId);
    }

    [Fact]
    public async Task Making_another_layout_the_default_moves_no_panel()
    {
        var both = layouts.Replace(layouts.DefaultId, Titled("Main page"))!.Add("Bedside", Titled("Bedside page"), out var bedside);
        server.Publish(both);
        var token = await Pair(); // never chose a layout: it is on the default, Main
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var stream = client.Follow(companion, token, ct: cts.Token).GetAsyncEnumerator(cts.Token);
        Assert.Equal("Main page", await NextLayoutTitle(stream));

        server.Publish(both.MakeDefault(bedside)!);
        Assert.Equal(both.DefaultId, server.Panels.Single().Settings.LayoutId);

        // Still on Main: the next layout it is sent is Main's next change.
        server.Publish(both.MakeDefault(bedside)!.Replace(both.DefaultId, Titled("Main, changed"))!);
        Assert.Equal("Main, changed", await NextLayoutTitle(stream));
    }

    [Fact]
    public async Task Pairing_again_keeps_the_settings()
    {
        await Pair();
        server.UpdateSettings(Me.PanelId, new PanelSettings { Name = "Study", Brightness = 40 });
        await Pair();
        Assert.Equal("Study", server.Panels.Single().Name);
        Assert.Equal(40, server.Panels.Single().Settings.Brightness);
    }

    [Fact]
    public async Task A_refused_panel_gets_no_token()
    {
        await Pair(approve: false);
        Assert.Empty(server.Panels);
    }

    [Fact]
    public async Task A_wrong_or_missing_token_is_refused()
    {
        await Pair();
        await Assert.ThrowsAsync<NotPairedException>(async () =>
        {
            await foreach (var _ in client.Follow(companion, Tokens.New())) { }
        });
        using var bare = await http.GetAsync(new Uri(companion, PanelLink.EventsPath));
        Assert.Equal(HttpStatusCode.Unauthorized, bare.StatusCode);
    }

    [Fact]
    public async Task Forgetting_a_panel_closes_its_stream_and_refuses_its_token()
    {
        var token = await Pair();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using (var stream = client.Follow(companion, token, ct: cts.Token).GetAsyncEnumerator(cts.Token))
        {
            await PastConnect(stream);
            server.Forget(Me.PanelId);
            Assert.False(await stream.MoveNextAsync());
        }
        await Assert.ThrowsAsync<NotPairedException>(async () =>
        {
            await foreach (var _ in client.Follow(companion, token)) { }
        });
    }

    [Fact]
    public async Task A_panel_that_goes_away_is_remembered_as_last_seen()
    {
        var token = await Pair();
        Assert.Null(server.Panels.Single().LastSeen); // not connected since the server started

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using (var stream = client.Follow(companion, token, ct: cts.Token).GetAsyncEnumerator(cts.Token))
        {
            await PastConnect(stream);
            Assert.Null(server.Panels.Single().LastSeen);

            await Pair(); // pairing again ends the stream opened with the old token
            Assert.False(await stream.MoveNextAsync());
        }

        var gone = server.Panels.Single();
        Assert.False(gone.Connected);
        Assert.NotNull(gone.LastSeen);
    }

    [Fact]
    public async Task Pairing_survives_a_restart_of_the_companion()
    {
        var token = await Pair();
        var store = new CompanionStateStore(Path.Combine(dir, "companion.json"));
        Assert.Equal(server.CompanionId, store.Load().CompanionId);
        Assert.Equal(Tokens.Hash(token), store.Load().Panels.Single().TokenHash);
        Assert.DoesNotContain(token, File.ReadAllText(store.Path)); // only the hash is kept
    }

    /// <summary>A raw TLS connection to the server, accepting its certificate, for requests HttpClient won't send.</summary>
    async Task<(TcpClient, SslStream)> Raw()
    {
        var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, server.Port);
        var ssl = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
        await ssl.AuthenticateAsClientAsync("echopanel-companion");
        return (tcp, ssl);
    }

    [Fact]
    public async Task Malformed_requests_are_refused_rather_than_crashing_the_server()
    {
        foreach (var raw in (string[])["GARBAGE\r\n\r\n", "POST /pair HTTP/1.1\r\nContent-Length: 99999\r\n\r\n",
                                        "POST /pair HTTP/1.1\r\nContent-Length: 2\r\n\r\n{}", "GET /nope HTTP/1.1\r\n\r\n",
                                        "POST /pair/nobody/nonce HTTP/1.1\r\nContent-Length: 2\r\n\r\n{}"])
        {
            var (tcp, s) = await Raw();
            using (tcp)
            await using (s)
            {
                await s.WriteAsync(Encoding.ASCII.GetBytes(raw));
                var reply = await new StreamReader(s).ReadLineAsync();
                Assert.Matches("^HTTP/1.1 (400|404) ", reply);
            }
        }
        // Still serving.
        Assert.Matches("^[0-9]{6}$", (await client.StartPairing(companion, Me, () => seen.Fingerprint)).Code);
    }

    [Fact]
    public async Task Plain_http_gets_no_answer()
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, server.Port);
        var s = tcp.GetStream();
        await s.WriteAsync(Encoding.ASCII.GetBytes("GET /events HTTP/1.1\r\nHost: x\r\n\r\n"));
        var buffer = new byte[64];
        int read;
        try { read = await s.ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(10)); }
        catch (IOException) { read = 0; } // reset rather than closed
        Assert.DoesNotContain("HTTP/", Encoding.ASCII.GetString(buffer, 0, read));

        using var plain = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => plain.GetAsync($"http://127.0.0.1:{server.Port}{PanelLink.EventsPath}"));
    }

    [Fact]
    public async Task A_panel_paired_before_the_link_was_secured_is_refused_but_keeps_its_settings()
    {
        var token = Tokens.New();
        var path = Path.Combine(dir, "old", "companion.json");
        var store = new CompanionStateStore(path);
        store.Save(new CompanionState
        {
            Panels = [new PairedPanel { Id = Me.PanelId, Name = "Echo Show", TokenHash = Tokens.Hash(token), Settings = new PanelSettings { Name = "Kitchen" } }],
        });
        await using var old = new CompanionServer(store, layouts, LinkCertificate.Load(Certificate), port: 0);
        old.Start();
        var at = new Uri($"https://127.0.0.1:{old.Port}");

        Assert.True(old.Panels.Single().NeedsPairing);
        await Assert.ThrowsAsync<NotPairedException>(async () =>
        {
            await foreach (var _ in client.Follow(at, token)) { }
        });

        // Pairing again over TLS is accepted, and keeps what was set for it.
        var asked = new TaskCompletionSource<PairingRequest>();
        old.PairingRequested += (_, r) => asked.TrySetResult(r);
        var started = await client.StartPairing(at, Me, () => seen.Fingerprint);
        (await asked.Task.WaitAsync(TimeSpan.FromSeconds(5))).Approve();
        var answer = await client.CheckPairing(at, started.RequestId);
        Assert.False(old.Panels.Single().NeedsPairing);
        Assert.Equal("Kitchen", old.Panels.Single().Name);
        Assert.True(store.Load().Panels.Single().Secure);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var stream = client.Follow(at, answer.Token!, ct: cts.Token).GetAsyncEnumerator(cts.Token);
        Assert.True(await stream.MoveNextAsync());
        Assert.Equal("Kitchen", Assert.IsType<SettingsUpdate>(stream.Current).Settings.Name);
    }

    [Fact]
    public async Task A_pinned_panel_refuses_any_other_certificate()
    {
        var token = await Pair();
        await using var impostor = new CompanionServer(new CompanionStateStore(Path.Combine(dir, "impostor", "companion.json")), layouts,
            LinkCertificate.Load(OtherCertificate), port: 0);
        impostor.Start();

        using var pinned = new HttpClient(LinkTls.Pinned(() => server.Fingerprint)) { Timeout = TimeSpan.FromSeconds(10) };
        var pinnedClient = new CompanionClient(pinned);
        await Assert.ThrowsAnyAsync<HttpRequestException>(async () =>
        {
            await foreach (var _ in pinnedClient.Follow(new Uri($"https://127.0.0.1:{impostor.Port}"), token)) { }
        });

        // The real one is accepted.
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var stream = pinnedClient.Follow(companion, token, ct: cts.Token).GetAsyncEnumerator(cts.Token);
        Assert.True(await stream.MoveNextAsync());
    }

    [Fact]
    public async Task A_pairing_handler_refuses_a_certificate_that_changes_partway()
    {
        await using var impostor = new CompanionServer(new CompanionStateStore(Path.Combine(dir, "impostor", "companion.json")), layouts,
            LinkCertificate.Load(OtherCertificate), port: 0);
        impostor.Start();
        await client.StartPairing(companion, Me, () => seen.Fingerprint);
        await Assert.ThrowsAnyAsync<HttpRequestException>(() =>
            client.CheckPairing(new Uri($"https://127.0.0.1:{impostor.Port}"), "anything"));
    }

    [Fact]
    public async Task Pairing_is_refused_when_the_certificate_seen_is_not_the_one_committed_to()
    {
        // As a panel would see it with something in between: the certificate it was shown isn't the companion's.
        var other = LinkCertificate.Fingerprint(LinkCertificate.Load(OtherCertificate));
        await Assert.ThrowsAsync<PairingException>(() => client.StartPairing(companion, Me, () => other));
    }

    [Fact]
    public async Task A_pairing_takes_one_number_from_the_panel_only()
    {
        PairingRequest? asked = null;
        server.PairingRequested += (_, r) => asked = r;
        using var body = new StringContent("""{"panelId":"panel-1","name":"Echo Show"}""", Encoding.UTF8, "application/json");
        using var started = await http.PostAsync(new Uri(companion, PanelLink.PairPath), body);
        var id = System.Text.Json.JsonDocument.Parse(await started.Content.ReadAsStringAsync()).RootElement.GetProperty("requestId").GetString();

        // Not yet decidable: no code has been shown to anyone.
        Assert.Null(asked);

        async Task<HttpStatusCode> Send(string nonce)
        {
            using var n = new StringContent($$"""{"nonce":"{{nonce}}"}""", Encoding.UTF8, "application/json");
            using var r = await http.PostAsync(new Uri(companion, $"{PanelLink.PairPath}/{id}/{PanelLink.NonceSegment}"), n);
            return r.StatusCode;
        }
        Assert.Equal(HttpStatusCode.BadRequest, await Send("short"));
        Assert.Equal(HttpStatusCode.OK, await Send(PairingCode.NewNonce()));
        Assert.Equal(HttpStatusCode.Conflict, await Send(PairingCode.NewNonce()));
        Assert.NotNull(asked);
    }
}
