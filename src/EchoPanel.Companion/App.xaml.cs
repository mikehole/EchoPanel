using EchoPanel.Core.Link;

namespace EchoPanel.Companion;

public partial class App : Application
{
	public App()
	{
		InitializeComponent();
		EchoPanel.UI.Clock.Instance.Start(Dispatcher);
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		var host = CompanionHost.Instance;
		host.Start(Dispatcher);
		host.PairingRequested += (_, request) => AskToPair(request);

		var window = new Window(new AppShell()) { Title = "EchoPanel Companion", Width = 1240, Height = 860 };
		window.Destroying += (_, _) => host.Stop();
		return window;
	}

	/// <summary>Whichever screen is showing, a Show asking to pair brings the window up and asks.</summary>
	static async void AskToPair(PairingRequest request)
	{
#if WINDOWS
		Platforms.Windows.TrayIcon.ShowWindow();
#endif
		if (Shell.Current?.CurrentPage is not { } page)
		{
			request.Refuse();
			return;
		}
		var code = $"{request.Code[..3]} {request.Code[3..]}";
		var pair = await page.DisplayAlertAsync("Pair a Show",
			$"“{request.Name}” at {request.Address} is asking to pair with this PC.\n\n" +
			$"Pair only if it is showing {code}.",
			"Pair", "Don't pair");
		if (pair) request.Approve(); else request.Refuse();
	}
}
