using EchoPanel.Core;
using EchoPanel.UI;

namespace EchoPanel.Panel;

public partial class MainPage : ContentPage
{
    public MainPage()
    {
        InitializeComponent();
        // The sample until the companion sends a layout.
        Panel.Pages = PageState.From(SampleLayout.Create(), SampleLayout.InitiallyOn);
    }
}
