using EchoPanel.Models;

namespace EchoPanel;

public partial class MainPage : ContentPage
{
    /// <summary>How long the panel waits on another page before sliding back home.</summary>
    static readonly TimeSpan ReturnHomeAfter = TimeSpan.FromMinutes(2);

    readonly IDispatcherTimer returnHome;

    public MainPage()
    {
        InitializeComponent();
        Pages.ItemsSource = SampleData.Pages();

        returnHome = Dispatcher.CreateTimer();
        returnHome.Interval = ReturnHomeAfter;
        returnHome.IsRepeating = false;
        returnHome.Tick += (_, _) => Pages.ScrollTo(0, animate: true);
    }

    void OnPositionChanged(object? sender, PositionChangedEventArgs e)
    {
        returnHome.Stop();
        if (e.CurrentPosition != 0) returnHome.Start();
    }
}
