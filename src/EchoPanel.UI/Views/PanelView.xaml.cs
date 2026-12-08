namespace EchoPanel.UI.Views;

public partial class PanelView : ContentView
{
    public static readonly BindableProperty PagesProperty = BindableProperty.Create(
        nameof(Pages), typeof(IReadOnlyList<PageState>), typeof(PanelView),
        propertyChanged: (b, _, value) => ((PanelView)b).Carousel.ItemsSource = value as IReadOnlyList<PageState>);

    public IReadOnlyList<PageState>? Pages
    {
        get => (IReadOnlyList<PageState>?)GetValue(PagesProperty);
        set => SetValue(PagesProperty, value);
    }

    /// <summary>How long the panel waits on another page before sliding back home; never when null.</summary>
    public TimeSpan? ReturnHomeAfter { get; set; } = TimeSpan.FromMinutes(2);

    readonly IDispatcherTimer returnHome;

    public PanelView()
    {
        InitializeComponent();
        returnHome = Dispatcher.CreateTimer();
        returnHome.IsRepeating = false;
        returnHome.Tick += (_, _) => Carousel.ScrollTo(0, animate: true);
    }

    void OnPositionChanged(object? sender, PositionChangedEventArgs e)
    {
        returnHome.Stop();
        if (e.CurrentPosition == 0 || ReturnHomeAfter is not { } after) return;
        returnHome.Interval = after;
        returnHome.Start();
    }
}
