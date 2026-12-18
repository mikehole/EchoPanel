using System.ComponentModel;
using Microsoft.Maui.Controls.Shapes;

namespace EchoPanel.UI.Views;

public partial class HomeView : ContentView
{
    PageState? page;
    PanelView? panel;
    readonly List<Border> tabButtons = [];

    public HomeView()
    {
        InitializeComponent();
        // Whether it is in the designer is known only once it is in a panel.
        Loaded += (_, _) =>
        {
            panel = Panel();
            ShowGrids();
        };
    }

    void OnStatusTapped(object? sender, TappedEventArgs e) => PanelName.Instance.Tap();

    void OnMuteTapped(object? sender, TappedEventArgs e) => MicMute.Instance.Tap();

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (page is not null) page.PropertyChanged -= OnPageChanged;
        page = BindingContext as PageState;
        if (page is not null) page.PropertyChanged += OnPageChanged;
        BuildRail();
        ShowGrids();
    }

    void OnPageChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PageState.ShowsRail) or nameof(PageState.ShowsPageButtons):
                BuildRail();
                break;
            case nameof(PageState.CurrentTab):
                LightTab();
                ShowTab();
                break;
        }
    }

    /// <summary>
    /// The tabs slide up and down on the Show itself. In the designer, and in the companion's pictures of
    /// a layout, there is nothing to swipe and a carousel on Windows can't be trusted to stop where it is
    /// sent, so one grid shows whichever tab is in view, and is what a tile is dropped on.
    /// </summary>
    bool Sliding => page is { HasTabs: true } && panel is { EditMode: false } && DeviceInfo.Platform == DevicePlatform.Android;

    void ShowGrids()
    {
        if (page is null) return;
        var sliding = Sliding;
        Slides.IsVisible = sliding;
        Single.IsVisible = !sliding;
        if (sliding)
        {
            if (!ReferenceEquals(Slides.ItemsSource, page.Tabs)) Slides.ItemsSource = page.Tabs;
            Slides.ScrollTo(page.CurrentTab, position: ScrollToPosition.Center, animate: false);
        }
        else ShowTab();
    }

    /// <summary>Brings the tab in view (<see cref="PageState.CurrentTab"/>) to the grid.</summary>
    void ShowTab()
    {
        if (page is null) return;
        if (Slides.IsVisible)
        {
            if (Slides.Position != page.CurrentTab)
                Slides.ScrollTo(page.CurrentTab, position: ScrollToPosition.Center, animate: true);
            return;
        }
        // Bound, so the designer's edits to the tab's tiles show as they are made.
        var shown = page.HasTabs ? page.Tabs[page.CurrentTab] : page;
        Single.SetBinding(TileGrid.TilesProperty, new Binding(nameof(PageState.Tiles), source: shown));
    }

    /// <summary>A swipe up or down on the Show settled on a tab.</summary>
    void OnTabPositionChanged(object? sender, PositionChangedEventArgs e)
    {
        if (page is { HasTabs: true } && Slides.IsVisible) page.CurrentTab = e.CurrentPosition;
    }

    /// <summary>
    /// The rail beside the clock: a button for each tab, in order, the one in view lit; then, below a
    /// short line, one for each other page, when the page has them on. With more than fit
    /// (<see cref="PageState.MaxRailButtons"/>), the last place opens the list of pages instead (on the
    /// panel; the designer has its own list).
    /// </summary>
    void BuildRail()
    {
        Rail.Children.Clear();
        tabButtons.Clear();
        Rail.IsVisible = page is { ShowsRail: true };
        if (page is not { ShowsRail: true } home) return;

        var tabs = home.HasTabs ? home.Tabs : [];
        var pages = home.ShowsPageButtons ? home.ButtonPages : [];
        var overflow = tabs.Count + pages.Count > PageState.MaxRailButtons;
        var room = overflow ? PageState.MaxRailButtons - 1 : PageState.MaxRailButtons;
        var tabsShown = Math.Min(tabs.Count, room);
        var pagesShown = Math.Min(pages.Count, room - tabsShown);

        for (var i = 0; i < tabsShown; i++)
        {
            var index = i;
            var button = Button(tabs[i], () => home.CurrentTab = index);
            tabButtons.Add(button);
            Rail.Children.Add(button);
        }
        if (tabsShown > 0 && (pagesShown > 0 || overflow))
            Rail.Children.Add(new BoxView
            {
                WidthRequest = 22,
                HeightRequest = 2,
                CornerRadius = 1,
                Color = Theme.DotOff,
                HorizontalOptions = LayoutOptions.Center,
                Margin = new Thickness(0, 2),
            });
        foreach (var target in pages.Take(pagesShown))
            Rail.Children.Add(Button(target, () => Panel()?.ShowPage(target.Definition.Id)));
        if (overflow)
        {
            var more = Button(null, () =>
            {
                if (Panel() is { EditMode: false } shown) shown.OnPagesRequested(null);
            });
            SemanticProperties.SetDescription(more, "More pages");
            ToolTipProperties.SetText(more, "More pages");
            Rail.Children.Add(more);
        }
        LightTab();
    }

    /// <summary>The tab in view's button lit in teal, the rest drawn as the page buttons are.</summary>
    void LightTab()
    {
        for (var i = 0; i < tabButtons.Count; i++)
        {
            var lit = page?.CurrentTab == i;
            tabButtons[i].BackgroundColor = lit ? Theme.GlassTint(Theme.Teal, 0.32f) : Theme.Glass;
            if (tabButtons[i].Content is IconView glyph) glyph.Color = lit ? Theme.Teal : Theme.TextSecondary;
        }
    }

    /// <summary>A rail button for <paramref name="target"/>, drawn with its icon; "more" when null.</summary>
    Border Button(PageState? target, Action tapped)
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
            StrokeThickness = 1,
            Stroke = Theme.GlassEdge,
            BackgroundColor = Theme.Glass,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            Content = glyph,
        };
        if (target is null) glyph.Icon = "dots-horizontal";
        else
        {
            // Bound to the page's own state, so a page renamed or given a new icon in the designer follows.
            // IconView, so a brand logo (si:) or an app's picture (app:) draws as it does on the page's tiles.
            glyph.SetBinding(IconView.IconProperty, new Binding(nameof(PageState.Icon), source: target));
            button.SetBinding(SemanticProperties.DescriptionProperty, new Binding(nameof(PageState.Title), source: target));
            button.SetBinding(ToolTipProperties.TextProperty, new Binding(nameof(PageState.Title), source: target));
        }
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) =>
        {
            tapped();
            await button.ScaleToAsync(0.9, 70, Easing.CubicOut);
            await button.ScaleToAsync(1, 160, Easing.SpringOut);
        };
        button.GestureRecognizers.Add(tap);
        return button;
    }

    PanelView? Panel()
    {
        for (var parent = Parent; parent is not null; parent = parent.Parent)
            if (parent is PanelView found) return found;
        return null;
    }
}
