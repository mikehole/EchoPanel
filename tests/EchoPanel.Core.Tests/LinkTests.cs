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
    readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(10) };
    readonly CompanionClient client;
    readonly Uri companion;
    static readonly PairRequest Me = new() { PanelId = "panel-1", Name = "Echo Show" };

    public LinkTests()
    {
        server = new CompanionServer(new CompanionStateStore(Path.Combine(dir, "companion.json")), SampleLayout.Create(), port: 0) { Name = "TEST-PC" };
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

        Assert.True(await stream.MoveNextAsync());
        Assert.Equal(SampleLayout.Create().Pages.Count, stream.Current.Pages.Count);
        Assert.True(server.Panels.Single().Connected);

        var changed = SampleLayout.Create() with { Pages = [new PageDefinition { Id = "only", Title = "Only page" }] };
        server.Publish(changed);
        Assert.True(await stream.MoveNextAsync());
        Assert.Equal("Only page", stream.Current.Pages.Single().Title);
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
            Assert.True(await stream.MoveNextAsync());
            server.Forget(Me.PanelId);
            Assert.False(await stream.MoveNextAsync());
        }
        await Assert.ThrowsAsync<NotPairedException>(async () =>
        {
            await foreach (var _ in client.Follow(companion, token)) { }
        });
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
