namespace EchoPanel;

public partial class MainPage : ContentPage
{
    int taps;
    readonly Color[] colours = { Color.FromArgb("#101418"), Color.FromArgb("#1B2A3A"), Color.FromArgb("#2A1B2E"), Color.FromArgb("#1E2B22") };
    int colour;

    public MainPage()
    {
        InitializeComponent();
        UpdateClock();
        Dispatcher.StartTimer(TimeSpan.FromSeconds(1), () => { UpdateClock(); return true; });

        var d = DeviceDisplay.MainDisplayInfo;
        InfoLabel.Text = $"EchoPanel test · {DeviceInfo.Model} · Android {DeviceInfo.VersionString} · {d.Width}×{d.Height} @ {d.Density:0.##}x";
    }

    void UpdateClock()
    {
        var now = DateTime.Now;
        ClockLabel.Text = now.ToString("HH:mm");
        DateLabel.Text = now.ToString("dddd d MMMM");
    }

    void OnTap(object? sender, EventArgs e)
    {
        taps++;
        TapButton.Text = taps == 1 ? "1 tap" : $"{taps} taps";
    }

    void OnColour(object? sender, EventArgs e)
    {
        colour = (colour + 1) % colours.Length;
        BackgroundColor = colours[colour];
    }
}
