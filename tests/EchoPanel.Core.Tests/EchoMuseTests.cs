using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EchoPanel.Core.EchoMuse;

namespace EchoPanel.Core.Tests;

/// <summary>
/// The Show's half of the EchoMuse device protocol, against <c>docs/device-controller-interface.md</c> and
/// <c>docs/listening.md</c> in the EchoMuse repository, and the controller's own code where it decides.
/// </summary>
public class EchoMuseProtocolTests
{
    [Fact]
    public void Register_announces_a_button_only_device_and_never_an_os()
    {
        var m = JsonNode.Parse(EchoMuseProtocol.Register("echopanel-abc", "1.0"))!;
        Assert.Equal("register", (string?)m["type"]);
        Assert.Equal("echopanel-abc", (string?)m["device_id"]);
        Assert.Equal("1.0", (string?)m["version"]);
        var caps = m["capabilities"]!.AsArray().Select(c => (string)c!).ToList();
        // oww_trigger AND oww_local_only, or the controller turns "On this Echo" into streaming for scoring.
        Assert.Contains("oww_trigger", caps);
        Assert.Contains("oww_local_only", caps);
        Assert.Contains("buttons", caps);
        Assert.DoesNotContain("oww_shadow", caps);
        Assert.DoesNotContain("leds", caps);
        Assert.DoesNotContain("pairing", caps);
        // Absent base_os resolves to Android for payload gating and disables nothing; "emos" would start shell probes.
        Assert.Null(m["base_os"]);
    }

    [Fact]
    public void The_device_id_is_one_the_controller_accepts()
    {
        var id = EchoMuseAccess.DeviceIdFor(Guid.NewGuid().ToString("N"));
        Assert.Matches("^[A-Za-z0-9_.-]{1,64}$", id);
    }

    [Fact]
    public void The_button_is_the_action_buttons_release()
    {
        var m = JsonNode.Parse(EchoMuseProtocol.Button())!;
        Assert.Equal("button", (string?)m["type"]);
        Assert.Equal(138, (int)m["clickType"]!);
        Assert.False((bool)m["down"]!);
    }

    [Fact]
    public void Listen_state_says_degraded_with_a_reason()
    {
        var m = JsonNode.Parse(EchoMuseProtocol.ListenState())!;
        Assert.Equal("listen_state", (string?)m["type"]);
        Assert.Equal("degraded", (string?)m["state"]);
        Assert.False(string.IsNullOrEmpty((string?)m["reason"]));
    }

    [Fact]
    public void Listen_state_says_stream_while_the_controller_listens()
    {
        var m = JsonNode.Parse(EchoMuseProtocol.ListenState(streaming: true))!;
        Assert.Equal("listen_state", (string?)m["type"]);
        Assert.Equal("stream", (string?)m["state"]);
        Assert.Null(m["reason"]);
    }

    [Theory]
    [InlineData("""{"type":"config","owwOnDevice":"off"}""", "off")]
    [InlineData("""{"type":"config","owwOnDevice":"on","micGainDb":3}""", "on")]
    [InlineData("""{"type":"config","owwOnDevice":""}""", null)]
    [InlineData("""{"type":"config","micGainDb":3}""", null)]
    public void Config_says_who_listens_for_the_wake_word_when_it_says(string json, string? who) =>
        Assert.Equal(who, Assert.IsType<Config>(EchoMuseProtocol.Read(json)).OwwOnDevice);

    [Fact]
    public void The_ring_reads_as_listening_busy_or_off()
    {
        static Ring Read(string json) => Assert.IsType<Ring>(EchoMuseProtocol.Read(json));
        Assert.Equal(RingShows.Listening, Read("""{"type":"leds","leds":[{"id":0,"r":0,"g":80,"b":0}],"listening":true}""").Shows);
        Assert.Equal(RingShows.Busy, Read("""{"type":"leds","leds":[{"id":0,"r":0,"g":0,"b":0},{"id":1,"r":0,"g":40,"b":0}]}""").Shows);
        Assert.Equal(RingShows.Off, Read("""{"type":"leds","leds":[{"id":0,"r":0,"g":0,"b":0},{"id":1,"r":0,"g":0,"b":0}]}""").Shows);
        Assert.Equal(RingShows.Off, Read("""{"type":"leds","leds":[],"listening":false}""").Shows);
    }

    [Fact]
    public void A_mic_frame_is_type_then_big_endian_sequence_then_little_endian_samples()
    {
        var frame = EchoMuseProtocol.MicFrame(0x1234, [1, -2, short.MaxValue]);
        Assert.Equal([0x01, 0x12, 0x34, 0x01, 0x00, 0xFE, 0xFF, 0xFF, 0x7F], frame);
    }

    [Fact]
    public void A_sentinel_is_a_mic_frame_with_a_one_byte_payload()
    {
        Assert.Equal([0x01, 0x00, 0x07, 0x04], EchoMuseProtocol.Sentinel(7, EchoMuseProtocol.SpeechEnded));
        Assert.Equal([0x01, 0xFF, 0xFF, 0x05], EchoMuseProtocol.Sentinel(0xFFFF, EchoMuseProtocol.NoSpeech));
    }

    [Theory]
    [InlineData("""{"type":"mic_start","lock_mic":true}""", true)]
    [InlineData("""{"type":"mic_start"}""", false)]
    [InlineData("""{"type":"mic_start","lock_mic":false}""", false)]
    public void Mic_start_is_a_turn_only_with_lock_mic(string json, bool locked) =>
        Assert.Equal(locked, Assert.IsType<MicStart>(EchoMuseProtocol.Read(json)).LockMic);

