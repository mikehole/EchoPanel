using EchoPanel.UI;
using Microsoft.Maui.Controls.Shapes;

namespace EchoPanel.Panel;

/// <summary>
/// The OpenClaw agent's answer to a prompt tile, on a card over the dimmed page: the tile's name, the
/// time it came and the answer, which scrolls when it is long. It stays until Dismiss is tapped, however
/// long that is; answers that come meanwhile wait their turn and show one after another.
/// </summary>
public sealed class AnswerSheet : ContentView
{
    /// <summary>Touches this soon after opening belong to whatever opened it, not to the sheet.</summary>
    static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(350);

    sealed record Shown(string TileId, string Title, string Message, DateTime At);

    readonly Queue<Shown> waiting = new();
    readonly Label title = new() { FontFamily = "OpenSansSemibold", FontSize = 22, TextColor = Theme.Text, LineBreakMode = LineBreakMode.TailTruncation };
    readonly Label when = new() { FontSize = 15, TextColor = Theme.TextMuted, VerticalOptions = LayoutOptions.Center };
    readonly Label message = new() { FontSize = 20, TextColor = Theme.Text, LineBreakMode = LineBreakMode.WordWrap };
    readonly ScrollView scroll;
    readonly Label more = new() { FontSize = 15, TextColor = Theme.TextMuted, HorizontalOptions = LayoutOptions.Start, VerticalOptions = LayoutOptions.Center };
    Shown? current;
    DateTime openedAt;

    /// <summary>An answer was put away; carries its tile's id.</summary>
    public event Action<string>? Dismissed;

    public AnswerSheet()
    {
        IsVisible = false;
        scroll = new ScrollView { Content = message, MaximumHeightRequest = 250 };

        var dismiss = new Border
        {
            HeightRequest = 64,
            WidthRequest = 200,
            StrokeThickness = 0,
            BackgroundColor = Theme.Tint(Theme.Violet),
            StrokeShape = new RoundRectangle { CornerRadius = 18 },
            HorizontalOptions = LayoutOptions.End,
            Content = new Label
            {
                Text = "Dismiss", FontFamily = "OpenSansSemibold", FontSize = 20, TextColor = Theme.Soft(Theme.Violet),
                HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
            },
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => { if (DateTime.UtcNow - openedAt > Settle) Next(); };
        dismiss.GestureRecognizers.Add(tap);

        var header = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 16, Children = { title } };
        header.Add(when, 1, 0);
        var footer = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, Children = { more } };
        footer.Add(dismiss, 1, 0);

        var card = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Theme.TileOff,
            StrokeShape = new RoundRectangle { CornerRadius = 28 },
            Padding = new Thickness(36, 28),
            WidthRequest = 760,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Content = new VerticalStackLayout { Spacing = 18, Children = { header, scroll, footer } },
        };
        // Only Dismiss puts an answer away: a stray tap on the page around it would lose it.
        Content = new Grid { BackgroundColor = Color.FromArgb("#CC0F1317"), Children = { card } };
        Content.GestureRecognizers.Add(new TapGestureRecognizer());
    }

    /// <summary>Shows an answer now, or after the ones already waiting.</summary>
    public void Show(string tileId, string title, string text, DateTime at)
    {
        var shown = new Shown(tileId, title, text, at);
        if (current is null) Open(shown);
        else
        {
            waiting.Enqueue(shown);
            ShowMore();
        }
    }

    void Open(Shown shown)
    {
        current = shown;
        openedAt = DateTime.UtcNow;
        title.Text = shown.Title;
        when.Text = shown.At.ToLocalTime().ToString("HH:mm");
        message.Text = shown.Message;
        _ = scroll.ScrollToAsync(0, 0, false);
        ShowMore();
        IsVisible = true;
    }

    void ShowMore() => more.Text = waiting.Count switch { 0 => "", 1 => "1 more answer", var n => $"{n} more answers" };

    void Next()
    {
        if (current is { } done) Dismissed?.Invoke(done.TileId);
        current = null;
        if (waiting.TryDequeue(out var next)) Open(next);
        else IsVisible = false;
    }
}
