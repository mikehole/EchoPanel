using EchoPanel.Core;

namespace EchoPanel.UI.Views;

public partial class GridPageView : ContentView
{
    public GridPageView()
    {
        InitializeComponent();
        HomeIcon.Text = Mdi.Glyph(PageJumps.HomeIcon);
        BackIcon.Text = Mdi.Glyph("chevron-left");
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        HomeButton.IsVisible = BindingContext is PageState { IsFirst: false };
    }

    PanelView? Panel()
    {
        for (var parent = Parent; parent is not null; parent = parent.Parent)
            if (parent is PanelView panel) return panel;
        return null;
    }

    async void OnHome(object? sender, TappedEventArgs e)
    {
        Panel()?.ShowPage(0, animate: true);
        await Press(HomeIcon);
    }

    async void OnBack(object? sender, TappedEventArgs e)
    {
        Panel()?.GoBack();
        await Press(BackIcon);
    }

    static async Task Press(VisualElement element)
    {
        await element.ScaleToAsync(0.9, 70, Easing.CubicOut);
        await element.ScaleToAsync(1, 160, Easing.SpringOut);
    }
}