    [Fact]
    public void Controller_messages_read_as_what_they_are_and_anything_else_is_ignored()
    {
        Assert.Equal(["audio_mix"], Assert.IsType<Acked>(EchoMuseProtocol.Read("""{"type":"ack","features":["audio_mix"],"time_ms":1}""")).Features);
        Assert.Empty(Assert.IsType<Acked>(EchoMuseProtocol.Read("""{"type":"ack"}""")).Features);
        Assert.IsType<Refused>(EchoMuseProtocol.Read("""{"type":"refused","reason":"x"}"""));
        Assert.IsType<Pending>(EchoMuseProtocol.Read("""{"type":"pending"}"""));
        Assert.IsType<MicStop>(EchoMuseProtocol.Read("""{"type":"mic_stop"}"""));
        Assert.IsType<SpeakerFlush>(EchoMuseProtocol.Read("""{"type":"speaker_flush"}"""));
        Assert.Equal(127, Assert.IsType<VolumeSet>(EchoMuseProtocol.Read("""{"type":"volume_set","level":200}""")).Level);
        Assert.Equal(6.5, Assert.IsType<Config>(EchoMuseProtocol.Read("""{"type":"config","micGainDb":6.5,"vadThreshold":0.5}""")).MicGainDb);
        Assert.Null(Assert.IsType<Config>(EchoMuseProtocol.Read("""{"type":"config","vadThreshold":0.5}""")).MicGainDb);
        Assert.Equal(42, Assert.IsType<Ping>(EchoMuseProtocol.Read("""{"type":"ping","id":42}""")).Id);
        Assert.IsType<Ignored>(EchoMuseProtocol.Read("""{"type":"led","r":1}"""));
        Assert.IsType<Ignored>(EchoMuseProtocol.Read("""{"type":"leds"}"""));
        Assert.IsType<Ignored>(EchoMuseProtocol.Read("""{"type":"volume_set"}"""));
        Assert.IsType<Ignored>(EchoMuseProtocol.Read("not json"));
        Assert.IsType<Ignored>(EchoMuseProtocol.Read("[1]"));
    }

    [Fact]
    public void Volume_levels_are_half_decibel_steps_below_unity()
    {
        Assert.Equal(1f, EchoMuseProtocol.GainFor(127), 4);
        Assert.Equal(0f, EchoMuseProtocol.GainFor(0));
        Assert.Equal(0.5012f, EchoMuseProtocol.GainFor(115), 3);   // 12 steps: -6 dB
    }

    [Fact]
    public void Pong_and_playback_stats_carry_their_numbers()
    {
        var pong = JsonNode.Parse(EchoMuseProtocol.Pong(9, 1234))!;
        Assert.Equal(("pong", 9L, 1234L), ((string)pong["type"]!, (long)pong["id"]!, (long)pong["mono"]!));
        var stats = JsonNode.Parse(EchoMuseProtocol.PlaybackStats(30, 1))!;
        Assert.Equal(("playback_stats", 30, 1), ((string)stats["type"]!, (int)stats["periods"]!, (int)stats["underruns"]!));
    }
}

public class EchoMuseTlsTests
{
    // Made by the controller's own em_pki._generate (EC P-256, backdated 10 years, valid 25). Public certificates only.
    const string ControllerCa = """
        -----BEGIN CERTIFICATE-----
        MIIBbDCCARKgAwIBAgIUO9EfpJAoviYUg6/zRpar3BEy0HAwCgYIKoZIzj0EAwIw
        ITEfMB0GA1UEAwwWRWNob011c2UgQ29udHJvbGxlciBDQTAgFw0xNjEyMTEyMTAy
        MTFaGA8yMDUxMTIwMzIxMDIxMVowITEfMB0GA1UEAwwWRWNob011c2UgQ29udHJv
        bGxlciBDQTBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABP/7WXc7wJtwKYAGkxJu
        t0RfZOOd0X13C3GNjfN8GwckfdyVCv2YX+Wo4seTkcv8c50SZNMCAWUwaIa19UGv
        aXmjJjAkMBIGA1UdEwEB/wQIMAYBAf8CAQAwDgYDVR0PAQH/BAQDAgEGMAoGCCqG
        SM49BAMCA0gAMEUCIB1LEOPAHwKJiisMG39Pp4IwVbgkLgPpY9DgzcS1BXl5AiEA
        wzrUlvt44Ac/TPAqqlZObclsvkUBYV0mpxmf2OQNH5c=
        -----END CERTIFICATE-----
        """;

    const string ControllerServer = """
        -----BEGIN CERTIFICATE-----
        MIIBiDCCAS6gAwIBAgIUSPZb3x1vOiwCdj2LMjBNJSt4DpcwCgYIKoZIzj0EAwIw
        ITEfMB0GA1UEAwwWRWNob011c2UgQ29udHJvbGxlciBDQTAgFw0xNjEyMTEyMTAy
        MTFaGA8yMDUxMTIwMzIxMDIxMVowHjEcMBoGA1UEAwwTZWNob211c2UtY29udHJv
        bGxlcjBZMBMGByqGSM49AgEGCCqGSM49AwEHA0IABFWd/FUSRTv2FmVWo8czPpdE
        WFKZPX/fKlenPHRLML14UKYLHcH1Vi0XNGTJrJmWVIZMLu6OFOg6D7BrdrYK2H6j
        RTBDMB4GA1UdEQQXMBWCE2VjaG9tdXNlLWNvbnRyb2xsZXIwDAYDVR0TAQH/BAIw
        ADATBgNVHSUEDDAKBggrBgEFBQcDATAKBggqhkjOPQQDAgNIADBFAiEAzN151t+n
        pJjSabGrAL8QRcllp526FBC1uuW1+4pdes4CIGodT4QMs2DpngsTfb2iMieWcuwx
        ZujrUAJBK8AfhBNj
        -----END CERTIFICATE-----
        """;

    static X509Certificate2 Pem(string pem) => X509Certificate2.CreateFromPem(pem);

    [Fact]
    public void The_controllers_own_certificate_is_trusted_whatever_address_was_dialled() =>
        // The platform calls a certificate for "echomuse-controller" a name mismatch when an IP was dialled.
        Assert.True(EchoMuseTls.Trusted(Pem(ControllerServer), Pem(ControllerCa), SslPolicyErrors.RemoteCertificateNameMismatch));

    [Fact]
    public void A_certificate_from_any_other_CA_is_not()
    {
        using var other = MakeCa("Someone else");
        using var leaf = MakeLeaf(other, EchoMuseProtocol.ServerName);
        Assert.False(EchoMuseTls.Trusted(leaf, Pem(ControllerCa)));
        Assert.False(EchoMuseTls.Trusted(Pem(ControllerServer), other));
    }

    [Fact]
    public void The_CA_must_have_signed_it_for_the_controllers_name()
    {
        using var ca = MakeCa("Test CA");
        using var right = MakeLeaf(ca, EchoMuseProtocol.ServerName);
        using var wrongName = MakeLeaf(ca, "somewhere-else");
        using var noName = MakeLeaf(ca, null);
        Assert.True(EchoMuseTls.Trusted(right, ca));
        Assert.False(EchoMuseTls.Trusted(wrongName, ca));
        Assert.False(EchoMuseTls.Trusted(noName, ca));
        Assert.False(EchoMuseTls.Trusted(ca, ca)); // the CA itself names nothing
    }

