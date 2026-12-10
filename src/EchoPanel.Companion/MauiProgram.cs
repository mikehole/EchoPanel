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
#endif

#if DEBUG
		builder.Logging.AddDebug();
#endif

		return builder.Build();
	}
}
