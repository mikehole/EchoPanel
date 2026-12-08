using EchoPanel.UI;
using Microsoft.Maui.Controls.Shapes;

namespace EchoPanel.Companion;

/// <summary>What came of choosing an icon: nothing (cancelled), the default, or an icon.</summary>
public sealed record IconChosen(string? Icon);

/// <summary>
/// The icon chooser as a popup: a bordered card over the dimmed page, with a title, the chooser, and
/// Cancel (or a click outside the card). Opened over whichever page asks, so every page chooses
/// icons the same way.
/// </summary>
public sealed class IconPopup : ContentView
{
    readonly TaskCompletionSource<IconChosen?> chosen = new();

    IconPopup(string title, string? current, bool offerDefault)
    {
        var picker = new IconPicker { Span = 14, GridHeight = 400 };
        picker.Picked += (_, icon) => Close(new IconChosen(icon));

        var heading = new HorizontalStackLayout
        {
            Spacing = 12,
            Children =
            {
                new IconView { Icon = current, Size = 26, Color = Theme.Teal, VerticalOptions = LayoutOptions.Center, IsVisible = !string.IsNullOrWhiteSpace(current) },
                new Label { Text = title, FontFamily = "OpenSansSemibold", FontSize = 16, TextColor = Theme.Text, VerticalOptions = LayoutOptions.Center },
            },
        };
        var buttons = new HorizontalStackLayout { Spacing = 6, HorizontalOptions = LayoutOptions.End };
        if (offerDefault)
        {
            var useDefault = Button("Use the default");
            useDefault.Clicked += (_, _) => Close(new IconChosen(null));
            buttons.Add(useDefault);
        }
        var cancel = Button("Cancel");
        cancel.Clicked += (_, _) => Close(null);
        buttons.Add(cancel);

        var top = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        top.Add(heading, 0);
        top.Add(buttons, 1);

        var card = new Border
        {
            WidthRequest = 760,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Padding = new Thickness(20, 16, 20, 20),
            BackgroundColor = Color.FromArgb("#1A1E23"),
            Stroke = Color.FromArgb("#3A4552"),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            Shadow = new Shadow { Brush = Colors.Black, Opacity = 0.6f, Radius = 30, Offset = new Point(0, 8) },
            Content = new VerticalStackLayout { Spacing = 14, Children = { top, picker } },
        };
        // The card keeps its own clicks, so only a click on the dimmed page around it cancels.
        card.GestureRecognizers.Add(new TapGestureRecognizer());

        var backdrop = new TapGestureRecognizer();
        backdrop.Tapped += (_, _) => Close(null);
        GestureRecognizers.Add(backdrop);
        BackgroundColor = Color.FromArgb("#B30B0E11");
        Content = card;
    }

    static Button Button(string text) => new()
    {
        Text = text, FontSize = 13, Padding = new Thickness(12, 4), MinimumHeightRequest = 32, CornerRadius = 6,
        BackgroundColor = Color.FromArgb("#262D35"), TextColor = Theme.Text,
    };

    void Close(IconChosen? result)
    {
        if (Parent is Layout host) host.Remove(this);
        chosen.TrySetResult(result);
    }

    /// <summary>
    /// Opens the chooser over <paramref name="page"/> and waits: null when cancelled, otherwise the
    /// icon chosen, whose <see cref="IconChosen.Icon"/> is null for "Use the default" when that is offered.
    /// </summary>
    public static Task<IconChosen?> Choose(ContentPage page, string title, string? current, bool offerDefault = false)
    {
        if (page.Content is not Grid host)
        {
            var old = page.Content;
            host = new Grid();
            page.Content = host;
            if (old is not null) host.Add(old);
        }
        var popup = new IconPopup(title, current, offerDefault)
        {
            // Over the whole page: every row and column, and out over the page's padding.
            Margin = new Thickness(-host.Padding.Left, -host.Padding.Top, -host.Padding.Right, -host.Padding.Bottom),
        };
        Grid.SetRowSpan(popup, Math.Max(1, host.RowDefinitions.Count));
        Grid.SetColumnSpan(popup, Math.Max(1, host.ColumnDefinitions.Count));
        host.Add(popup);
        return popup.chosen.Task;
    }
}