    [Fact]
    public void No_certificate_is_never_trusted() =>
        Assert.False(EchoMuseTls.Trusted(Pem(ControllerServer), Pem(ControllerCa), SslPolicyErrors.RemoteCertificateNotAvailable));

    [Fact]
    public void A_handler_reads_the_CA_it_is_given() => EchoMuseTls.Handler(ControllerCa).Dispose();

    static X509Certificate2 MakeCa(string name)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
    }

    static X509Certificate2 MakeLeaf(X509Certificate2 ca, string? dnsName)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=leaf", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        if (dnsName is not null)
        {
            var names = new SubjectAlternativeNameBuilder();
            names.AddDnsName(dnsName);
            request.CertificateExtensions.Add(names.Build());
        }
        return request.Create(ca, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddMonths(6), RandomNumberGenerator.GetBytes(8));
    }
}

public class SatelliteTests
{
    sealed class FakeLink : ISatelliteLink
    {
        public readonly List<string> Control = [];
        public readonly List<byte[]> Data = [];
        public bool SendControl(string json) { lock (Control) Control.Add(json); return true; }
        public bool SendData(byte[] frame) { lock (Data) Data.Add(frame); return true; }
        public IEnumerable<string> Types => Control.Select(c => (string)JsonNode.Parse(c)!["type"]!);
    }

    sealed class FakeAudio : ISatelliteAudio
    {
        public Action<short[], int>? Mic;
        public readonly List<byte[]> Played = [];
        public int Flushes;
        public float? Volume;
        public TaskCompletionSource<PlaybackReport> Finished = new();
        public void StartMic(Action<short[], int> piece) => Mic = piece;
        public void StopMic() => Mic = null;
        public void Play(ReadOnlyMemory<byte> pcm) => Played.Add(pcm.ToArray());
        public Task<PlaybackReport> Finish() => Finished.Task;
        public void Flush() => Flushes++;
        public void SetVolume(float gain) => Volume = gain;

        /// <summary>Feeds the microphone <paramref name="ms"/> of a steady level in 20 ms pieces, while it is open.</summary>
        public void Feed(int ms, short level)
        {
            for (var t = 0; t < ms && Mic is { } mic; t += 20)
            {
                var piece = new short[320];
                for (var i = 0; i < piece.Length; i++) piece[i] = (short)(i % 2 == 0 ? level : -level);
                mic(piece, piece.Length);
            }
        }
    }

    readonly FakeLink link = new();
    readonly FakeAudio audio = new();
    readonly Satellite satellite;

    public SatelliteTests() => satellite = new Satellite(link, audio);

    void Admit() => satellite.OnMessage(new Acked([]));

    [Fact]
    public void Nothing_is_sent_for_a_press_until_the_controller_has_admitted_it()
    {
        Assert.False(satellite.Press());
        Assert.Empty(link.Control);
        satellite.OnMessage(new Pending(false));
        Assert.False(satellite.Press());

        Admit();
        Assert.Equal(["mute_state", "listen_state"], link.Types);
        Assert.True(satellite.Press());
        Assert.Equal("button", link.Types.Last());
        Assert.Equal(SatelliteState.Idle, satellite.State);
    }

    [Fact]
    public void Admission_says_why_it_is_waiting_and_clears_when_admitted()
    {
        var said = new List<string?>();
        satellite.Admission += said.Add;
        satellite.OnMessage(new Pending(false));
        satellite.OnMessage(new Refused());
        Admit();
        Assert.Equal(3, said.Count);
        Assert.Contains("approved", said[0]);
        Assert.Contains("refused", said[1]);
        Assert.Null(said[2]);
    }

    [Fact]
    public void Listening_locally_never_opens_the_microphone()
    {
        Admit();
        satellite.OnMessage(new MicStart(false));
        Assert.Null(audio.Mic);
        Assert.Equal(SatelliteState.Idle, satellite.State);
    }

    [Fact]
    public void A_turn_streams_1280_sample_frames_in_sequence_until_mic_stop()
    {
        Admit();
        satellite.OnMessage(new MicStart(true));
        Assert.NotNull(audio.Mic);
        Assert.Equal(SatelliteState.Listening, satellite.State);
        Assert.True(satellite.InConversation);

        audio.Feed(200, 0);   // 3200 samples: two whole frames, 640 waiting
        Assert.Equal(2, link.Data.Count);
        Assert.All(link.Data, f => Assert.Equal(3 + 1280 * 2, f.Length));
        Assert.Equal([0, 1], link.Data.Select(f => (int)BinaryPrimitives.ReadUInt16BigEndian(f.AsSpan(1))));

        satellite.OnMessage(new MicStop());
        Assert.Null(audio.Mic);
        Assert.Equal(SatelliteState.Thinking, satellite.State);
        audio.Feed(200, 0);
        Assert.Equal(2, link.Data.Count);
    }

    [Fact]
    public void Silence_ends_the_turn_on_the_show_with_the_no_speech_sentinel()
    {
        Admit();
        satellite.OnMessage(new MicStart(true));
        audio.Feed(10_000, 0);
        Assert.Null(audio.Mic);
        var last = link.Data.Last();
        Assert.Equal(4, last.Length);
        Assert.Equal(EchoMuseProtocol.NoSpeech, last[3]);
        Assert.Equal(SatelliteState.Thinking, satellite.State);
    }

    [Fact]
    public void Speech_then_a_pause_ends_the_turn_with_the_speech_ended_sentinel()
    {
        Admit();
        satellite.OnMessage(new MicStart(true));
        audio.Feed(400, 0);
        audio.Feed(1500, 3000);
        Assert.NotNull(audio.Mic);
        audio.Feed(3000, 0);
        Assert.Null(audio.Mic);
        Assert.Equal(EchoMuseProtocol.SpeechEnded, link.Data.Last()[3]);
        Assert.Equal(4, link.Data.Last().Length);
        // The sentinel follows the audio in sequence.
        var seqs = link.Data.Select(f => (int)BinaryPrimitives.ReadUInt16BigEndian(f.AsSpan(1))).ToList();
        Assert.Equal(Enumerable.Range(0, seqs.Count), seqs);
    }

    [Fact]
    public void Speech_that_never_pauses_still_ends_at_the_longest_turn()
    {
        Admit();
        satellite.OnMessage(new MicStart(true));
        audio.Feed(400, 0);
        audio.Feed(30_000, 3000);
        Assert.Null(audio.Mic);
        Assert.Equal(EchoMuseProtocol.SpeechEnded, link.Data.Last()[3]);
    }

