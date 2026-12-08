using Microsoft.Extensions.DependencyInjection;

namespace EchoPanel.Panel;

public partial class App : Application
{
	public App()
	{
		InitializeComponent();
		EchoPanel.UI.Clock.Instance.Start(Dispatcher);
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		return new Window(new AppShell());
	}
}