using EchoPanel.UI;
using Microsoft.Maui.Controls.Shapes;

namespace EchoPanel.Panel;

/// <summary>
/// Asks before a tile runs something that can't be taken back, such as leaving a meeting: the question,
/// No, and Yes in the tile's own colour, with the page dimmed behind. A tap outside, or leaving it
/// alone, is a no. Also asks the Show's own questions (<see cref="Ask"/>), such as pairing with another PC.
/// </summary>
public sealed class ConfirmSheet : ContentView
{
    static readonly TimeSpan CloseAfter = TimeSpan.FromSeconds(10);
    static readonly TimeSpan AskFor = TimeSpan.FromMinutes(2);

    /// <summary>Touches this soon after opening belong to the tap that opened it, not to the sheet.</summary>
    static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(350);

    readonly Label question = new()
    {
        FontFamily = "OpenSansSemibold", FontSize = 26, TextColor = Theme.Text,
        HorizontalTextAlignment = TextAlignment.Center, LineBreakMode = LineBreakMode.WordWrap,
    };
    readonly Border yes;
    readonly Label yesText = new() { FontFamily = "OpenSansSemibold", FontSize = 20, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
    readonly Label noText = new() { Text = "No", FontFamily = "OpenSansSemibold", FontSize = 20, TextColor = Theme.Text,
                                    HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
    readonly IDispatcherTimer idle;
    Action? onYes;
    DateTime openedAt;
    bool Settled => DateTime.UtcNow - openedAt > Settle;

    /// <summary>The answer was yes: run the tile.</summary>
    public event Action<TileState>? Confirmed;

    public ConfirmSheet()
    {
        IsVisible = false;
        idle = Dispatcher.CreateTimer();
        idle.IsRepeating = false;
        idle.Interval = CloseAfter;
        idle.Tick += (_, _) => Close();

        var no = Choice(noText, Color.FromArgb("#262D35"), Close);
        yes = Choice(yesText, Theme.TileOff, () =>
        {
            var chosen = onYes;
            Close();
            chosen?.Invoke();
        });

        var card = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Theme.TileOff,
            StrokeShape = new RoundRectangle { CornerRadius = 28 },
            Padding = new Thickness(36, 32),
            WidthRequest = 520,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Content = new VerticalStackLayout
            {
                Spacing = 28,
                Children =
                {
                    question,
                    new Grid
                    {
                        ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) },
                        ColumnSpacing = 16,
                        Children = { no, InColumn(1, yes) },
                    },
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

    Border Choice(Label text, Color background, Action chosen)
    {
        var button = new Border
        {
            HeightRequest = 72,
            StrokeThickness = 0,
            BackgroundColor = background,
            StrokeShape = new RoundRectangle { CornerRadius = 18 },
            Content = text,
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => { if (Settled) chosen(); };
        button.GestureRecognizers.Add(tap);
        return button;
    }

    static View InColumn(int column, View view)
    {
        Grid.SetColumn(view, column);
        return view;
    }

    /// <summary>Asks the tile's question: the PC's own when it gave one ("Leave Stand-up?").</summary>
    public void Open(TileState asking)
    {
        onYes = () => Confirmed?.Invoke(asking);
        noText.Text = "No";
        idle.Interval = CloseAfter;
        question.Text = asking.Definition.Prompt is { } prompt ? $"Send “{Shorten(prompt)}”?" : asking.Confirm ?? $"{asking.Label}?";
        yesText.Text = asking.Definition.Prompt is not null ? "Send"
            : asking.Confirm?.StartsWith("Leave", StringComparison.Ordinal) == true ? "Yes, leave" : "Yes";
        yes.BackgroundColor = Theme.Tint(asking.Accent);
        yesText.TextColor = Theme.Soft(asking.Accent);
        Show();
    }

    /// <summary>One of the Show's own questions: <paramref name="yes"/> runs <paramref name="chosen"/>, <paramref name="no"/> or a tap outside does nothing.</summary>
    public void Ask(string text, string yes, string no, Action chosen)
    {
        onYes = chosen;
        question.Text = text;
        yesText.Text = yes;
        noText.Text = no;
        idle.Interval = AskFor; // the person may still be walking over from the PC
        this.yes.BackgroundColor = Theme.Tint(Theme.Blue);
        yesText.TextColor = Theme.Soft(Theme.Blue);
        Show();
    }

    void Show()
    {
        openedAt = DateTime.UtcNow;
        IsVisible = true;
        idle.Stop();
        idle.Start();
    }

    /// <summary>A prompt as the question shows it: on one line, cut to 80 characters.</summary>
    static string Shorten(string prompt)
    {
        var line = string.Join(' ', prompt.Split((char[])['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return line.Length > 80 ? line[..79].TrimEnd() + "…" : line;
    }

    public void Close()
    {
        idle.Stop();
        onYes = null;
        IsVisible = false;
    }
}