    [Fact]
    public async Task A_reply_plays_and_its_end_reports_how_playback_went()
    {
        Admit();
        satellite.OnMessage(new MicStart(true));
        satellite.OnMessage(new MicStop());
        satellite.OnFrame(EchoMuseProtocol.Speaker, new byte[4096]);
        Assert.Equal(SatelliteState.Speaking, satellite.State);
        satellite.OnFrame(EchoMuseProtocol.Speaker, new byte[4096]);
        satellite.OnFrame(EchoMuseProtocol.SpeakerEnd, ReadOnlyMemory<byte>.Empty);
        Assert.Equal(2, audio.Played.Count);
        Assert.DoesNotContain("playback_stats", link.Types);   // not until it has played

        audio.Finished.SetResult(new PlaybackReport(24, 1));
        await Task.Delay(50);
        var stats = JsonNode.Parse(link.Control.Last())!;
        Assert.Equal(("playback_stats", 24, 1), ((string)stats["type"]!, (int)stats["periods"]!, (int)stats["underruns"]!));
    }

    [Fact]
    public void A_follow_up_opens_the_microphone_again_and_listening_locally_ends_the_conversation()
    {
        Admit();
        satellite.OnMessage(new MicStart(true));
        satellite.OnMessage(new MicStop());
        satellite.OnMessage(new MicStart(true));
        Assert.NotNull(audio.Mic);
        Assert.Equal(SatelliteState.Listening, satellite.State);

        satellite.OnMessage(new MicStop());
        satellite.OnMessage(new MicStart(false));
        Assert.Null(audio.Mic);
        Assert.False(satellite.InConversation);
        Assert.Equal(SatelliteState.Idle, satellite.State);
    }

    [Fact]
    public void A_flush_drops_the_reply_until_its_end()
    {
        Admit();
        satellite.OnFrame(EchoMuseProtocol.Speaker, new byte[4096]);
        satellite.OnMessage(new SpeakerFlush());
        Assert.Equal(1, audio.Flushes);
        satellite.OnFrame(EchoMuseProtocol.Speaker, new byte[4096]);
        Assert.Single(audio.Played);
        satellite.OnFrame(EchoMuseProtocol.SpeakerEnd, ReadOnlyMemory<byte>.Empty);
        satellite.OnFrame(EchoMuseProtocol.Speaker, new byte[4096]);   // the next reply plays
        Assert.Equal(2, audio.Played.Count);
    }

    [Fact]
    public void Losing_the_link_closes_the_microphone_and_silences_the_reply_at_once()
    {
        Admit();
        satellite.OnMessage(new MicStart(true));
        satellite.OnLinkLost();
        Assert.Null(audio.Mic);
        Assert.Equal(1, audio.Flushes);
        Assert.Equal(SatelliteState.Offline, satellite.State);
        Assert.False(satellite.InConversation);
        satellite.OnMessage(new MicStart(true));   // a late message opens nothing
        Assert.Null(audio.Mic);
    }

    [Fact]
    public void A_microphone_that_wont_open_ends_the_turn_as_heard_nothing()
    {
        var failing = new FailingAudio();
        var link2 = new FakeLink();
        var s = new Satellite(link2, failing);
        string? why = null;
        s.MicFailed += m => why = m;
        s.OnMessage(new Acked([]));
        s.OnMessage(new MicStart(true));
        Assert.Equal("no permission", why);
        Assert.Equal([0x01, 0x00, 0x00, EchoMuseProtocol.NoSpeech], link2.Data.Single());
        Assert.Equal(SatelliteState.Thinking, s.State);
    }

    sealed class FailingAudio : ISatelliteAudio
    {
        public void StartMic(Action<short[], int> piece) => throw new InvalidOperationException("no permission");
        public void StopMic() { }
        public void Play(ReadOnlyMemory<byte> pcm) { }
        public Task<PlaybackReport> Finish() => Task.FromResult(new PlaybackReport(0, 0));
        public void Flush() { }
        public void SetVolume(float gain) { }
    }

    [Fact]
    public void Volume_and_microphone_gain_follow_the_controller()
    {
        Admit();
        satellite.OnMessage(new VolumeSet(115));
        Assert.Equal(EchoMuseProtocol.GainFor(115), audio.Volume);

        satellite.OnMessage(new Config(20 * Math.Log10(2)));   // ×2
        satellite.OnMessage(new MicStart(true));
        audio.Feed(80, 1000);
        var first = BinaryPrimitives.ReadInt16LittleEndian(link.Data.Single().AsSpan(3));
        Assert.Equal(2000, first);
    }

    // "On the controller" (owwOnDevice off): the Show streams its microphone all the time and the
    // controller listens for the wake word (EchoMuse docs/listening.md, controller em_wake_listen.py).

    void ControllerListens() => satellite.OnMessage(new Config(null, "off"));

    string? LastListenState => link.Control.Select(c => JsonNode.Parse(c)!)
        .LastOrDefault(m => (string?)m["type"] == "listen_state")?["state"]?.GetValue<string>();

    IEnumerable<int> Seqs => link.Data.Select(f => (int)BinaryPrimitives.ReadUInt16BigEndian(f.AsSpan(1)));

    [Fact]
    public void The_show_reports_streaming_while_the_controller_listens_and_button_only_otherwise()
    {
        ControllerListens();
        Assert.Empty(link.Control);   // nothing before it is admitted
        Admit();
        Assert.Equal("stream", LastListenState);

        satellite.OnMessage(new Config(6, null));   // a push that doesn't say keeps the mode
        Assert.Single(link.Control, c => c.Contains("listen_state"));
        satellite.OnMessage(new Config(null, "on"));
        Assert.Equal("degraded", LastListenState);
        satellite.OnMessage(new Config(null, "shadow"));
        Assert.Equal("stream", LastListenState);
    }

    [Fact]
    public void While_the_controller_listens_a_plain_mic_start_streams_every_frame_silence_included()
    {
        Admit();
        ControllerListens();
        satellite.OnMessage(new MicStart(false));
        Assert.NotNull(audio.Mic);
        Assert.Equal(SatelliteState.Idle, satellite.State);
        Assert.False(satellite.InConversation);

        audio.Feed(20_000, 0);   // long past any turn's limits: a stream has none
        Assert.NotNull(audio.Mic);
        Assert.Equal(250, link.Data.Count);
        Assert.All(link.Data, f => Assert.Equal(3 + 1280 * 2, f.Length));
        Assert.Equal(Enumerable.Range(0, 250), Seqs);

        satellite.OnMessage(new MicStart(false));   // already streaming: nothing changes
        audio.Feed(80, 0);
        Assert.Equal(250, Seqs.Last());

        satellite.OnMessage(new MicStop());
        Assert.Null(audio.Mic);
        Assert.Equal(SatelliteState.Idle, satellite.State);
    }

