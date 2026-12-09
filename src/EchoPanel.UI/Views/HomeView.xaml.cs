using System.ComponentModel;
using Microsoft.Maui.Controls.Shapes;

namespace EchoPanel.UI.Views;

public partial class HomeView : ContentView
{
    PageState? page;

    public HomeView() => InitializeComponent();

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (page is not null) page.PropertyChanged -= OnPageChanged;
        page = BindingContext as PageState;
        if (page is not null) page.PropertyChanged += OnPageChanged;
        BuildPageButtons();
    }

    void OnPageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PageState.ShowsPageButtons)) BuildPageButtons();
    }

    /// <summary>
    /// One button per other page, in layout order, drawn with that page's icon. With more pages than
    /// fit, the last button opens the list of pages instead (on the panel; the designer has its own list).
    /// </summary>
    void BuildPageButtons()
    {
        PageButtons.Children.Clear();
        PageButtons.IsVisible = page is { ShowsPageButtons: true };
        if (page is not { ShowsPageButtons: true }) return;

        var targets = page.ButtonPages;
        var overflow = targets.Count > PageState.MaxPageButtons;
        foreach (var target in overflow ? targets.Take(PageState.MaxPageButtons - 1) : targets)
        {
            var (button, glyph) = Button(() => Panel()?.ShowPage(target.Definition.Id));
            // Bound to the page's own state, so a page renamed or given a new icon in the designer follows.
            // IconView, so a brand logo (si:) or an app's picture (app:) draws as it does on the page's tiles.
            glyph.SetBinding(IconView.IconProperty, new Binding(nameof(PageState.Icon), source: target));
            button.SetBinding(SemanticProperties.DescriptionProperty, new Binding(nameof(PageState.Title), source: target));
            button.SetBinding(ToolTipProperties.TextProperty, new Binding(nameof(PageState.Title), source: target));
            PageButtons.Children.Add(button);
        }
        if (overflow)
        {
            var (more, glyph) = Button(() =>
            {
                if (Panel() is { EditMode: false } panel) panel.OnPagesRequested(null);
            });
            glyph.Icon = "dots-horizontal";
            SemanticProperties.SetDescription(more, "More pages");
            ToolTipProperties.SetText(more, "More pages");
            PageButtons.Children.Add(more);
        }
    }

    (Border Button, IconView Glyph) Button(Action tapped)
    {
        var glyph = new IconView
        {
            Size = 24,
            Color = Theme.TextSecondary,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        var button = new Border
        {
            WidthRequest = 48,
            HeightRequest = 48,
            StrokeThickness = 0,
            BackgroundColor = Theme.TileOff,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            Content = glyph,
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) =>
        {
            tapped();
            await button.ScaleToAsync(0.9, 70, Easing.CubicOut);
            await button.ScaleToAsync(1, 160, Easing.SpringOut);
        };
        button.GestureRecognizers.Add(tap);
        return (button, glyph);
    }

    PanelView? Panel()
    {
        for (var parent = Parent; parent is not null; parent = parent.Parent)
            if (parent is PanelView panel) return panel;
        return null;
    }
}
