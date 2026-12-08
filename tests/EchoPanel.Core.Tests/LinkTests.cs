using System.Net;
using System.Net.Sockets;
using System.Text;
using EchoPanel.Core.Link;

namespace EchoPanel.Core.Tests;

/// <summary>Pairing and the layout stream, the real server and client over a loopback socket.</summary>
public sealed class LinkTests : IAsyncDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("echopanel-link-").FullName;
    readonly CompanionServer server;
    readonly LayoutLibrary layouts = LayoutLibrary.Of(SampleLayout.Create());
    readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(10) };
    readonly CompanionClient client;
    readonly Uri companion;
    static readonly PairRequest Me = new() { PanelId = "panel-1", Name = "Echo Show" };

    public LinkTests()
    {
        server = new CompanionServer(new CompanionStateStore(Path.Combine(dir, "companion.json")), layouts, port: 0) { Name = "TEST-PC" };
        server.Start();
        companion = new Uri($"http://127.0.0.1:{server.Port}");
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

        var started = await client.StartPairing(companion, Me);
        Assert.Equal(PairStatus.Pending, started.Status);
        Assert.Matches("^[0-9]{6}$", started.Code);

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

        // On connect: the panel's settings, then the layout.
        Assert.True(await stream.MoveNextAsync());
        Assert.Equal("Echo Show", Assert.IsType<SettingsUpdate>(stream.Current).Settings.Name);
        Assert.True(await stream.MoveNextAsync());
        Assert.Equal(SampleLayout.Create().Pages.Count, Assert.IsType<LayoutUpdate>(stream.Current).Layout.Pages.Count);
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
        Assert.True(await stream.MoveNextAsync());
        Assert.True(await stream.MoveNextAsync());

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
        Assert.True(await stream.MoveNextAsync());
        Assert.True(await stream.MoveNextAsync());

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
            Assert.True(await stream.MoveNextAsync()); // settings
            Assert.True(await stream.MoveNextAsync()); // layout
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
            Assert.True(await stream.MoveNextAsync());
            Assert.True(await stream.MoveNextAsync());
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

    [Fact]
    public async Task Malformed_requests_are_refused_rather_than_crashing_the_server()
    {
        foreach (var raw in (string[])["GARBAGE\r\n\r\n", "POST /pair HTTP/1.1\r\nContent-Length: 99999\r\n\r\n",
                                        "POST /pair HTTP/1.1\r\nContent-Length: 2\r\n\r\n{}", "GET /nope HTTP/1.1\r\n\r\n"])
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(IPAddress.Loopback, server.Port);
            var s = tcp.GetStream();
            await s.WriteAsync(Encoding.ASCII.GetBytes(raw));
            var reply = await new StreamReader(s).ReadLineAsync();
            Assert.Matches("^HTTP/1.1 (400|404) ", reply);
        }
        // Still serving.
        Assert.Equal(PairStatus.Pending, (await client.StartPairing(companion, Me)).Status);
    }
}