    [Fact]
    public void The_stream_has_the_controllers_microphone_gain()
    {
        Admit();
        ControllerListens();
        satellite.OnMessage(new Config(20 * Math.Log10(2), null));
        satellite.OnMessage(new MicStart(false));
        audio.Feed(80, 1000);
        Assert.Equal(2000, BinaryPrimitives.ReadInt16LittleEndian(link.Data.Single().AsSpan(3)));
    }

    [Fact]
    public void Going_back_to_button_only_stops_the_stream()
    {
        Admit();
        ControllerListens();
        satellite.OnMessage(new MicStart(false));
        satellite.OnMessage(new Config(null, "on"));
        Assert.Null(audio.Mic);
        satellite.OnMessage(new MicStart(false));
        Assert.Null(audio.Mic);
    }

    [Fact]
    public void A_wake_word_turn_follows_the_controllers_ring_and_the_stream_never_stops_for_it()
    {
        Admit();
        ControllerListens();
        satellite.OnMessage(new MicStart(false));
        var levels = new List<double>();
        satellite.Level += levels.Add;

        satellite.OnMessage(new Ring(RingShows.Listening));   // the controller heard the word
        Assert.Equal(SatelliteState.Listening, satellite.State);
        Assert.True(satellite.InConversation);
        audio.Feed(400, 0);
        audio.Feed(800, 3000);
        Assert.Contains(levels, l => l > 0);

        satellite.OnMessage(new Ring(RingShows.Busy));        // the thinking spinner
        Assert.Equal(SatelliteState.Thinking, satellite.State);
        satellite.OnMessage(new Ring(RingShows.Busy));
        satellite.OnMessage(new MicStop());                   // barge-in off: no mic during the reply
        Assert.Null(audio.Mic);
        satellite.OnFrame(EchoMuseProtocol.Speaker, new byte[4096]);
        Assert.Equal(SatelliteState.Speaking, satellite.State);

        satellite.OnMessage(new Ring(RingShows.Off));         // the turn is over
        Assert.Equal(SatelliteState.Idle, satellite.State);
        Assert.False(satellite.InConversation);
        satellite.OnMessage(new MicStart(false));             // and the stream comes back, from seq 0
        var before = link.Data.Count;
        audio.Feed(80, 0);
        Assert.Equal(0, Seqs.Skip(before).Single());
        Assert.DoesNotContain(link.Data, f => f.Length == 4);   // a stream never sends a turn's sentinels
    }

    [Fact]
    public void A_wake_with_nothing_said_ends_when_the_ring_goes_off()
    {
        Admit();
        ControllerListens();
        satellite.OnMessage(new MicStart(false));
        satellite.OnMessage(new Ring(RingShows.Listening));
        satellite.OnMessage(new Ring(RingShows.Off));
        Assert.Equal(SatelliteState.Idle, satellite.State);
        Assert.NotNull(audio.Mic);
    }

    [Fact]
    public void A_follow_up_question_reopens_the_conversation_on_the_stream()
    {
        Admit();
        ControllerListens();
        satellite.OnMessage(new MicStart(false));
        satellite.OnMessage(new Ring(RingShows.Listening));
        satellite.OnMessage(new Ring(RingShows.Busy));
        satellite.OnMessage(new MicStop());
        satellite.OnMessage(new Ring(RingShows.Off));
        satellite.OnMessage(new MicStart(false));
        satellite.OnMessage(new Ring(RingShows.Listening));   // Home Assistant asked a question
        Assert.Equal(SatelliteState.Listening, satellite.State);
        Assert.True(satellite.InConversation);
        Assert.NotNull(audio.Mic);
    }

    [Fact]
    public void A_press_while_streaming_is_a_bounded_turn_and_the_stream_resumes_after_it()
    {
        Admit();
        ControllerListens();
        satellite.OnMessage(new MicStart(false));
        audio.Feed(160, 0);
        satellite.OnMessage(new MicStart(true));   // even without the mic_stop the controller sends first
        Assert.Equal(SatelliteState.Listening, satellite.State);
        var before = link.Data.Count;
        audio.Feed(10_000, 0);
        Assert.Null(audio.Mic);
        Assert.Equal(0, Seqs.Skip(before).First());
        Assert.Equal(EchoMuseProtocol.NoSpeech, link.Data.Last()[3]);

        satellite.OnMessage(new Ring(RingShows.Off));
        satellite.OnMessage(new MicStart(false));
        Assert.NotNull(audio.Mic);
        Assert.False(satellite.InConversation);
    }

    // Mute, as a Dot's: the device's own, reported to the controller (EchoMuse device/cmd/server.go).

    bool? LastMuteState => link.Control.Select(c => JsonNode.Parse(c)!)
        .LastOrDefault(m => (string?)m["type"] == "mute_state")?["muted"]?.GetValue<bool>();

    [Fact]
    public void Muting_closes_the_stream_and_tells_the_controller()
    {
        Admit();
        ControllerListens();
        satellite.OnMessage(new MicStart(false));
        Assert.True(satellite.Streaming);

        satellite.SetMuted(true);
        Assert.True(satellite.Muted);
        Assert.Null(audio.Mic);
        Assert.False(satellite.Streaming);
        Assert.True(LastMuteState);
        Assert.Equal(SatelliteState.Idle, satellite.State);
    }

    [Fact]
    public void While_muted_no_mic_start_opens_the_microphone()
    {
        Admit();
        ControllerListens();
        satellite.SetMuted(true);
        satellite.OnMessage(new MicStart(true));
        Assert.Null(audio.Mic);
        satellite.OnMessage(new MicStart(false));
        Assert.Null(audio.Mic);
        satellite.OnMessage(new Ring(RingShows.Listening));
        Assert.Equal(SatelliteState.Idle, satellite.State);
        Assert.False(satellite.InConversation);
    }

