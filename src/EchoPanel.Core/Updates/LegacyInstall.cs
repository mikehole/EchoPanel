namespace EchoPanel.Core.Updates;

/// <summary>
/// The companion as install-companion.ps1 used to install it: copied into
/// <c>%LOCALAPPDATA%\Programs\EchoPanel Companion</c>, with a Start menu shortcut of its own. Once the
/// companion runs from its installer's folder, the old copy and shortcut are only clutter (and a second
/// "EchoPanel Companion" in Start). Its data folder, <c>%LOCALAPPDATA%\EchoPanel</c>, is another folder
/// and is never touched here.
/// </summary>
public static class LegacyInstall
{
    /// <summary>
    /// Deletes <paramref name="programFolder"/> and <paramref name="shortcutPath"/> if they exist, unless
    /// this companion is running from inside that folder. Returns whether it removed anything.
    /// </summary>
    public static bool Remove(string programFolder, string shortcutPath, string runningFrom)
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(programFolder));
        var running = Path.GetFullPath(runningFrom);
        if (running.Equals(folder, StringComparison.OrdinalIgnoreCase) ||
            running.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return false;

        var removed = false;
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
            removed = true;
        }
        if (File.Exists(shortcutPath))
        {
            File.Delete(shortcutPath);
            removed = true;
        }
        return removed;
    }
}
