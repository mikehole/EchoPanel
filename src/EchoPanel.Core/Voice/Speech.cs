namespace EchoPanel.Core.Voice;

/// <summary>What the microphone heard: 16-bit signed little-endian PCM, one channel.</summary>
public sealed record Utterance(byte[] Pcm, int SampleRate)
{
    public TimeSpan Length => TimeSpan.FromSeconds(Pcm.Length / 2.0 / SampleRate);
}

/// <summary>Speech to play: the bytes of an audio file and what kind it is ("audio/mpeg").</summary>
public sealed record SpokenAudio(byte[] Bytes, string MimeType);

/// <summary>
/// Turns speech into text. The Show has no recogniser of its own, so this is always a service it
/// reaches: Home Assistant's Assist pipeline now, others later, each behind this one interface.
/// </summary>
public interface ISpeechToText
{
    /// <summary>What was said, or "" when nothing was recognised.</summary>
    /// <exception cref="SpeechException">The service couldn't be reached or refused.</exception>
    Task<string> Transcribe(Utterance speech, CancellationToken ct = default);
}

/// <summary>Turns text into speech, for the same reason and in the same way as <see cref="ISpeechToText"/>.</summary>
public interface ITextToSpeech
{
    /// <exception cref="SpeechException">The service couldn't be reached or refused.</exception>
    Task<SpokenAudio> Speak(string text, CancellationToken ct = default);
}

/// <summary>A speech service failed; <see cref="Exception.Message"/> says how, in words for the Show.</summary>
public sealed class SpeechException(string message, Exception? inner = null) : Exception(message, inner);