    [Fact]
    public void Muting_mid_reply_ends_the_conversation_and_drops_the_reply()
    {
        Admit();
        satellite.OnMessage(new MicStart(true));
        satellite.OnMessage(new MicStop());
        satellite.OnFrame(EchoMuseProtocol.Speaker, new byte[4096]);
        Assert.Equal(SatelliteState.Speaking, satellite.State);

        satellite.SetMuted(true);
        Assert.Equal(SatelliteState.Idle, satellite.State);
        Assert.False(satellite.InConversation);
        Assert.Equal(1, audio.Flushes);
        satellite.OnFrame(EchoMuseProtocol.Speaker, new byte[4096]);   // the rest of that reply
        Assert.Single(audio.Played);
        satellite.OnFrame(EchoMuseProtocol.SpeakerEnd, ReadOnlyMemory<byte>.Empty);
    }

    [Fact]
    public void Unmuting_streams_again_when_the_controller_listens_and_not_otherwise()
    {
        Admit();
        satellite.SetMuted(true);
        satellite.SetMuted(false);
        Assert.False(LastMuteState);
        Assert.Null(audio.Mic);   // button only: nothing to reopen

        ControllerListens();
        satellite.SetMuted(true);
        satellite.SetMuted(false);
        Assert.False(satellite.Muted);
        Assert.NotNull(audio.Mic);
        Assert.True(satellite.Streaming);
    }

    [Fact]
    public void A_mute_set_before_admission_is_reported_on_the_ack()
    {
        satellite.SetMuted(true);
        Assert.Empty(link.Control);
        Admit();
        Assert.True(LastMuteState);
        satellite.SetMuted(true);   // no change, nothing more sent
        Assert.Single(link.Control, c => c.Contains("mute_state"));
    }

    [Fact]
    public void Every_admission_reports_the_mute_first_unmuted_included()
    {
        // Muted, the link drops, unmuted while offline: the controller still thinks it's muted until told.
        Admit();
        satellite.SetMuted(true);
        satellite.OnLinkLost();
        satellite.SetMuted(false);
        link.Control.Clear();

        Admit();
        Assert.Equal(["mute_state", "listen_state"], link.Types);
        Assert.False(LastMuteState);
    }

    sealed class MutingAudio(Func<Satellite> satellite) : ISatelliteAudio
    {
        public bool Open;
        public void StartMic(Action<short[], int> piece)
        {
            satellite().SetMuted(true);   // tapped while the recorder was opening
            Open = true;
        }
        public void StopMic() => Open = false;
        public void Play(ReadOnlyMemory<byte> pcm) { }
        public Task<PlaybackReport> Finish() => Task.FromResult(new PlaybackReport(0, 0));
        public void Flush() { }
        public void SetVolume(float gain) { }
    }

    [Fact]
    public void A_mute_while_the_microphone_is_opening_leaves_it_closed()
    {
        Satellite? s = null;
        var muting = new MutingAudio(() => s!);
        s = new Satellite(new FakeLink(), muting);
        s.OnMessage(new Acked([]));
        s.OnMessage(new Config(null, "off"));
        s.OnMessage(new MicStart(false));
        Assert.True(s.Muted);
        Assert.False(muting.Open);
        Assert.False(s.Streaming);

        s.SetMuted(false);   // reopens, and is muted again as it opens
        Assert.False(muting.Open);

        s.SetMuted(false);
        s.OnMessage(new MicStart(true));
        Assert.False(muting.Open);
        Assert.False(s.InConversation);
    }

    [Fact]
    public void A_button_only_show_ignores_the_ring()
    {
        Admit();
        satellite.OnMessage(new Ring(RingShows.Listening));
        Assert.Equal(SatelliteState.Idle, satellite.State);
        satellite.OnMessage(new MicStart(true));
        satellite.OnMessage(new Ring(RingShows.Off));
        Assert.Equal(SatelliteState.Listening, satellite.State);
    }
}

/// <summary>The connection against a stand-in controller that speaks the device protocol over plain ws.</summary>
public sealed class EchoMuseConnectionTests : IAsyncDisposable
{
    readonly HttpListener listener = new();
    readonly Uri address;
    readonly List<(string Path, string? Token)> dials = [];
    readonly List<string> controlHeard = [];
    readonly List<byte[]> dataHeard = [];
    readonly TaskCompletionSource<WebSocket> controlSocket = new(), dataSocket = new();
    readonly TaskCompletionSource<string> identified = new(), ponged = new();
    readonly HttpMessageInvoker invoker = new(new SocketsHttpHandler());

    static readonly EchoMuseAccess Access = new()
    {
        DeviceId = "echopanel-test", CaPem = "", Token = "link-token", Host = "127.0.0.1", TlsPort = 8770,
    };

