using System.ComponentModel;
using EchoPanel.UI;
using Microsoft.Maui.Controls.Shapes;

namespace EchoPanel.Panel;

/// <summary>
/// A dimmable light's brightness, opened by holding its tile: a tall bar to drag or tap, the level
/// beside it, and the page dimmed behind. The light follows the finger while it moves; a tap outside
/// closes it, and so does leaving it alone for a while.
/// </summary>
public sealed class BrightnessSheet : ContentView
{
    const double BarHeight = 300;
    const double BarWidth = 116;
    static readonly TimeSpan SendEvery = TimeSpan.FromMilliseconds(250);
    static readonly TimeSpan CloseAfter = TimeSpan.FromSeconds(10);

    readonly Label title = new() { FontFamily = "OpenSansSemibold", FontSize = 22, TextColor = Theme.Text, LineBreakMode = LineBreakMode.TailTruncation };
    readonly Label level = new() { FontFamily = "OpenSansSemibold", FontSize = 56 };
    readonly Label hint = new() { FontSize = 14, TextColor = Theme.TextSecondary, Text = "Drag the bar, or tap a point on it." };
    readonly BoxView fill = new() { VerticalOptions = LayoutOptions.End, HeightRequest = 0 };
    readonly Border bar;
    readonly IDispatcherTimer idle;

    /// <summary>Touches this soon after opening belong to whatever opened it, not to the sheet.</summary>
    static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(350);

    TileState? tile;
    DateTime openedAt;
    bool Settled => DateTime.UtcNow - openedAt > Settle;
    int percent;
    int startPercent;
    bool dragging;
    DateTime lastSent;
    int? sentPercent;

    /// <summary>The level to set on the light (0 turns it off). Raised while dragging, at most every quarter second, and when it ends.</summary>
    public event Action<TileState, int>? LevelChosen;

    public BrightnessSheet()
    {
        IsVisible = false;
        idle = Dispatcher.CreateTimer();
        idle.IsRepeating = false;
        idle.Interval = CloseAfter;
        idle.Tick += (_, _) => Close();

        bar = new Border
        {
            WidthRequest = BarWidth,
            HeightRequest = BarHeight,
            StrokeThickness = 0,
            BackgroundColor = Color.FromArgb("#262D35"),
            StrokeShape = new RoundRectangle { CornerRadius = 28 },
            Content = new Grid { Children = { fill } },
        };
        var pan = new PanGestureRecognizer();
        pan.PanUpdated += OnPan;
        bar.GestureRecognizers.Add(pan);
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, e) =>
        {
            if (!Settled || e.GetPosition(bar) is not { } at) return;
            Set((int)Math.Round((1 - at.Y / BarHeight) * 100), final: true);
        };
        bar.GestureRecognizers.Add(tap);

        var card = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Theme.TileOff,
            StrokeShape = new RoundRectangle { CornerRadius = 28 },
            Padding = new Thickness(28),
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Content = new Grid
            {
                ColumnDefinitions = { new(GridLength.Auto), new(new GridLength(280)) },
                ColumnSpacing = 32,
                Children =
                {
                    bar,
                    InColumn(1, new VerticalStackLayout
                    {
                        Spacing = 6,
                        VerticalOptions = LayoutOptions.Center,
                        Children = { title, level, hint },
                    }),
                },
            },
        };
        // The card swallows its own taps, so only a tap on the dimmed page around it closes the sheet.
        card.GestureRecognizers.Add(new TapGestureRecognizer());

        var backdrop = new Grid { BackgroundColor = Color.FromArgb("#CC0F1317"), Children = { card } };
        var close = new TapGestureRecognizer();
        close.Tapped += (_, _) => { if (Settled) Close(); };
        backdrop.GestureRecognizers.Add(close);
        Content = backdrop;
    }

    static View InColumn(int column, View view)
    {
        Grid.SetColumn(view, column);
        return view;
    }

    public void Open(TileState light)
    {
        if (tile is not null) tile.PropertyChanged -= OnTileChanged;
        tile = light;
        tile.PropertyChanged += OnTileChanged;
        sentPercent = null;
        openedAt = DateTime.UtcNow;
        title.Text = light.Label;
        fill.Color = light.Accent;
        level.TextColor = Theme.Soft(light.Accent);
        Show(Current(light));
        IsVisible = true;
        idle.Stop();
        idle.Start();
    }

    public void Close()
    {
        idle.Stop();
        dragging = false;
        if (tile is not null) tile.PropertyChanged -= OnTileChanged;
        tile = null;
        IsVisible = false;
    }

    static int Current(TileState light) => light.IsOn ? light.Brightness ?? 100 : 0;

    /// <summary>Home Assistant's answer, followed unless the finger is on the bar.</summary>
    void OnTileChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (dragging || tile is null || e.PropertyName is not (nameof(TileState.Brightness) or nameof(TileState.IsOn))) return;
        Show(Current(tile));
    }

    void OnPan(object? sender, PanUpdatedEventArgs e)
    {
        switch (e.StatusType)
        {
            case GestureStatus.Started when !Settled:
                return;
            case GestureStatus.Started:
                dragging = true;
                startPercent = percent;
                break;
            case GestureStatus.Running when dragging:
                Set(startPercent + (int)Math.Round(-e.TotalY / BarHeight * 100), final: false);
                break;
            case GestureStatus.Completed or GestureStatus.Canceled when dragging:
                dragging = false;
                Set(percent, final: true);
                break;
        }
    }

    void Set(int value, bool final)
    {
        idle.Stop();
        idle.Start();
        Show(Math.Clamp(value, 0, 100));
        if (tile is null) return;
        var now = DateTime.UtcNow;
        if (percent == sentPercent || (!final && now - lastSent < SendEvery)) return;
        lastSent = now;
        sentPercent = percent;
        LevelChosen?.Invoke(tile, percent);
    }

    void Show(int value)
    {
        percent = value;
        fill.HeightRequest = BarHeight * value / 100.0;
        level.Text = value == 0 ? "Off" : $"{value}%";
    }
}
