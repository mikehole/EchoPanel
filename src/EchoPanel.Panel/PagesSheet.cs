using EchoPanel.UI;
using Microsoft.Maui.Controls.Shapes;

namespace EchoPanel.Panel;

/// <summary>
/// The layout's pages to choose from, opened by the Pages tile when it is a button: each page a
/// big button with its icon and title, the one being looked at lit, and the page dimmed behind. A
/// tap outside, or leaving it alone, closes it.
/// </summary>
public sealed class PagesSheet : ContentView
{
    static readonly TimeSpan CloseAfter = TimeSpan.FromSeconds(10);

    /// <summary>Touches this soon after opening belong to the tap that opened it, not to the sheet.</summary>
    static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(350);

    readonly Grid choices = new() { ColumnSpacing = 14, RowSpacing = 14 };
    readonly IDispatcherTimer idle;
    DateTime openedAt;
    bool Settled => DateTime.UtcNow - openedAt > Settle;

    /// <summary>A page was chosen, by its place in the layout.</summary>
    public event Action<int>? PageChosen;

    public PagesSheet()
    {
        IsVisible = false;
        idle = Dispatcher.CreateTimer();
        idle.IsRepeating = false;
        idle.Interval = CloseAfter;
        idle.Tick += (_, _) => Close();

        var card = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Theme.TileOff,
            StrokeShape = new RoundRectangle { CornerRadius = 28 },
            Padding = new Thickness(28, 24),
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Content = new VerticalStackLayout
            {
                Spacing = 20,
                Children =
                {
                    new Label { Text = "Pages", FontFamily = "OpenSansSemibold", FontSize = 22, TextColor = Theme.Text },
                    choices,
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

    /// <summary>Lists <paramref name="pages"/>, four to a row, lighting <paramref name="current"/> in <paramref name="accent"/>.</summary>
    public void Open(IReadOnlyList<PageState> pages, int current, Color accent)
    {
        choices.Children.Clear();
        choices.ColumnDefinitions.Clear();
        choices.RowDefinitions.Clear();
        var columns = Math.Min(4, Math.Max(1, pages.Count));
        for (var c = 0; c < columns; c++) choices.ColumnDefinitions.Add(new ColumnDefinition(150));
        for (var r = 0; r < (pages.Count + columns - 1) / columns; r++) choices.RowDefinitions.Add(new RowDefinition(110));
        for (var i = 0; i < pages.Count; i++)
        {
            var button = Choice(pages[i], i, i == current, accent);
            Grid.SetColumn(button, i % columns);
            Grid.SetRow(button, i / columns);
            choices.Children.Add(button);
        }
        openedAt = DateTime.UtcNow;
        IsVisible = true;
        idle.Stop();
        idle.Start();
    }

    Border Choice(PageState page, int index, bool current, Color accent)
    {
        var button = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = current ? Theme.Tint(accent) : Color.FromArgb("#262D35"),
            StrokeShape = new RoundRectangle { CornerRadius = 18 },
            Padding = new Thickness(10),
            Content = new VerticalStackLayout
            {
                Spacing = 6,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
                Children =
                {
                    new Label
                    {
                        Text = Mdi.Glyph(page.Icon), FontFamily = Mdi.FontFamily, FontSize = 36,
                        TextColor = current ? Theme.Soft(accent) : Theme.TextSecondary, HorizontalOptions = LayoutOptions.Center,
                    },
                    new Label
                    {
                        Text = page.Title, FontSize = 16, TextColor = Theme.Text, LineBreakMode = LineBreakMode.TailTruncation,
                        HorizontalOptions = LayoutOptions.Center,
                    },
                },
            },
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) =>
        {
            if (!Settled) return;
            Close();
            PageChosen?.Invoke(index);
        };
        button.GestureRecognizers.Add(tap);
        return button;
    }

    public void Close()
    {
        idle.Stop();
        IsVisible = false;
    }
}