    public EchoMuseConnectionTests()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        address = new Uri($"http://localhost:{port}/");
        listener.Prefixes.Add(address.ToString());
        listener.Start();
        _ = Serve();
    }

    async Task Serve()
    {
        while (listener.IsListening)
        {
            HttpListenerContext context;
            try { context = await listener.GetContextAsync(); }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { return; }
            lock (dials) dials.Add((context.Request.Url!.AbsolutePath, context.Request.Headers[EchoMuseProtocol.TokenHeader]));
            var ws = (await context.AcceptWebSocketAsync(null)).WebSocket;
            if (context.Request.Url.AbsolutePath == "/control") { controlSocket.TrySetResult(ws); _ = HearControl(ws); }
            else { dataSocket.TrySetResult(ws); _ = HearData(ws); }
        }
    }

    async Task HearControl(WebSocket ws)
    {
        var buffer = new byte[64 * 1024];
        try
        {
            while (true)
            {
                var r = await ws.ReceiveAsync(buffer, default);
                if (r.MessageType == WebSocketMessageType.Close) return;
                var text = Encoding.UTF8.GetString(buffer, 0, r.Count);
                lock (controlHeard) controlHeard.Add(text);
                if (text.Contains("\"pong\"")) ponged.TrySetResult(text);
            }
        }
        catch (WebSocketException) { }
    }

    async Task HearData(WebSocket ws)
    {
        var buffer = new byte[64 * 1024];
        try
        {
            while (true)
            {
                var r = await ws.ReceiveAsync(buffer, default);
                if (r.MessageType == WebSocketMessageType.Close) return;
                if (r.MessageType == WebSocketMessageType.Text) identified.TrySetResult(Encoding.UTF8.GetString(buffer, 0, r.Count));
                else lock (dataHeard) dataHeard.Add(buffer[..r.Count]);
            }
        }
        catch (WebSocketException) { }
    }

    static Task Say(WebSocket ws, string json) => ws.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, default);

    static async Task<T> Within<T>(Task<T> task) => await task.WaitAsync(TimeSpan.FromSeconds(10));

    [Fact]
    public async Task A_controller_that_answers_keep_alive_pings_keeps_the_connection()
    {
        await using var connection = await EchoMuseConnection.Open(new Uri($"ws://localhost:{address.Port}/"), Access, "1", invoker,
            keepAlive: TimeSpan.FromMilliseconds(300));
        await Within(controlSocket.Task);
        await Task.Delay(TimeSpan.FromSeconds(2));
        Assert.False(connection.Ended.IsCompleted, connection.Ended.IsCompleted ? connection.Ended.Result : null);
    }

    [Fact]
    public async Task It_registers_then_opens_the_data_plane_on_ack_with_the_token_on_both()
    {
        var wsAddress = new Uri($"ws://localhost:{address.Port}/");
        await using var connection = await EchoMuseConnection.Open(wsAddress, Access, "1.2.3", invoker);
        var messages = new List<ControllerMessage>();
        var frames = new List<(byte, byte[])>();
        var gotFrame = new TaskCompletionSource();
        connection.Message += m => { lock (messages) messages.Add(m); };
        connection.Frame += (t, p) => { lock (frames) frames.Add((t, p.ToArray())); gotFrame.TrySetResult(); };

        var control = await Within(controlSocket.Task);
        await Task.Delay(100);
        Assert.Contains("\"register\"", controlHeard.First());
        Assert.Null(dataSocket.Task.IsCompleted ? "opened too soon" : null);

        await Say(control, """{"type":"ack","features":[]}""");
        var data = await Within(dataSocket.Task);
        Assert.Equal("echopanel-test", (string?)JsonNode.Parse(await Within(identified.Task))!["device_id"]);
        Assert.All(dials, d => Assert.Equal("link-token", d.Token));
        Assert.Equal(["/control", "/data"], dials.Select(d => d.Path));

        await Say(control, """{"type":"ping","id":5}""");
        Assert.Equal(5, (int)JsonNode.Parse(await Within(ponged.Task))!["id"]!);

        await data.SendAsync(new byte[] { 0x02, 1, 2, 3, 4 }, WebSocketMessageType.Binary, true, default);
        await Within(gotFrame.Task.ContinueWith(_ => 0));
        Assert.Equal((byte)0x02, frames.Single().Item1);
        Assert.Equal([1, 2, 3, 4], frames.Single().Item2);

        Assert.True(connection.SendData(EchoMuseProtocol.Sentinel(0, EchoMuseProtocol.NoSpeech)));
        for (var i = 0; i < 100 && dataHeard.Count == 0; i++) await Task.Delay(20);
        Assert.Equal([0x01, 0x00, 0x00, 0x05], dataHeard.Single());

        Assert.Contains(messages, m => m is Acked);
        Assert.DoesNotContain(messages, m => m is Ping);   // answered here, not passed on

        await control.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", default);
        Assert.Contains("closed", await Within(connection.Ended));
        Assert.False(connection.SendControl("{}"));
    }

    [Fact]
    public async Task A_welcome_that_arrives_before_anyone_listens_is_still_heard()
    {
        // The controller can answer the registration before Open's caller has subscribed: on a busy
        // Show that left the panel connected but "Connecting to EchoMuse…" forever.
        await using var connection = await EchoMuseConnection.Open(new Uri($"ws://localhost:{address.Port}/"), Access, "1", invoker);
        var control = await Within(controlSocket.Task);
        await Say(control, """{"type":"ack","features":[]}""");
        await Within(dataSocket.Task);   // the connection has read the ack
        await Say(control, """{"type":"pending"}""");
        await Task.Delay(100);

        var messages = new List<ControllerMessage>();
        var gotSecond = new TaskCompletionSource();
        connection.Message += m => { lock (messages) messages.Add(m); if (messages.Count == 2) gotSecond.TrySetResult(); };
        await Within(gotSecond.Task.ContinueWith(_ => 0));
        Assert.IsType<Acked>(messages[0]);   // in the order they came
        Assert.IsType<Pending>(messages[1]);
    }

    [Fact]
    public async Task Mic_frames_are_not_queued_before_the_data_plane_is_open()
    {
        var wsAddress = new Uri($"ws://localhost:{address.Port}/");
        await using var connection = await EchoMuseConnection.Open(wsAddress, Access, "1", invoker);
        Assert.False(connection.SendData([0x01, 0, 0, 0x05]));
    }

    [Fact]
    public async Task A_controller_that_isnt_there_fails_to_open()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        await Assert.ThrowsAnyAsync<Exception>(() => EchoMuseConnection.Open(new Uri($"ws://127.0.0.1:{port}/"), Access, "1", invoker));
    }

    public ValueTask DisposeAsync()
    {
        listener.Close();
        invoker.Dispose();
        return ValueTask.CompletedTask;
    }
}

