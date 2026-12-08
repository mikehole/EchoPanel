using Microsoft.Extensions.DependencyInjection;

namespace EchoPanel;

public partial class App : Application
{
	public App()
	{
		InitializeComponent();
		Clock.Instance.Start(Dispatcher);
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		return new Window(new AppShell());
	}
}