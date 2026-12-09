namespace EchoPanel.Core.Voice;

/// <summary>
/// Something the Show does with its own microphone. Each is built in: its name, look and what a tap
/// does are fixed (<see cref="VoiceParts"/>), and it is only switched on or off.
/// </summary>
public enum VoicePart
{
    /// <summary>
    /// The Show as an EchoMuse voice satellite: a tap works like an Echo Dot's action button, starting a
    /// conversation through Home Assistant's Assist pipeline or ending one. Saved under its name from before
    /// EchoMuse, so catalogs and layouts already saved still read.
    /// </summary>
    [System.Text.Json.Serialization.JsonStringEnumMemberName("openClaw")]
    Assistant,
    /// <summary>Speak, and the words are typed on the companion's PC, into whatever has the focus.</summary>
    Dictate,
}

/// <summary>How one of the voice parts looks; the same on every Show.</summary>
/// <param name="NeedsPc">The words go to the companion's PC, so the part only works while the PC is.</param>
public sealed record VoicePartInfo(VoicePart Part, string Id, string Name, string Icon, string Accent, string Description, bool NeedsPc);

/// <summary>The voice parts, with ids of their own that nothing else can take ("voice.dictate").</summary>
public static class VoiceParts
{
    public static readonly IReadOnlyList<VoicePartInfo> All =
    [
        // The id is from before EchoMuse, kept so tiles already placed stay where they are.
        new(VoicePart.Assistant, "voice.openclaw", "Assistant", "robot-outline", Accents.Violet,
            "Tap to talk, as with an Echo Dot's action button: the Show joins your EchoMuse controller as a "
            + "voice satellite, so what you say goes through Home Assistant's Assist pipeline like the Dots' "
            + "(the same conversation, follow-up questions and all), and the answer is spoken. Tap again to end "
            + "the conversation.", NeedsPc: false),
        new(VoicePart.Dictate, "voice.dictate", "Dictate", "microphone-message", Accents.Teal,
            "Tap and speak, and your words are typed on this PC into whatever window has the focus, as if you "
            + "had typed them.", NeedsPc: true),
    ];

    public static VoicePartInfo Of(VoicePart part) => All.First(p => p.Part == part);
    public static string IdOf(VoicePart part) => Of(part).Id;
    public static VoicePartInfo? Find(string? id) => All.FirstOrDefault(p => p.Id == id);
}