public class EchoMuseProvisioningTests
{
    sealed class Recorder(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public readonly List<(HttpMethod Method, string Path, string? Cookie, string? Bearer, string? Body)> Seen = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            Seen.Add((request.Method, request.RequestUri!.AbsolutePath,
                request.Headers.TryGetValues("Cookie", out var c) ? c.Single() : null, request.Headers.Authorization?.Parameter, body));
            return answer(request);
        }
    }

    static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    static readonly Uri Ha = new("https://ha.example:8123/");

    static Task<JsonElement> Supervisor(string endpoint, string method, CancellationToken ct) => Task.FromResult(JsonDocument.Parse(endpoint switch
    {
        "/addons" => """
            {"addons":[{"slug":"x_controller_ea","name":"EchoMuse (Early Access)","state":"started"},
                       {"slug":"x_controller","name":"EchoMuse","state":"started"},
                       {"slug":"other","name":"Mosquitto","state":"started"}]}
            """,
        "/addons/x_controller/info" => """{"ingress_url":"/api/hassio_ingress/abc123/"}""",
        "/ingress/session" => """{"session":"sess-1"}""",
        _ => throw new InvalidOperationException(endpoint),
    }).RootElement.Clone());

    static HttpResponseMessage Controller(HttpRequestMessage r, string role = "admin") => r.RequestUri!.AbsolutePath switch
    {
        "/api/hassio_ingress/abc123/api/auth/ingress" => Json($$"""{"token":"em-session","role":"{{role}}","via":"ingress"}"""),
        "/api/hassio_ingress/abc123/api/system/status" => Json("""{"link":{"ip":"192.0.2.40","port":8767,"tls_port":8770}}"""),
        "/api/hassio_ingress/abc123/api/provision/tls_credentials" => Json("""{"ca_pem":"PEM","token":"link-token","dir":"/data/local/etc/echomuse"}"""),
        "/api/hassio_ingress/abc123/api/auth/logout" => Json("{}"),
        _ => Json("""{"error":"no such route"}""", HttpStatusCode.NotFound),
    };

    [Fact]
    public async Task It_fetches_the_shows_credentials_through_ingress_as_the_home_assistant_user()
    {
        var recorder = new Recorder(r => Controller(r));
        using var http = new HttpClient(recorder);
        var access = await EchoMuseProvisioning.Fetch(Supervisor, http, Ha, "echopanel-abc");

        Assert.Equal(new EchoMuseAccess { DeviceId = "echopanel-abc", CaPem = "PEM", Token = "link-token", Host = "192.0.2.40", TlsPort = 8770 }, access);
        Assert.Equal(["auth/ingress", "system/status", "provision/tls_credentials", "auth/logout"],
            recorder.Seen.Select(s => s.Path.Replace("/api/hassio_ingress/abc123/api/", "")));
        Assert.All(recorder.Seen, s => Assert.Equal("ingress_session=sess-1", s.Cookie));
        Assert.Null(recorder.Seen[0].Bearer);
        Assert.All(recorder.Seen.Skip(1), s => Assert.Equal("em-session", s.Bearer));
        Assert.Equal("echopanel-abc", (string?)JsonNode.Parse(recorder.Seen[2].Body!)!["device_id"]);
    }

    [Fact]
    public async Task A_user_who_isnt_an_echomuse_admin_is_told_so_and_still_signed_out()
    {
        var recorder = new Recorder(r => Controller(r, role: "viewer"));
        using var http = new HttpClient(recorder);
        var e = await Assert.ThrowsAsync<EchoMuseSetupException>(() => EchoMuseProvisioning.Fetch(Supervisor, http, Ha, "echopanel-abc"));
        Assert.Contains("admin", e.Message);
        Assert.EndsWith("auth/logout", recorder.Seen.Last().Path);
        Assert.DoesNotContain(recorder.Seen, s => s.Path.EndsWith("tls_credentials"));
    }

    [Fact]
    public async Task A_controller_without_tls_says_why()
    {
        var recorder = new Recorder(r => r.RequestUri!.AbsolutePath.EndsWith("tls_credentials")
            ? Json("""{"error":"Device-link TLS is not active on this controller","code":"tls_unavailable"}""", HttpStatusCode.ServiceUnavailable)
            : Controller(r));
        using var http = new HttpClient(recorder);
        var e = await Assert.ThrowsAsync<EchoMuseSetupException>(() => EchoMuseProvisioning.Fetch(Supervisor, http, Ha, "echopanel-abc"));
        Assert.Contains("TLS is not active", e.Message);
    }

    [Fact]
    public void The_running_echomuse_addon_is_chosen_and_the_GA_one_first()
    {
        JsonElement Of(string json) => JsonDocument.Parse(json).RootElement;
        Assert.Equal("ga", EchoMuseProvisioning.ChooseAddon(Of("""
            {"result":"ok","data":{"addons":[{"slug":"ea","name":"EchoMuse (Early Access)","state":"started"},{"slug":"ga","name":"EchoMuse","state":"started"}]}}
            """)));
        Assert.Equal("ea", EchoMuseProvisioning.ChooseAddon(Of("""
            {"addons":[{"slug":"ea","name":"EchoMuse (Early Access)","state":"started"},{"slug":"ga","name":"EchoMuse","state":"stopped"}]}
            """)));
        Assert.Null(EchoMuseProvisioning.ChooseAddon(Of("""{"addons":[{"slug":"m","name":"Mosquitto","state":"started"}]}""")));
        Assert.Null(EchoMuseProvisioning.ChooseAddon(Of("{}")));
    }

    [Fact]
    public void The_link_must_name_an_address_and_a_running_tls_port()
    {
        JsonElement Of(string json) => JsonDocument.Parse(json).RootElement;
        Assert.Equal(("192.0.2.40", 8770), EchoMuseProvisioning.Link(Of("""{"link":{"ip":"192.0.2.40","port":8767,"tls_port":8770}}""")));
        Assert.Throws<EchoMuseSetupException>(() => EchoMuseProvisioning.Link(Of("""{"link":{"ip":"192.0.2.40","port":8767,"tls_port":0}}""")));
        Assert.Throws<EchoMuseSetupException>(() => EchoMuseProvisioning.Link(Of("""{"link":{"ip":"","tls_port":8770}}""")));
        Assert.Throws<EchoMuseSetupException>(() => EchoMuseProvisioning.Link(Of("""{"controller_version":"2.0"}""")));
    }
}

public class EchoMuseSilentControllerTests
{
    /// <summary>
    /// A controller that completes the WebSocket handshake and then never says anything again, not even a
    /// pong: what a connection looks like after the controller's host vanished without closing it (Wi-Fi
    /// dropped, the controller's PC lost power, an emulator snapshot restored). Without its own keep-alive,
    /// the Show would wait on it for ever while the assistant button's presses went nowhere.
    /// </summary>
    [Fact]
    public async Task A_controller_that_stops_answering_ends_the_connection()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            var client = await listener.AcceptTcpClientAsync();
            var stream = client.GetStream();
            var request = new StringBuilder();
            var buffer = new byte[4096];
            while (!request.ToString().Contains("\r\n\r\n"))
                request.Append(Encoding.ASCII.GetString(buffer, 0, await stream.ReadAsync(buffer)));
            var key = request.ToString().Split("\r\n").First(l => l.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase))[18..].Trim();
            var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            await stream.WriteAsync(Encoding.ASCII.GetBytes(
                $"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"));
            return client; // kept open, and silent
        });

        var access = new EchoMuseAccess { DeviceId = "echopanel-test", CaPem = "", Token = "t", Host = "127.0.0.1", TlsPort = port };
        using var invoker = new HttpMessageInvoker(new SocketsHttpHandler());
        await using var connection = await EchoMuseConnection.Open(new Uri($"ws://127.0.0.1:{port}/"), access, "1", invoker,
            keepAlive: TimeSpan.FromMilliseconds(500));
        using var held = await server;

        var ended = await Task.WhenAny(connection.Ended, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.Same(connection.Ended, ended);
        Assert.NotEqual("stopped", await connection.Ended); // logged as a dead controller, not as the Show closing it
    }
}
