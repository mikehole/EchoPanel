using System.ComponentModel;

namespace EchoPanel.UI;

/// <summary>The Show's name from its settings, drawn on the home page. Like the clock, one for every page.</summary>
public sealed class PanelName : INotifyPropertyChanged
{
    public static PanelName Instance { get; } = new();

    string text = EchoPanel.Core.PanelSettings.DefaultName;

    public string Text
    {
        get => text;
        set
        {
            if (text == value) return;
            text = value;
            PropertyChanged?.Invoke(this, new(nameof(Text)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
