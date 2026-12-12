using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Velopack;
using Velopack.Locators;

namespace EchoPanel.Companion.WinUI;

/// <summary>
/// The companion's own Main, in place of the one WinUI generates (DISABLE_XAML_GENERATED_MAIN): Velopack
/// must run first, because its installer, updater and uninstaller start this exe with their own arguments
/// and expect it to do its part and exit.
/// </summary>
public static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ => StopOtherCompanions())
            .Run();

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Microsoft.UI.Xaml.Application.Start(p =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
    }

    /// <summary>
    /// Uninstalling doesn't stop a running companion, which then keeps its folder from being removed:
    /// stop every companion running from this install (the debug one and any other copy are left alone).
    /// </summary>
    static void StopOtherCompanions()
    {
        if (!VelopackLocator.IsCurrentSet || VelopackLocator.Current.RootAppDir is not { Length: > 0 } root) return;
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        foreach (var process in Process.GetProcessesByName("EchoPanel.Companion"))
        {
            using (process)
            {
                try
                {
                    if (process.Id == Environment.ProcessId) continue;
                    if (process.MainModule?.FileName is not { } path || !path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) continue;
                    process.Kill();
                    process.WaitForExit(5000);
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        }
    }
}
