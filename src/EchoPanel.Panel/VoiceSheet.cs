using EchoPanel.UI;
using Microsoft.Maui.Controls.Shapes;

namespace EchoPanel.Panel;

/// <summary>
/// What a voice tile shows while it works, over the dimmed page: its icon and what it's doing (listening,
/// with a level that moves with the voice; thinking; speaking), and for Dictate what was heard. A tap
/// anywhere stops it and closes it (for the Assistant, that is the action button: it ends the
/// conversation); it closes itself when the work is done.
/// </summary>
public sealed class VoiceSheet : ContentView
{
    static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(350);

    readonly IconView icon = new() { Size = 40, HorizontalOptions = LayoutOptions.Center };
    readonly Label status = new()
    {
        FontFamily = "OpenSansSemibold", FontSize = 24, TextColor = Theme.Text, HorizontalTextAlignment = TextAlignment.Center,
    };
    readonly BoxView level = new() { HeightRequest = 6, CornerRadius = 3, HorizontalOptions = LayoutOptions.Center, WidthRequest = 0 };
    readonly Label heard = new()
    {
        FontSize = 18, TextColor = Theme.TextSecondary, HorizontalTextAlignment = TextAlignment.Center,
        LineBreakMode = LineBreakMode.WordWrap, FontAttributes = FontAttributes.Italic,
    };
    readonly IDispatcherTimer closer;
    DateTime openedAt;
    Color accent = Theme.Teal;

    /// <summary>The person tapped to stop: cancel whatever is going on.</summary>
    public event Action? Stopped;

    public VoiceSheet()
    {
        IsVisible = false;
        closer = Dispatcher.CreateTimer();
        closer.IsRepeating = false;
        closer.Tick += (_, _) => Close();

        var card = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Theme.TileOff,
            StrokeShape = new RoundRectangle { CornerRadius = 28 },
            Padding = new Thickness(36, 28),
            WidthRequest = 680,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Content = new VerticalStackLayout
            {
                Spacing = 14,
                Children =
                {
                    icon, status,
                    new Grid { HeightRequest = 6, WidthRequest = 240, HorizontalOptions = LayoutOptions.Center, Children = { level } },
                    heard,
                },
            },
        };
        var backdrop = new Grid { BackgroundColor = Color.FromArgb("#D90F1317"), Children = { card } };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) =>
        {
            if (DateTime.UtcNow - openedAt < Settle) return;   // the tap that opened it
            Stopped?.Invoke();
            Close();
        };
        backdrop.GestureRecognizers.Add(tap);
        card.GestureRecognizers.Add(tap);
        Content = backdrop;
    }

    public void Open(TileState tile) => Open(tile.Icon, tile.Accent);

    public bool IsOpen => IsVisible;

    public void Open(string? iconName, Color tileAccent)
    {
        closer.Stop();
        openedAt = DateTime.UtcNow;
        accent = tileAccent;
        icon.Icon = iconName;
        icon.Color = Theme.Soft(accent);
        level.Color = accent;
        heard.Text = "";
        IsVisible = true;
    }

    /// <summary>What it's doing, in a word or two: "Listening…".</summary>
    public void Show(string doing, bool listening = false)
    {
        closer.Stop();
        status.Text = doing;
        status.TextColor = Theme.Text;
        level.IsVisible = listening;
        if (!listening) level.WidthRequest = 0;
    }

    /// <summary>The loudness, 0 to 1, while listening.</summary>
    public void Level(double loudness) => level.WidthRequest = 240 * Math.Clamp(loudness, 0, 1);

    public void Heard(string text) => heard.Text = $"“{text}”";

    /// <summary>Something went wrong: says what, and closes after long enough to read it.</summary>
    public void Problem(string message)
    {
        level.IsVisible = false;
        status.Text = message;
        status.TextColor = Theme.Coral;
        CloseIn(TimeSpan.FromSeconds(Math.Clamp(message.Length / 12.0, 6, 30)));
    }

    /// <summary>Closes after <paramref name="wait"/> unless something opens it again first.</summary>
    public void CloseIn(TimeSpan wait)
    {
        closer.Stop();
        closer.Interval = wait;
        closer.Start();
    }

    public void Close()
    {
        closer.Stop();
        IsVisible = false;
    }
}
