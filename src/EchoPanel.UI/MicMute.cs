using System.ComponentModel;

namespace EchoPanel.UI;

/// <summary>
/// The microphone at the top of the home page, after the status: the Assistant's mute. Shown only on a Show
/// that is an EchoMuse device (never in the companion's designer). Tapping it says so to whoever listens to
/// <see cref="Tapped"/>, which decides.
/// </summary>
public sealed class MicMute : INotifyPropertyChanged
{
    public static MicMute Instance { get; } = new();

    bool shown, muted;

    public bool Shown => shown;

    public bool Muted => muted;

    public string Glyph => Mdi.Glyph(muted ? "microphone-off" : "microphone");

    public Color Colour => muted ? Theme.Coral : Theme.TextMuted;

    /// <summary>"Muted" while muted; nothing otherwise.</summary>
    public string Label => muted ? "Muted" : "";

    public void Set(bool isShown, bool isMuted)
    {
        if (shown == isShown && muted == isMuted) return;
        shown = isShown;
        muted = isMuted;
        foreach (var name in new[] { nameof(Shown), nameof(Muted), nameof(Glyph), nameof(Colour), nameof(Label) })
            PropertyChanged?.Invoke(this, new(name));
    }

    public event Action? Tapped;

    public void Tap() => Tapped?.Invoke();

    public event PropertyChangedEventHandler? PropertyChanged;
}
