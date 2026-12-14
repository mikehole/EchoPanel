using System.ComponentModel;

namespace EchoPanel.UI;

/// <summary>
/// The line at the top of the home page: the Show's name, or that it can't find its PC
/// (<see cref="EchoPanel.Core.Link.LinkWatch"/>). Tapping it says so to whoever listens to <see cref="Tapped"/>.
/// </summary>
public sealed class PanelName : INotifyPropertyChanged
{
    public static PanelName Instance { get; } = new();

    string text = EchoPanel.Core.PanelSettings.DefaultName;
    string? companion;
    bool lost;

    public string Text
    {
        get => text;
        set
        {
            if (text == value) return;
            text = value;
            Raise();
        }
    }

    /// <summary>What the line shows.</summary>
    public string Status => EchoPanel.Core.Link.LinkWatch.Status(text, companion, lost);

    public bool Lost => lost;

    public void SetLost(string? companionName, bool isLost)
    {
        if (companion == companionName && lost == isLost) return;
        companion = companionName;
        lost = isLost;
        Raise();
    }

    public event Action? Tapped;

    public void Tap() => Tapped?.Invoke();

    void Raise()
    {
        PropertyChanged?.Invoke(this, new(nameof(Text)));
        PropertyChanged?.Invoke(this, new(nameof(Status)));
        PropertyChanged?.Invoke(this, new(nameof(Lost)));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
