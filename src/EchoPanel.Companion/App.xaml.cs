namespace EchoPanel.Companion;

public partial class App : Application
{
	public App()
	{
		InitializeComponent();
		EchoPanel.UI.Clock.Instance.Start(Dispatcher);
	}

	protected override Window CreateWindow(IActivationState? activationState)
		=> new(new AppShell()) { Title = "EchoPanel Companion", Width = 900, Height = 560 };
}
