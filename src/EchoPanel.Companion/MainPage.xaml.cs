using EchoPanel.Core;
using EchoPanel.UI;

namespace EchoPanel.Companion;

public partial class MainPage : ContentPage
{
    public MainPage()
    {
        InitializeComponent();
        Preview.ReturnHomeAfter = null; // the designer stays on the page being worked on
        Preview.Pages = PageState.From(SampleLayout.Create(), SampleLayout.InitiallyOn);

#if WINDOWS
        Root.Children.Add(Platforms.Windows.TrayIcon.Create());
#endif
    }
}
