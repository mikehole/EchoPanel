using EchoPanel.UI;
using Microsoft.Extensions.Logging;

namespace EchoPanel.Companion;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		// Before anything opens a file: a debug build starts from the installed companion's layouts.
		CompanionFiles.SeedFromInstalled();

		var builder = MauiApp.CreateBuilder();
		builder
			.UseMauiApp<App>()
			.UseEchoPanelUI();

#if WINDOWS
		H.NotifyIcon.MauiAppBuilderExtensions.UseNotifyIcon(builder);
		// Windows' dropdown keeps a minimum height and padding of its own, and stood taller than a
		// button beside it whatever height it was given; without them it is the height its page sets.
		Microsoft.Maui.Handlers.PickerHandler.Mapper.AppendToMapping("FitsItsHeight", (handler, _) =>
		{
			handler.PlatformView.MinHeight = 0;
			handler.PlatformView.Padding = new Microsoft.UI.Xaml.Thickness(12, 0, 0, 0);
			handler.PlatformView.VerticalContentAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center;
		});
#endif

#if DEBUG
		builder.Logging.AddDebug();
#endif

		return builder.Build();
	}
}
