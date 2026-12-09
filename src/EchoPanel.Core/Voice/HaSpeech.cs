using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using EchoPanel.Core.HomeAssistant;

namespace EchoPanel.Core.Voice;

/// <summary>
/// The speech engines of one Home Assistant Assist pipeline, as assist_pipeline/pipeline/list gives
/// them: which speech-to-text and text-to-speech engines, in which language, with which voice.
/// </summary>
public sealed record HaPipeline(string Id, string Name, string? SttEngine, string? SttLanguage, string? TtsEngine, string? TtsLanguage, string? TtsVoice)
{
    /// <summary>
    /// The pipeline with <paramref name="wanted"/> as its id, or the one Home Assistant prefers, from
    /// the result of assist_pipeline/pipeline/list; null when there is none.
    /// </summary>
    public static HaPipeline? Choose(JsonElement list, string? wanted = null)
    {
        if (list.ValueKind != JsonValueKind.Object || !list.TryGetProperty("pipelines", out var pipelines) || pipelines.ValueKind != JsonValueKind.Array)
            return null;
        var preferred = Text(list, "preferred_pipeline");
        HaPipeline? first = null, chosen = null;
        foreach (var p in pipelines.EnumerateArray())
        {
            if (Text(p, "id") is not { } id) continue;
            var pipeline = new HaPipeline(id, Text(p, "name") ?? id, Text(p, "stt_engine"), Text(p, "stt_language"),
                Text(p, "tts_engine"), Text(p, "tts_language"), Text(p, "tts_voice"));
            first ??= pipeline;
            if (id == wanted) return pipeline;
            if (id == preferred) chosen = pipeline;
        }
        return chosen ?? first;
    }

    static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
}

/// <summary>
/// Speech through Home Assistant, with the engines of its Assist pipeline (<see cref="HaPipeline"/>):
/// the same speech the house's voice satellites use. Speech to text is REST's /api/stt/&lt;engine&gt;, given
/// the raw recording; text to speech is /api/tts_get_url, then the file it names.
/// </summary>
public sealed class HaSpeech(HttpClient http, Uri address, string token, Func<CancellationToken, Task<HaPipeline?>> pipeline)
    : ISpeechToText, ITextToSpeech
{
    HaPipeline? known;

    /// <summary>The header that says what the recording is, as /api/stt wants it.</summary>
    public static string SpeechContent(Utterance speech, string language) =>
        $"format=wav; codec=pcm; sample_rate={speech.SampleRate}; bit_rate=16; channel=1; language={language}";

    /// <summary>What /api/stt answered: the text, "" when nothing was heard.</summary>
    /// <exception cref="SpeechException">It answered with an error.</exception>
    public static string ReadTranscript(JsonElement answer)
    {
        var result = answer.TryGetProperty("result", out var r) ? r.GetString() : null;
        if (result != "success")
            throw new SpeechException("Home Assistant couldn't make out the speech.");
        return answer.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()!.Trim() : "";
    }

    async Task<HaPipeline> Pipeline(CancellationToken ct)
    {
        if (known is { } p) return p;
        try { known = await pipeline(ct); }
        catch (Exception e) when (e is HaException or IOException or HttpRequestException or JsonException)
        {
            throw new SpeechException("Couldn't ask Home Assistant which speech to use.", e);
        }
        return known ?? throw new SpeechException("Home Assistant has no Assist pipeline to take its speech from.");
    }

    public async Task<string> Transcribe(Utterance speech, CancellationToken ct = default)
    {
        var p = await Pipeline(ct);
        if (p.SttEngine is not { } engine)
            throw new SpeechException($"Home Assistant's \"{p.Name}\" pipeline has no speech-to-text.");
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(address, $"api/stt/{Uri.EscapeDataString(engine)}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.TryAddWithoutValidation("X-Speech-Content", SpeechContent(speech, p.SttLanguage ?? "en"));
        request.Content = new ByteArrayContent(speech.Pcm);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        var answer = await Send(request, ct);
        using var json = JsonDocument.Parse(answer);
        return ReadTranscript(json.RootElement);
    }

    public async Task<SpokenAudio> Speak(string text, CancellationToken ct = default)
    {
        var p = await Pipeline(ct);
        if (p.TtsEngine is not { } engine)
            throw new SpeechException($"Home Assistant's \"{p.Name}\" pipeline has no text-to-speech.");
        var body = new JsonObject { ["engine_id"] = engine, ["message"] = text };
        if (p.TtsLanguage is { } language) body["language"] = language;
        if (p.TtsVoice is { } voice) body["options"] = new JsonObject { ["voice"] = voice };
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(address, "api/tts_get_url"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(body);
        using var json = JsonDocument.Parse(await Send(request, ct));
        // The path, not the url: the url carries Home Assistant's own idea of its address, which the
        // Show may not reach the same way.
        var path = json.RootElement.TryGetProperty("path", out var pe) ? pe.GetString() : null;
        if (path is not { Length: > 0 })
            throw new SpeechException("Home Assistant didn't say where the speech is.");
        using var get = new HttpRequestMessage(HttpMethod.Get, new Uri(address, path.TrimStart('/')));
        get.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        try
        {
            using var response = await http.SendAsync(get, ct);
            response.EnsureSuccessStatusCode();
            var bytes = await response.Content.ReadAsByteArrayAsync(ct);
            return new SpokenAudio(bytes, response.Content.Headers.ContentType?.MediaType ?? "audio/mpeg");
        }
        catch (HttpRequestException e)
        {
            throw new SpeechException("Couldn't fetch the speech from Home Assistant.", e);
        }
    }

    async Task<byte[]> Send(HttpRequestMessage request, CancellationToken ct)
    {
        try
        {
            using var response = await http.SendAsync(request, ct);
            var bytes = await response.Content.ReadAsByteArrayAsync(ct);
            if (!response.IsSuccessStatusCode)
                throw new SpeechException($"Home Assistant's speech answered {(int)response.StatusCode}.");
            return bytes;
        }
        catch (HttpRequestException e)
        {
            throw new SpeechException("Couldn't reach Home Assistant for speech.", e);
        }
    }
}
