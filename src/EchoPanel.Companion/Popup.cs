using EchoPanel.UI;
using Microsoft.Maui.Controls.Shapes;

namespace EchoPanel.Companion;

/// <summary>
/// A popup over a page: a bordered card on the dimmed page, with a title, its own content, buttons at
/// the top right, and Cancel (or a click outside the card). The icon and app choosers are both one.
/// </summary>
public abstract class Popup<T> : ContentView
{
    readonly TaskCompletionSource<T?> result = new();
    readonly HorizontalStackLayout buttons = new() { Spacing = 6, HorizontalOptions = LayoutOptions.End };

    protected Popup(string title, string? icon, View content)
    {
        var heading = new HorizontalStackLayout
        {
            Spacing = 12,
            Children =
            {
                new IconView { Icon = icon, Size = 26, Color = Theme.Teal, VerticalOptions = LayoutOptions.Center, IsVisible = !string.IsNullOrWhiteSpace(icon) },
                new Label { Text = title, FontFamily = "OpenSansSemibold", FontSize = 16, TextColor = Theme.Text, VerticalOptions = LayoutOptions.Center },
            },
        };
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
            Content = new VerticalStackLayout { Spacing = 14, Children = { top, content } },
        };
        // The card keeps its own clicks, so only a click on the dimmed page around it cancels.
        card.GestureRecognizers.Add(new TapGestureRecognizer());

        var backdrop = new TapGestureRecognizer();
        backdrop.Tapped += (_, _) => Close(default);
        GestureRecognizers.Add(backdrop);
        BackgroundColor = Color.FromArgb("#B30B0E11");
        Content = card;
    }

    /// <summary>A button at the top right, before Cancel.</summary>
    protected Button AddButton(string text, Action clicked)
    {
        var button = Button(text);
        button.Clicked += (_, _) => clicked();
        buttons.Add(button);
        return button;
    }

    static Button Button(string text) => new()
    {
        Text = text, FontSize = 13, Padding = new Thickness(12, 4), MinimumHeightRequest = 32, CornerRadius = 6,
        BackgroundColor = Color.FromArgb("#262D35"), TextColor = Theme.Text,
    };

    protected void Close(T? chosen)
    {
        if (Parent is Layout host) host.Remove(this);
        result.TrySetResult(chosen);
    }

    /// <summary>Opens the popup over <paramref name="page"/> and waits for what was chosen: the default when cancelled.</summary>
    protected Task<T?> Open(ContentPage page)
    {
        AddButton("Cancel", () => Close(default));
        if (page.Content is not Grid host)
        {
            var old = page.Content;
            host = new Grid();
            page.Content = host;
            if (old is not null) host.Add(old);
        }
        // Over the whole page: every row and column, and out over the page's padding.
        Margin = new Thickness(-host.Padding.Left, -host.Padding.Top, -host.Padding.Right, -host.Padding.Bottom);
        Grid.SetRowSpan(this, Math.Max(1, host.RowDefinitions.Count));
        Grid.SetColumnSpan(this, Math.Max(1, host.ColumnDefinitions.Count));
        host.Add(this);
        return result.Task;
    }
}
