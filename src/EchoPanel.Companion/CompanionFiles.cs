using System.Reflection;
using EchoPanel.Core.Link;
using EchoPanel.Core.Updates;

namespace EchoPanel.Companion;

/// <summary>
/// Where this companion keeps its files, the port it serves the Shows on, and the name it goes by.
/// A debug build is a second companion beside the installed (Release) one, so working on the
/// companion never touches the Shows on the wall: its own folder (<c>%LOCALAPPDATA%\EchoPanel.Debug</c>),
/// so its own identity, certificate, pairings and Home Assistant sign-in; its own port
/// (<see cref="PanelLink.DebugPort"/>); and "(debug)" after its name.
/// </summary>
public static class CompanionFiles
{
#if DEBUG
    public const bool IsDebug = true;
    public const int Port = PanelLink.DebugPort;
    const string FolderName = "EchoPanel.Debug";
#else
    public const bool IsDebug = false;
    public const int Port = PanelLink.Port;
    const string FolderName = "EchoPanel";
#endif

    static readonly string LocalData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static string Folder { get; } = Path.Combine(LocalData, FolderName);

    public static string File(string name) => Path.Combine(Folder, name);

    public static string Name { get; } = IsDebug ? $"{Environment.MachineName} (debug)" : Environment.MachineName;

    /// <summary>
    /// What the window, the tray icon and its menu call this companion: the build's <c>CompanionTitle</c>
    /// property, "EchoPanel Companion (debug)" in a debug build unless the build names it otherwise.
    /// </summary>
    public static string Title { get; } =
        typeof(CompanionFiles).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "CompanionTitle")?.Value is { Length: > 0 } title
            ? title
            : "EchoPanel Companion";

    /// <summary>
    /// This build's release version, <c>1.0.&lt;build&gt;</c> (set by Directory.Build.props from the commit
    /// count), shared with the Show app's versionCode.
    /// </summary>
    public static ReleaseVersion Version { get; } =
        ReleaseVersion.TryParse(typeof(CompanionFiles).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion, out var v) ? v : new(1);

    /// <summary>
    /// Whether this companion was installed by its Setup (Velopack), and so can update itself. Never for
    /// a debug build, whatever folder it runs from.
    /// </summary>
    public static bool IsVelopackInstalled { get; } = !IsDebug &&
        Velopack.Locators.VelopackLocator.IsCurrentSet &&
        Velopack.Locators.VelopackLocator.Current.CurrentlyInstalledVersion is not null;

    /// <summary>
    /// Once the companion runs from its Setup's install, removes the copy install-companion.ps1 used to
    /// make in <c>%LOCALAPPDATA%\Programs\EchoPanel Companion</c> and its Start menu shortcut. The data
    /// folder is separate and untouched.
    /// </summary>
    public static void RemoveLegacyInstall()
    {
        if (!IsVelopackInstalled) return;
        try
        {
            LegacyInstall.Remove(
                Path.Combine(LocalData, "Programs", "EchoPanel Companion"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "EchoPanel Companion.lnk"),
                AppContext.BaseDirectory);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Still running from there, or a file is open: try again next start.
        }
    }

    /// <summary>
    /// A debug companion's first start takes the installed one's layouts, tiles and pictures, so it has
    /// something to show. Nothing else: not its identity or certificate (it is another companion), and
    /// not its Home Assistant or EchoMuse files, because a companion deletes the Home Assistant tokens of
    /// every Show it doesn't know, and this one knows none of the installed one's Shows.
    /// </summary>
    public static void SeedFromInstalled()
    {
        if (!IsDebug || Directory.Exists(Folder)) return;
        var installed = Path.Combine(LocalData, "EchoPanel");
        Directory.CreateDirectory(Folder);
        if (!Directory.Exists(installed)) return;

        foreach (var name in new[] { "layouts.json", "layout.json", "tiles.json" })
        {
            var from = Path.Combine(installed, name);
            if (System.IO.File.Exists(from)) System.IO.File.Copy(from, File(name));
        }
        var pictures = Path.Combine(installed, "pictures");
        if (Directory.Exists(pictures))
        {
            Directory.CreateDirectory(File("pictures"));
            foreach (var picture in Directory.EnumerateFiles(pictures))
                System.IO.File.Copy(picture, Path.Combine(File("pictures"), Path.GetFileName(picture)));
        }
    }
}
