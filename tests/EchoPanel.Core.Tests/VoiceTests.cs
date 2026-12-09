using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EchoPanel.Core;
using EchoPanel.Core.Voice;

namespace EchoPanel.Core.Tests;

public class VoicePartsTests
{
    [Fact]
    public void A_voice_tile_resolves_to_its_part_and_listens_on_the_show()
    {
        var catalog = new TileCatalog().SwitchVoice(VoicePart.Dictate, true).SwitchVoice(VoicePart.Assistant, true);
        Assert.Equal([VoicePart.Assistant, VoicePart.Dictate], catalog.Voice);   // kept in the built-in order
        var tile = catalog.Resolve(new TileDefinition { Id = "t", Uses = "voice.openclaw", Label = "", Icon = "" })!;
        Assert.Equal(VoicePart.Assistant, tile.Voice);
        Assert.Equal("Assistant", tile.Label);
        Assert.False(tile.RunsOnPc);
        Assert.Equal(TileKind.Action, tile.Kind);
    }

    [Fact]
    public void A_voice_part_switched_off_draws_no_tile_and_other_tiles_never_listen()
    {
        var catalog = new TileCatalog().SwitchVoice(VoicePart.Assistant, true).SwitchVoice(VoicePart.Assistant, false);
        Assert.Null(catalog.Resolve(new TileDefinition { Id = "t", Uses = "voice.openclaw", Label = "", Icon = "" }));
        var withAction = catalog.AddAction("Lamp", out var id);
        var stale = new TileDefinition { Id = "t", Uses = id, Label = "", Icon = "", Voice = VoicePart.Dictate };
        Assert.Null(withAction.Resolve(stale)!.Voice);
    }

    [Fact]
    public void The_assistant_keeps_the_saved_name_from_before_echomuse()
    {
        var saved = JsonSerializer.Deserialize<TileCatalog>("""{"version":2,"widgets":[],"voice":["openClaw","dictate"]}""", LayoutJson.Options)!;
        Assert.Equal([VoicePart.Assistant, VoicePart.Dictate], saved.Voice);
        Assert.Contains("\"openClaw\"", JsonSerializer.Serialize(saved, LayoutJson.Options));
        var tile = JsonSerializer.Deserialize<TileDefinition>("""{"id":"t","uses":"voice.openclaw","label":"","icon":"","voice":"openClaw"}""", LayoutJson.Options)!;
        Assert.Equal(VoicePart.Assistant, tile.Voice);
    }

    [Fact]
    public void A_catalog_from_before_voice_reads_with_none_switched_on_and_round_trips()
    {
        var old = JsonSerializer.Deserialize<TileCatalog>("""{"version":2,"widgets":[]}""", LayoutJson.Options)!;
        Assert.Empty(old.Voice);
        var on = old.SwitchVoice(VoicePart.Dictate, true);
        var back = JsonSerializer.Deserialize<TileCatalog>(JsonSerializer.Serialize(on, LayoutJson.Options), LayoutJson.Options)!;
        Assert.Equal([VoicePart.Dictate], back.Voice);
        Assert.Contains("\"dictate\"", JsonSerializer.Serialize(on, LayoutJson.Options));
    }
}

public class SpeechTests
{
    static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    const string Pipelines = """
        {"pipelines":[
          {"id":"a","name":"Home Assistant","stt_engine":"stt.faster_whisper","stt_language":"en","tts_engine":"tts.piper","tts_language":"en_GB","tts_voice":null},
          {"id":"b","name":"Home Assistant Cloud","stt_engine":"stt.home_assistant_cloud","stt_language":"en-GB","tts_engine":"tts.home_assistant_cloud","tts_language":"en-GB","tts_voice":"LibbyNeural"}
        ],"preferred_pipeline":"b"}
        """;

    [Fact]
    public void The_preferred_pipeline_is_chosen_unless_another_is_named()
    {
        var p = HaPipeline.Choose(Json(Pipelines))!;
        Assert.Equal("b", p.Id);
        Assert.Equal("stt.home_assistant_cloud", p.SttEngine);
        Assert.Equal("LibbyNeural", p.TtsVoice);
        Assert.Equal("a", HaPipeline.Choose(Json(Pipelines), "a")!.Id);
        Assert.Null(HaPipeline.Choose(Json(Pipelines), "a")!.TtsVoice);
        Assert.Equal("a", HaPipeline.Choose(Json("""{"pipelines":[{"id":"a","name":"A"}],"preferred_pipeline":"gone"}"""))!.Id);
        Assert.Null(HaPipeline.Choose(Json("""{"pipelines":[]}""")));
    }

