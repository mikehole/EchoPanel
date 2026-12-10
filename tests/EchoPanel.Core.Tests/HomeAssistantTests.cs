using System.Net;
using System.Text;
using EchoPanel.Core.HomeAssistant;

namespace EchoPanel.Core.Tests;

public sealed class HaAddressTests
{
    [Theory]
    [InlineData("homeassistant.local", "http://homeassistant.local:8123/")]
    [InlineData("  homeassistant.local  ", "http://homeassistant.local:8123/")]
    [InlineData("192.168.1.5", "http://192.168.1.5:8123/")]
    [InlineData("192.168.1.5:80", "http://192.168.1.5/")]           // a port given is kept, even http's own
    [InlineData("ha.example.org:8443", "http://ha.example.org:8443/")]
    [InlineData("https://ha.example.org", "https://ha.example.org/")] // a scheme given keeps its port: behind a proxy
    [InlineData("https://ha.example.org:8123/lovelace/0?x=1", "https://ha.example.org:8123/")]
    [InlineData("http://homeassistant.local:8123/", "http://homeassistant.local:8123/")]
    [InlineData("[fe80::1]", "http://[fe80::1]:8123/")]
    [InlineData("[fe80::1]:9000", "http://[fe80::1]:9000/")]
    [InlineData("HomeAssistant.LOCAL", "http://homeassistant.local:8123/")]
    public void Typed_addresses_become_the_base_url(string typed, string expected)
    {
        Assert.True(HaAddress.TryParse(typed, out var address, out var problem), problem);
        Assert.Equal(expected, address!.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ftp://ha.example.org")]
    [InlineData("http://user:pass@ha.example.org")]
    [InlineData("http://")]
    [InlineData("ha example org")]
    public void Not_an_address_says_why(string typed)
    {
        Assert.False(HaAddress.TryParse(typed, out var address, out var problem));
        Assert.Null(address);
        Assert.False(string.IsNullOrWhiteSpace(problem));
    }
}

public sealed class MdnsTests
{
    /// <summary>Builds DNS messages, with names as labels or as pointers to an earlier offset.</summary>
    sealed class Message
    {
        readonly List<byte> bytes = [];
        public int Length => bytes.Count;

        public Message Header(int answers, int additional, int questions = 0)
        {
            bytes.AddRange([0, 0, 0x84, 0x00, 0, (byte)questions, 0, (byte)answers, 0, 0, 0, (byte)additional]);
            return this;
        }

        public int Name(params string[] labels) => Name(labels, null);

        public int Name(string[] labels, int? pointer)
        {
            var at = bytes.Count;
            foreach (var label in labels)
            {
                var b = Encoding.UTF8.GetBytes(label);
                bytes.Add((byte)b.Length);
                bytes.AddRange(b);
            }
            if (pointer is { } p) bytes.AddRange([(byte)(0xC0 | (p >> 8)), (byte)p]);
            else bytes.Add(0);
            return at;
        }

        public void Pointer(int to) => bytes.AddRange([(byte)(0xC0 | (to >> 8)), (byte)to]);
        public void U16(int v) => bytes.AddRange([(byte)(v >> 8), (byte)v]);
        public void Raw(params byte[] b) => bytes.AddRange(b);

        /// <summary>A record's fixed part (type, class with mDNS's cache-flush bit, TTL), then data written by <paramref name="data"/>.</summary>
        public int Record(int type, Action data)
        {
            U16(type); U16(0x8001); Raw(0, 0, 0x11, 0x94);
            var lengthAt = bytes.Count;
            U16(0);
            var start = bytes.Count;
            data();
            var start2 = bytes.Count - start;
            bytes[lengthAt] = (byte)(start2 >> 8);
            bytes[lengthAt + 1] = (byte)start2;
            return start;
        }

        public void Txt(params string[] strings)
        {
            foreach (var s in strings)
            {
                var b = Encoding.UTF8.GetBytes(s);
                bytes.Add((byte)b.Length);
                bytes.AddRange(b);
            }
        }

        public byte[] ToArray() => bytes.ToArray();
    }

    /// <summary>A Home Assistant announcement as zeroconf sends it: PTR, then SRV, TXT and A, names compressed.</summary>
    static byte[] Announcement(params string[] txt)
    {
        var m = new Message().Header(answers: 1, additional: 3);
        var service = m.Name("_home-assistant", "_tcp", "local");          // offset 12
        var local = service + "_home-assistant".Length + 1 + "_tcp".Length + 1; // where "local" starts
        var instance = 0;
        m.Record(12, () => instance = m.Name(["Home"], service));
        m.Pointer(instance);
        var target = 0;
        m.Record(33, () => { m.U16(0); m.U16(0); m.U16(8123); target = m.Name(["ha-box"], local); });
        m.Pointer(instance);
        m.Record(16, () => m.Txt(txt));
        m.Pointer(target);
        m.Record(1, () => m.Raw(192, 0, 2, 10));
        return m.ToArray();
    }

    [Fact]
    public void A_query_asks_for_the_services_PTR_records()
    {
        var q = Mdns.Query("_home-assistant._tcp.local", 0x1234);
        Assert.Equal([0x12, 0x34, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0], q[..12]);
        Assert.Equal("\u000f_home-assistant\u0004_tcp\u0005local\0", Encoding.ASCII.GetString(q, 12, q.Length - 16));
        Assert.Equal([0, 12, 0, 1], q[^4..]);
        Assert.Throws<ArgumentException>(() => Mdns.Query("a..local", 1));
        Assert.Throws<ArgumentException>(() => Mdns.Query(new string('x', 64) + ".local", 1));
    }

    [Fact]
    public void An_announcement_reads_with_its_compressed_names()
    {
        var records = Mdns.Parse(Announcement("location_name=Home", "version=2026.12.0"));
        Assert.Equal(new PtrRecord("_home-assistant._tcp.local.", "Home._home-assistant._tcp.local."), records[0]);
        var srv = Assert.IsType<SrvRecord>(records[1]);
        Assert.Equal((ushort)8123, srv.Port);
        Assert.Equal("ha-box.local.", srv.Target);
        Assert.Equal("Home", Assert.IsType<TxtRecord>(records[2]).Values["location_name"]);
        Assert.Equal(IPAddress.Parse("192.0.2.10"), Assert.IsType<AddressRecord>(records[3]).Address);
    }

    [Fact]
    public void TXT_keys_follow_RFC_6763()
    {
        var txt = Assert.IsType<TxtRecord>(Mdns.Parse(Announcement("Version=1", "version=2", "flag", "=nokey", "empty="))[2]).Values;
        Assert.Equal("1", txt["VERSION"]);    // case-insensitive, and the first of a repeated key wins
        Assert.Equal("", txt["flag"]);        // a key with no "=" is present with no value
        Assert.Equal("", txt["empty"]);
        Assert.False(txt.ContainsKey(""));    // a string starting "=" has no key and is ignored
    }

    [Fact]
    public void A_pointer_loop_or_a_cut_message_gives_what_was_read_and_never_hangs()
    {
        // A name that points at itself.
        var m = new Message().Header(answers: 1, additional: 0);
        var self = m.Length;
        m.Pointer(self);
        Assert.Empty(Mdns.Parse(m.ToArray()));

        var whole = Announcement("location_name=Home");
        for (var cut = 0; cut < whole.Length; cut++)
            Assert.True(Mdns.Parse(whole.AsSpan(0, cut)).Count <= 4); // every prefix parses without throwing

        Assert.Empty(Mdns.Parse([]));
        Assert.Equal(2, Mdns.Parse(whole.AsSpan(0, whole.Length - 20)).Count(r => r is PtrRecord or SrvRecord));
    }

    [Fact]
    public void Reserved_label_types_and_overlong_names_are_refused()
    {
        var m = new Message().Header(answers: 1, additional: 0);
        m.Raw(0x40, 0); // label type 01, reserved
        m.Record(1, () => m.Raw(1, 2, 3, 4));
        Assert.Empty(Mdns.Parse(m.ToArray()));

        var longName = new Message().Header(answers: 1, additional: 0);
        longName.Name(Enumerable.Repeat(new string('a', 63), 5).ToArray()); // 320 bytes: over DNS's 255
        longName.Record(1, () => longName.Raw(1, 2, 3, 4));
        Assert.Empty(Mdns.Parse(longName.ToArray()));
    }

    [Fact]
    public void Discovery_prefers_Home_Assistants_own_URL_to_the_bare_address()
    {
        var found = Assert.Single(HaDiscovery.From(Mdns.Parse(Announcement(
            "location_name=Home", "version=2026.12.0", "internal_url=https://ha.example.org:8123", "base_url=http://192.0.2.10:8123"))));
        Assert.Equal("Home", found.Name);
        Assert.Equal("2026.12.0", found.Version);
        Assert.Equal("https://ha.example.org:8123/", found.Address.ToString());
        Assert.True(found.SchemeKnown);
    }

    [Fact]
    public void Without_a_URL_discovery_uses_the_SRV_port_and_the_A_address()
    {
        var found = Assert.Single(HaDiscovery.From(Mdns.Parse(Announcement("version=2026.12.0"))));
        Assert.Equal("http://192.0.2.10:8123/", found.Address.ToString());
        Assert.Equal("Home", found.Name); // the instance name, when there is no location_name
        Assert.False(found.SchemeKnown); // http is a guess, for the probe to check
    }

    [Fact]
    public void Empty_URLs_are_no_URL()
    {
        // What Home Assistant 2026.12 sends when no internal or external URL is configured.
        var found = Assert.Single(HaDiscovery.From(Mdns.Parse(Announcement(
            "location_name=Home", "external_url=", "internal_url=", "base_url="))));
        Assert.Equal("http://192.0.2.10:8123/", found.Address.ToString());
        Assert.False(found.SchemeKnown);
    }

    [Fact]
    public void Answers_for_other_services_are_not_Home_Assistant()
    {
        var bytes = Announcement("location_name=Home");
        var other = Encoding.ASCII.GetBytes("_home-assistant");
        var at = bytes.AsSpan().IndexOf(other);
        Encoding.ASCII.GetBytes("_googlecast_xyz").CopyTo(bytes, at);
        Assert.Empty(HaDiscovery.From(Mdns.Parse(bytes)));
    }
}

public sealed class HaApiTests
{
    sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Seen.Add((request, request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct)));
            return answer(request);
        }
    }

    static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    static readonly Uri Ha = new("http://ha.test:8123/");
    static readonly Uri Client = new("http://127.0.0.1:50123/");

    [Fact]
    public void The_sign_in_page_carries_the_client_redirect_and_state()
    {
        var uri = HaApi.AuthorizeUri(Ha, Client, new Uri(Client, "auth/callback"), "s t&ate");
        Assert.Equal("/auth/authorize", uri.AbsolutePath);
        Assert.Contains("client_id=http%3A%2F%2F127.0.0.1%3A50123%2F", uri.Query);
        Assert.Contains("redirect_uri=http%3A%2F%2F127.0.0.1%3A50123%2Fauth%2Fcallback", uri.Query);
        Assert.Contains("state=s%20t%26ate", uri.Query);
    }

    [Fact]
    public void The_code_is_taken_only_with_the_state_that_was_sent()
    {
        Assert.Equal("abc", HaApi.CodeFrom("/auth/callback?code=abc&state=xyz", "xyz"));
        Assert.Equal("a b", HaApi.CodeFrom("/auth/callback?state=xyz&code=a%20b", "xyz"));
        Assert.Null(HaApi.CodeFrom("/auth/callback?code=abc&state=other", "xyz"));
        Assert.Null(HaApi.CodeFrom("/auth/callback?code=abc", "xyz"));
        Assert.Null(HaApi.CodeFrom("/auth/callback?code=&state=xyz", "xyz"));
        Assert.Null(HaApi.CodeFrom("/favicon.ico", "xyz"));
    }

    [Fact]
    public async Task A_code_is_exchanged_for_tokens()
    {
        var fake = new Fake(_ => Json("""{"access_token":"A","expires_in":1800,"refresh_token":"R","token_type":"Bearer"}"""));
        var tokens = await new HaApi(new HttpClient(fake), Ha).ExchangeCode("the code", Client);
        Assert.Equal(new HaTokens("A", 1800, "R"), tokens);
        var (request, body) = fake.Seen.Single();
        Assert.Equal("http://ha.test:8123/auth/token", request.RequestUri!.ToString());
        Assert.Equal("grant_type=authorization_code&code=the+code&client_id=http%3A%2F%2F127.0.0.1%3A50123%2F", body);
    }

    [Fact]
    public async Task Config_and_entities_are_read_with_the_access_token()
    {
        var fake = new Fake(r => r.RequestUri!.AbsolutePath switch
        {
            "/api/config" => Json("""{"location_name":"Home","version":"2026.12.0","unit_system":{}}"""),
            "/api/states" => Json("""[{"entity_id":"light.a"},{"entity_id":"light.b"},{"entity_id":"sun.sun"}]"""),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        var api = new HaApi(new HttpClient(fake), Ha);
        Assert.Equal(new HaConfig("Home", "2026.12.0"), await api.GetConfig("A"));
        Assert.Equal(3, await api.CountEntities("A"));
        Assert.All(fake.Seen, s => Assert.Equal("Bearer A", s.Request.Headers.Authorization!.ToString()));
    }

    [Fact]
    public async Task Entities_and_services_are_read_leaving_out_what_is_malformed()
    {
        var fake = new Fake(r => r.RequestUri!.AbsolutePath switch
        {
            "/api/states" => Json("""
                [{"entity_id":"sensor.outside","state":"4.5","attributes":{"friendly_name":"Outside","unit_of_measurement":"°C"}},
                 {"entity_id":"light.lamp","state":"on","attributes":{}},
                 {"entity_id":"sensor.gone","state":"unavailable","attributes":{"unit_of_measurement":"°C"}},
                 {"state":"on"}, 42]
                """),
            "/api/services" => Json("""[{"domain":"light","services":{"turn_on":{},"toggle":{},"turn_off":{}}},{"domain":"broken"}]"""),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        var api = new HaApi(new HttpClient(fake), Ha);

        var states = await api.GetStates("A");
        Assert.Equal(["sensor.outside", "light.lamp", "sensor.gone"], states.Select(e => e.EntityId));
        Assert.Equal(("Outside", "4.5 °C", "sensor"), (states[0].Name, states[0].StateText, states[0].Domain));
        Assert.Equal(("light.lamp", "On"), (states[1].Name, states[1].StateText)); // no friendly name: its id
        Assert.Equal("Unavailable", states[2].StateText); // no unit on a state that isn't a reading

        var services = await api.GetServices("A");
        Assert.Equal(["toggle", "turn_off", "turn_on"], services["light"]);
        Assert.False(services.ContainsKey("broken"));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "/api/config", true)]
    [InlineData(HttpStatusCode.BadRequest, "/auth/token", true)] // an expired or revoked refresh token
    [InlineData(HttpStatusCode.NotFound, "/api/config", false)]
    [InlineData(HttpStatusCode.InternalServerError, "/api/config", false)]
    public async Task Refusals_say_whether_to_sign_in_again(HttpStatusCode status, string path, bool signInAgain)
    {
        var api = new HaApi(new HttpClient(new Fake(_ => new HttpResponseMessage(status))), Ha);
        var e = await Assert.ThrowsAsync<HaException>(() => path == "/auth/token" ? api.Refresh("R", Client) : api.GetConfig("A"));
        Assert.Equal(signInAgain, e.SignInAgain);
    }
    [Fact]
    public async Task A_missing_script_is_found_missing_and_saved_with_its_config()
    {
        var fake = new Fake(r => Json("{}", r.Method == HttpMethod.Get ? HttpStatusCode.NotFound : HttpStatusCode.OK));
        var api = new HaApi(new HttpClient(fake), Ha);
        Assert.False(await api.HasScript("token", "echopanel_reply"));
        await api.SaveScript("token", "echopanel_reply", EchoPanel.Core.Prompts.PromptReply.ScriptConfig());
        var (request, body) = fake.Seen[1];
        Assert.Equal((HttpMethod.Post, "/api/config/script/config/echopanel_reply"), (request.Method, request.RequestUri!.AbsolutePath));
        Assert.Equal("Bearer token", request.Headers.Authorization!.ToString());
        Assert.Contains("\"event\":\"echopanel_reply\"", body);
    }

    [Fact]
    public async Task A_script_that_exists_is_found()
    {
        var api = new HaApi(new HttpClient(new Fake(_ => Json("{}"))), Ha);
        Assert.True(await api.HasScript("token", "echopanel_reply"));
    }

    [Fact]
    public async Task A_refusal_asking_about_a_script_is_an_error_not_a_missing_script()
    {
        var api = new HaApi(new HttpClient(new Fake(_ => Json("{}", HttpStatusCode.InternalServerError))), Ha);
        await Assert.ThrowsAsync<HaException>(() => api.HasScript("token", "echopanel_reply"));
    }
}

public sealed class HaProbeTests
{
    [Fact]
    public void A_certificate_gives_its_DNS_names_but_not_wildcards_or_addresses()
    {
        using var key = System.Security.Cryptography.RSA.Create(2048);
        var request = new System.Security.Cryptography.X509Certificates.CertificateRequest(
            "CN=ha.example.org", key, System.Security.Cryptography.HashAlgorithmName.SHA256,
            System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        var san = new System.Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder();
        san.AddDnsName("ha.example.org");
        san.AddDnsName("*.example.org");
        san.AddDnsName("HA.example.org");
        san.AddIpAddress(IPAddress.Parse("192.0.2.10"));
        request.CertificateExtensions.Add(san.Build());
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));

        Assert.Equal(["ha.example.org"], HaProbe.DnsNames(certificate));
    }

    [Fact]
    public async Task A_server_that_only_speaks_HTTP_is_found_at_http()
    {
        // Answers every connection with a 401, as Home Assistant's /api/ does; a TLS hello gets the
        // same plain text back, which fails the handshake, as a plain-HTTP Home Assistant would.
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var stop = new CancellationTokenSource();
        var serving = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    using var client = await listener.AcceptTcpClientAsync(stop.Token);
                    var stream = client.GetStream();
                    await stream.ReadAsync(new byte[4096], stop.Token);
                    await stream.WriteAsync("HTTP/1.1 401 Unauthorized\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), stop.Token);
                }
            }
            catch (OperationCanceledException) { }
        });
        try
        {
            Assert.Equal(new Uri($"http://127.0.0.1:{port}/"), await HaProbe.FindAsync("127.0.0.1", port));
        }
        finally
        {
            stop.Cancel();
            listener.Stop();
            await serving;
        }
    }

    [Fact]
    public async Task Nothing_listening_is_no_address()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        Assert.Null(await HaProbe.FindAsync("127.0.0.1", port));
    }
}
