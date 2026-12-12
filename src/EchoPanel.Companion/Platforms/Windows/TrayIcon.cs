using H.NotifyIcon;

namespace EchoPanel.Companion.Platforms.Windows;

/// <summary>
/// The tray icon: a left click shows or hides the window, the right-click menu has the same and
/// Quit. H.NotifyIcon's TaskbarIcon has to sit in the page's visual tree, so the first page (Home) adds it.
/// </summary>
public static class TrayIcon
{
    static bool windowVisible = true;
    static TaskbarIcon? current;
    static (string Title, string Message)? pending;

    public static TaskbarIcon Create()
    {
        var showHide = new Command(ShowHide);
        var quit = new Command(() => Application.Current?.Quit());

        var menu = new MenuFlyout
        {
            new MenuFlyoutItem { Text = $"Show or hide {CompanionFiles.Title}", Command = showHide },
            new MenuFlyoutSeparator(),
            new MenuFlyoutItem { Text = $"Quit {CompanionFiles.Title}", Command = quit },
        };

        var icon = new TaskbarIcon
        {
            IconSource = "tray.ico",
            ToolTipText = CompanionFiles.Title,
            LeftClickCommand = showHide,
            NoLeftClickDelay = true,
            // It is a view in the page's grid; at full size it would sit over whatever shares its
            // cell and swallow the clicks meant for it.
            WidthRequest = 0,
            HeightRequest = 0,
            InputTransparent = true,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Start,
        };
        FlyoutBase.SetContextFlyout(icon, menu);
        current = icon;
        // A notification asked for before the icon is in the tray waits for it.
        icon.Loaded += (_, _) => icon.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(1), ShowPending);
        return icon;
    }

    /// <summary>
    /// A Windows notification from the tray icon, shown once the icon is in the tray: a check that finishes
    /// at start-up can ask before it is, and showing one then throws.
    /// </summary>
    public static void Notify(string title, string message)
    {
        pending = (title, message);
        ShowPending();
    }

    static void ShowPending()
    {
        if (pending is not { } notification || current is not { IsCreated: true } icon) return;
        pending = null;
        try
        {
            icon.ShowNotification(notification.Title, notification.Message);
        }
        catch (Exception e)
        {
            // A notification is a nicety; the Home page says the same.
            System.Diagnostics.Debug.WriteLine($"Tray notification failed: {e}");
        }
    }

    /// <summary>Brings the window up if it is hidden, for something that needs the person at the PC.</summary>
    public static void ShowWindow()
    {
        if (windowVisible) return;
        Application.Current?.Windows.FirstOrDefault()?.Show();
        windowVisible = true;
    }

    static void ShowHide()
    {
        var window = Application.Current?.Windows.FirstOrDefault();
        if (window is null) return;
        if (windowVisible) window.Hide(); else window.Show();
        windowVisible = !windowVisible;
    }
}
