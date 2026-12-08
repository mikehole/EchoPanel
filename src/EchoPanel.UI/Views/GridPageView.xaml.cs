using EchoPanel.Core;

namespace EchoPanel.UI.Views;

public partial class GridPageView : ContentView
{
    public GridPageView()
    {
        InitializeComponent();
        HomeIcon.Text = Mdi.Glyph(PageJumps.HomeIcon);
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        HomeButton.IsVisible = BindingContext is PageState { IsFirst: false };
    }

    async void OnHome(object? sender, TappedEventArgs e)
    {
        for (var parent = Parent; parent is not null; parent = parent.Parent)
            if (parent is PanelView panel)
            {
                panel.ShowPage(0, animate: true);
                break;
            }
        await HomeButton.ScaleToAsync(0.9, 70, Easing.CubicOut);
        await HomeButton.ScaleToAsync(1, 160, Easing.SpringOut);
    }
}
