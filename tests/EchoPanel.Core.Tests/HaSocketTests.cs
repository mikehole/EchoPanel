using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EchoPanel.Core.HomeAssistant;

namespace EchoPanel.Core.Tests;

/// <summary>
/// The websocket client against a stand-in for Home Assistant that speaks its protocol as documented
/// (developers.home-assistant.io, "WebSocket API"): auth_required, auth, auth_ok or auth_invalid,
/// then numbered commands answered by results, events carrying the subscription's id, and messages
/// that may arrive coalesced into a JSON array.
/// </summary>
public sealed class HaSocketTests : IAsyncDisposable
{
    readonly HttpListener listener = new();
    readonly Uri address;
    readonly List<JsonObject> received = [];
    Func<JsonObject, IEnumerable<string>> answer = _ => [];

    public HaSocketTests()
    {
        var port = FreePort();
        address = new Uri($"http://localhost:{port}/");
        listener.Prefixes.Add($"http://localhost:{port}/api/websocket/");
        listener.Start();
        _ = Serve();
    }

    static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    async Task Serve()
    {
        while (listener.IsListening)
        {
            HttpListenerContext context;
            try { context = await listener.GetContextAsync(); }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { return; }
            _ = Talk(context);
        }
    }

    async Task Talk(HttpListenerContext context)
    {
        var ws = (await context.AcceptWebSocketAsync(null)).WebSocket;
        async Task Say(string json) => await ws.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, default);
        try
        {
            await Say("""{"type":"auth_required","ha_version":"2026.12.0"}""");
            var auth = await Hear(ws);
            if (auth?["access_token"]?.GetValue<string>() != "good")
            {
                await Say("""{"type":"auth_invalid","message":"Invalid access token or password"}""");
                return;
            }
            await Say("""{"type":"auth_ok","ha_version":"2026.12.0"}""");
            while (await Hear(ws) is { } command)
            {
                lock (received) received.Add(command);
                foreach (var reply in answer(command)) await Say(reply);
            }
        }
        catch (WebSocketException) { }
    }

    static async Task<JsonObject?> Hear(WebSocket ws)
    {
        var buffer = new byte[64 * 1024];
        var result = await ws.ReceiveAsync(buffer, default);
        return result.MessageType == WebSocketMessageType.Close ? null : JsonNode.Parse(buffer.AsSpan(0, result.Count))!.AsObject();
    }

    static int Id(JsonObject command) => command["id"]!.GetValue<int>();

    static string Ok(JsonObject command, string result) => $$"""{"id":{{Id(command)}},"type":"result","success":true,"result":{{result}}}""";

    static string Event(JsonObject command, string newState) =>
        $$"""{"id":{{Id(command)}},"type":"event","event":{"event_type":"state_changed","data":{"new_state":""" + newState + "}}}";

    public async ValueTask DisposeAsync()
    {
        listener.Stop();
        listener.Close();
        await Task.CompletedTask;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Prompt_replies_refused_to_a_non_admin_leave_the_connection_working(bool admin)
    {
        // Home Assistant lets only admins subscribe to event types outside its allowlist, and echopanel_reply is one.
        answer = c => (c["type"]!.GetValue<string>(), c["event_type"]?.GetValue<string>()) switch
        {
            ("subscribe_events", "echopanel_reply") when !admin =>
                [$$$"""{"id":{{{Id(c)}}},"type":"result","success":false,"error":{"code":"unauthorized","message":"Unauthorized"}}"""],
            ("subscribe_events", _) => [Ok(c, "null")],
            ("get_states", _) => [Ok(c, """[{"entity_id":"light.lamp","state":"on","attributes":{}}]""")],
            _ => [],
        };
        await using var ha = await HaSocket.Connect(address, "good");

        Assert.Equal(admin, await EchoPanel.Core.Prompts.PromptReply.Subscribe(ha));
        Assert.Equal(["light.lamp"], (await ha.GetStates()).Select(s => s.EntityId));
    }

    [Fact]
    public async Task Registries_that_never_answer_give_up_within_the_limit()
    {
        await using var ha = await HaSocket.Connect(address, "good");
        var timer = System.Diagnostics.Stopwatch.StartNew();

        var read = await HaRegistry.Fetch(ha, TimeSpan.FromMilliseconds(300));

        Assert.Null(read);
        Assert.InRange(timer.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Registries_are_read_together_into_rooms()
    {
        answer = c => c["type"]!.GetValue<string>() switch
        {
            "config/entity_registry/list" => [Ok(c, """[{"entity_id":"light.k","area_id":"kitchen"}]""")],
            "config/device_registry/list" => [Ok(c, "[]")],
            "config/area_registry/list" => [Ok(c, """[{"area_id":"kitchen","name":"Kitchen"}]""")],
            _ => [],
        };
        await using var ha = await HaSocket.Connect(address, "good");

        var read = await HaRegistry.Fetch(ha, TimeSpan.FromSeconds(5));

        Assert.Equal("Kitchen", read!["light.k"].Room);
    }

    [Fact]
    public void State_attributes_give_icon_device_class_and_restored()
    {
        using var full = JsonDocument.Parse("""{"entity_id":"sensor.t","state":"21","attributes":{"icon":"mdi:thermometer","device_class":"temperature","restored":true}}""");
        var e = HaEntity.From(full.RootElement)!;
        Assert.Equal("mdi:thermometer", e.Icon);
        Assert.Equal("temperature", e.DeviceClass);
        Assert.True(e.Restored);

        using var bare = JsonDocument.Parse("""{"entity_id":"sensor.t","state":"21"}""");
        var b = HaEntity.From(bare.RootElement)!;
        Assert.Null(b.Icon);
        Assert.Null(b.DeviceClass);
        Assert.False(b.Restored);
    }

    [Fact]
    public async Task A_refused_token_says_to_sign_in_again()
    {
        var e = await Assert.ThrowsAsync<HaException>(() => HaSocket.Connect(address, "bad"));
        Assert.True(e.SignInAgain);
    }

    [Fact]
    public async Task Results_come_back_to_their_command_and_errors_are_raised()
    {
        answer = c => c["type"]!.GetValue<string>() switch
        {
            "get_states" => [Ok(c, """[{"entity_id":"light.lamp","state":"on","attributes":{"friendly_name":"Lamp"}},""" +
                                   """{"entity_id":"sensor.out","state":"4.5","attributes":{"unit_of_measurement":"°C"}},{"no_entity":true}]""")],
            _ => [$$$"""{"id":{{{Id(c)}}},"type":"result","success":false,"error":{"code":"not_found","message":"Service not found."}}"""],
        };
        await using var ha = await HaSocket.Connect(address, "good");

        var states = await ha.GetStates();
        Assert.Equal(["light.lamp", "sensor.out"], states.Select(s => s.EntityId));
        Assert.Equal("4.5 °C", states[1].StateText);

        var e = await Assert.ThrowsAsync<HaException>(() => ha.CallService("light.nope", "light.lamp"));
        Assert.Contains("Service not found.", e.Message);
        var sent = received.Last();
        Assert.Equal(("call_service", "light", "nope", "light.lamp"),
            (sent["type"]!.GetValue<string>(), sent["domain"]!.GetValue<string>(), sent["service"]!.GetValue<string>(),
             sent["target"]!["entity_id"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Events_reach_their_subscriber_even_when_coalesced()
    {
        answer = c => c["type"]!.GetValue<string>() == "subscribe_events"
            ? [Ok(c, "null"),
               "[" + Event(c, """{"entity_id":"light.lamp","state":"off"}""") + "," + Event(c, """{"entity_id":"light.lamp","state":"on"}""") + "]"]
            : [];
        await using var ha = await HaSocket.Connect(address, "good");
        var seen = new List<string>();
        var both = new TaskCompletionSource();
        ha.Event += (_, e) =>
        {
            lock (seen)
            {
                seen.Add(HaEntity.From(e.GetProperty("data").GetProperty("new_state"))!.State);
                if (seen.Count == 2) both.TrySetResult();
            }
        };
        await ha.Subscribe("state_changed");
        await both.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["off", "on"], seen);
    }

    [Fact]
    public async Task A_shows_token_is_made_named_found_and_deleted()
    {
        answer = c => c["type"]!.GetValue<string>() switch
        {
            "auth/long_lived_access_token" => [Ok(c, "\"new-token\"")],
            "auth/refresh_tokens" => [Ok(c, """[{"id":"r1","client_name":null,"type":"normal"},""" +
                                            """{"id":"r2","client_name":"EchoPanel – Kitchen (abc)","type":"long_lived_access_token"}]""")],
            _ => [Ok(c, "null")],
        };
        await using var ha = await HaSocket.Connect(address, "good");
        Assert.Equal("new-token", await ha.CreateLongLivedToken("EchoPanel – Kitchen (abc)", 3650));
        var made = received.Last();
        Assert.Equal(("EchoPanel – Kitchen (abc)", 3650), (made["client_name"]!.GetValue<string>(), made["lifespan"]!.GetValue<int>()));

        var tokens = await ha.LongLivedTokens();
        Assert.Equal("r2", Assert.Single(tokens).Value); // only long-lived ones, by name

        await ha.DeleteToken("r2");
        Assert.Equal(("auth/delete_refresh_token", "r2"),
            (received.Last()["type"]!.GetValue<string>(), received.Last()["refresh_token_id"]!.GetValue<string>()));
    }

    [Fact]
    public async Task A_lights_level_and_whether_it_can_dim_are_read_from_its_colour_modes()
    {
        answer = c => c["type"]!.GetValue<string>() == "get_states"
            ? [Ok(c, "[" + string.Join(",",
                """{"entity_id":"light.lamp","state":"on","attributes":{"brightness":153,"supported_color_modes":["brightness"]}}""",
                """{"entity_id":"light.bulb","state":"off","attributes":{"brightness":null,"supported_color_modes":["color_temp","xy"]}}""",
                """{"entity_id":"light.relay","state":"on","attributes":{"supported_color_modes":["onoff"]}}""",
                """{"entity_id":"light.old","state":"on","attributes":{"brightness":255.0}}""",
                """{"entity_id":"light.dim","state":"on","attributes":{"brightness":1,"supported_color_modes":["brightness"]}}""",
                """{"entity_id":"sensor.level","state":"9","attributes":{"brightness":200}}""") + "]")]
            : [Ok(c, "null")];
        await using var ha = await HaSocket.Connect(address, "good");
        var states = (await ha.GetStates()).ToDictionary(s => s.EntityId);

        Assert.Equal((true, 60), (states["light.lamp"].Dimmable, states["light.lamp"].BrightnessPercent!.Value));
        Assert.Equal((true, (int?)null), (states["light.bulb"].Dimmable, states["light.bulb"].BrightnessPercent)); // off, but can dim
        Assert.False(states["light.relay"].Dimmable);
        Assert.Equal((true, 100), (states["light.old"].Dimmable, states["light.old"].BrightnessPercent!.Value)); // from before colour modes
        Assert.Equal(1, states["light.dim"].BrightnessPercent); // the lowest level still reads as on
        Assert.False(states["sensor.level"].Dimmable); // only lights

        await ha.SetBrightness("light.lamp", 140);
        var sent = received.Last();
        Assert.Equal(("light", "turn_on", 100, "light.lamp"),
            (sent["domain"]!.GetValue<string>(), sent["service"]!.GetValue<string>(),
             sent["service_data"]!["brightness_pct"]!.GetValue<int>(), sent["target"]!["entity_id"]!.GetValue<string>()));
    }

    [Fact]
    public void The_socket_address_follows_the_scheme()
    {
        Assert.Equal("wss://ha.example:8123/api/websocket", HaSocket.SocketUri(new Uri("https://ha.example:8123/")).ToString());
        Assert.Equal("ws://192.0.2.10:8123/api/websocket", HaSocket.SocketUri(new Uri("http://192.0.2.10:8123")).ToString());
    }
}
