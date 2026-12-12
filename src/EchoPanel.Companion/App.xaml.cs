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
		CompanionFiles.RemoveLegacyInstall();
		host.Start(Dispatcher);
		host.PairingRequested += (_, request) => AskToPair(request);

		var window = new Window(new AppShell())
		{
			Title = CompanionFiles.Title,
			Width = WindowWidth, Height = WindowHeight,
			MinimumWidth = WindowWidth, MaximumWidth = WindowWidth,
			MinimumHeight = WindowHeight, MaximumHeight = WindowHeight,
		};
		Centre(window);
		window.HandlerChanged += (_, _) => FixSize(window);
		window.Destroying += (_, _) => host.Stop();
		return window;
	}

	/// <summary>
	/// The window's one size, in device-independent pixels: room for the layout designer's pages, preview
	/// and tiles side by side, and small enough for a 1920 × 1080 screen with its taskbar. Every page is
	/// laid out for this size, so it is never resized or maximised.
	/// </summary>
	const double WindowWidth = 1600, WindowHeight = 900;

	/// <summary>Opens in the middle of the main screen.</summary>
	static void Centre(Window window)
	{
		var display = DeviceDisplay.Current.MainDisplayInfo;
		if (display.Density <= 0) return;
		window.X = Math.Max(0, (display.Width / display.Density - WindowWidth) / 2);
		window.Y = Math.Max(0, (display.Height / display.Density - WindowHeight) / 2);
	}

	/// <summary>No maximise button and no resizing edges: the minimum and maximum size alone leave both showing.</summary>
	static void FixSize(Window window)
	{
#if WINDOWS
		if (window.Handler?.PlatformView is Microsoft.UI.Xaml.Window { AppWindow.Presenter: Microsoft.UI.Windowing.OverlappedPresenter presenter })
		{
			presenter.IsMaximizable = false;
			presenter.IsResizable = false;
		}
#endif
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