    [Fact]
    public void The_recording_is_described_as_raw_16_bit_mono_and_the_answer_read()
    {
        Assert.Equal("format=wav; codec=pcm; sample_rate=16000; bit_rate=16; channel=1; language=en-GB",
            HaSpeech.SpeechContent(new Utterance([], 16000), "en-GB"));
        Assert.Equal("What time is it?", HaSpeech.ReadTranscript(Json("""{"result":"success","text":" What time is it? "}""")));
        Assert.Equal("", HaSpeech.ReadTranscript(Json("""{"result":"success","text":null}""")));
        Assert.Throws<SpeechException>(() => HaSpeech.ReadTranscript(Json("""{"result":"error","text":null}""")));
    }

    static short[] Tone(int ms, double amplitude, int rate = 16000) =>
        Enumerable.Range(0, rate * ms / 1000).Select(i => (short)(amplitude * Math.Sin(i * 2 * Math.PI * 300 / rate))).ToArray();

    static Heard Feed(SpeechEnd end, short[] samples)
    {
        var state = Heard.Waiting;
        for (var i = 0; i < samples.Length; i += 320) state = end.Add(samples.AsSpan(i, Math.Min(320, samples.Length - i)));
        return state;
    }

    [Fact]
    public void Speech_well_above_the_room_starts_and_a_pause_ends_it()
    {
        var end = new SpeechEnd(16000);
        Assert.Equal(Heard.Waiting, Feed(end, Tone(500, 60)));      // the room, about -60 dBFS... quieter here
        Assert.Equal(Heard.Speaking, Feed(end, Tone(1500, 2000)));  // speech, ~30 dB over it
        Assert.Equal(Heard.Speaking, Feed(end, Tone(600, 60)));     // a breath
        Assert.Equal(Heard.Finished, Feed(end, Tone(700, 60)));     // and done
    }

    [Fact]
    public void Nothing_but_the_room_gives_up_and_endless_speech_is_cut_off()
    {
        Assert.Equal(Heard.NothingHeard, Feed(new SpeechEnd(16000), Tone(6500, 60)));
        var talker = new SpeechEnd(16000);
        Feed(talker, Tone(300, 60));
        Assert.Equal(Heard.TooLong, Feed(talker, Tone(20000, 3000)));
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(15.85)]   // the controller's 24 dB of mic gain
    public void The_level_reads_from_the_room_so_a_quiet_room_shows_nothing_at_any_gain(double gain)
    {
        var end = new SpeechEnd(16000);
        Feed(end, Tone(200, 60 * gain));
        Assert.Equal(0, end.Level);                 // still learning the room
        Feed(end, Tone(1000, 60 * gain));
        Assert.True(end.Level < 0.05, $"room read {end.Level}");
        Feed(end, Tone(300, 60 * gain * 17.8));     // speech, 25 dB over the room
        Assert.True(end.Level > 0.5, $"speech read {end.Level}");
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(15.85)]
    public void The_rooms_own_wobble_draws_no_line(double gain)
    {
        // Measured on the Show (2026-12-09): a quiet room's level moves about ±2 dB from one 20 ms piece to
        // the next, with the odd piece further out. Nothing short of speech should draw on the meter.
        var end = new SpeechEnd(16000);
        Feed(end, Tone(500, 60 * gain));
        Feed(end, Tone(20, 60 * gain * 2.24));   // 7 dB over the room
        Assert.Equal(0, end.Level);
    }

    [Fact]
    public void A_recorder_that_starts_silent_doesnt_make_the_room_read_as_sound()
    {
        // Android's recorder can hand over silence (or a ramp) before the microphone is really on.
        const double room = 60 * 15.85;   // with the controller's 24 dB of gain
        var end = new SpeechEnd(16000);
        Feed(end, new short[16000 * 150 / 1000]);
        Feed(end, Tone(250, room));
        Assert.True(end.Level < 0.05, $"room read {end.Level}");
        Assert.Equal(Heard.Waiting, Feed(end, Tone(500, room)));
    }

    [Fact]
    public void A_click_while_it_learns_the_room_doesnt_deafen_it()
    {
        var end = new SpeechEnd(16000);
        Feed(end, Tone(160, 60));
        Feed(end, Tone(20, 1200));                                   // a click, 26 dB over the room
        Feed(end, Tone(320, 60));
        Assert.Equal(Heard.Speaking, Feed(end, Tone(300, 60 * 5.6)));   // speech only 15 dB over the room
    }

    [Fact]
    public void A_quiet_recording_is_raised_to_the_target_but_by_no_more_than_30_dB()
    {
        short[] quiet = [500, -1000, 250];   // needs about +27 dB, under the cap
        var raised = Loudness.Raise(quiet.SelectMany(BitConverter.GetBytes).ToArray());
        var peak = Enumerable.Range(0, 3).Max(i => Math.Abs((int)BitConverter.ToInt16(raised, i * 2)));
        Assert.InRange(peak, 22936, 22938);

        Assert.Equal(Math.Pow(10, 1.5), Loudness.GainFor([1, -2]), 3);   // capped at +30 dB
        Assert.Equal(1, Loudness.GainFor([30000]));                       // already loud: left alone
        Assert.Equal(1, Loudness.GainFor([0, 0]));
    }
}
