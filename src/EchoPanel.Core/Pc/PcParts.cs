namespace EchoPanel.Core.Pc;

/// <summary>
/// A part of the companion's PC a tile can show or work. Each is built in: its name, look and what a
/// tap does are fixed (<see cref="PcParts"/>), and it is only switched on or off.
/// </summary>
public enum PcPart
{
    PlayPause, Next, Previous, Volume, VolumeUp, VolumeDown,
    Lock, Sleep, Restart, ShutDown,
    Cpu, Memory, Activity, FocusedApp,
}

/// <summary>The branch of the tree a PC part is under.</summary>
public enum PcGroup { Media, Power, Status }

/// <summary>How one of the PC's built-in parts looks and behaves; the same on every Show.</summary>
/// <param name="Confirm">What the Show asks before doing it, or null when it just does it.</param>
public sealed record PcPartInfo(
    PcPart Part, string Id, string Name, string Icon, string Accent, PcGroup Group, TileKind Kind, string Description, string? Confirm = null)
{
    /// <summary>Tapping it does something on the PC: everything but the status readings.</summary>
    public bool Taps => Kind != TileKind.Sensor;
}

/// <summary>The PC's built-in parts, with ids of their own that nothing else can take ("pc.volume").</summary>
public static class PcParts
{
    public static readonly IReadOnlyList<PcPartInfo> All =
    [
        new(PcPart.PlayPause, "pc.playpause", "Play / pause", "play-pause", Accents.Teal, PcGroup.Media, TileKind.Toggle,
            "Lights up while something is playing on the PC, and shows the track. Tap to play or pause."),
        new(PcPart.Next, "pc.next", "Next track", "skip-next", Accents.Teal, PcGroup.Media, TileKind.Action,
            "Skips to the next track in whatever is playing."),
        new(PcPart.Previous, "pc.previous", "Previous track", "skip-previous", Accents.Teal, PcGroup.Media, TileKind.Action,
            "Goes back a track in whatever is playing."),
        new(PcPart.Volume, "pc.volume", "Volume", "volume-high", Accents.Blue, PcGroup.Media, TileKind.Toggle,
            "Shows the PC's volume, and lights up while its sound is on. Tap to mute or unmute."),
        new(PcPart.VolumeUp, "pc.volumeup", "Volume up", "volume-plus", Accents.Blue, PcGroup.Media, TileKind.Action,
            "Turns the PC up a step, and shows the volume."),
        new(PcPart.VolumeDown, "pc.volumedown", "Volume down", "volume-minus", Accents.Blue, PcGroup.Media, TileKind.Action,
            "Turns the PC down a step, and shows the volume."),

        new(PcPart.Lock, "pc.lock", "Lock PC", "lock", Accents.Violet, PcGroup.Power, TileKind.Action,
            "Locks the PC, as Win+L does."),
        new(PcPart.Sleep, "pc.sleep", "Sleep", "power-sleep", Accents.Violet, PcGroup.Power, TileKind.Action,
            "Puts the PC to sleep. The Show asks first, and shows the PC as offline until it wakes.", "Put the PC to sleep?"),
        new(PcPart.Restart, "pc.restart", "Restart", "restart", Accents.Coral, PcGroup.Power, TileKind.Action,
            "Restarts the PC straight away, without waiting for apps to save. The Show asks first.", "Restart the PC?"),
        new(PcPart.ShutDown, "pc.shutdown", "Shut down", "power", Accents.Coral, PcGroup.Power, TileKind.Action,
            "Shuts the PC down straight away, without waiting for apps to save. The Show asks first.", "Shut the PC down?"),

        new(PcPart.Cpu, "pc.cpu", "CPU", "cpu-64-bit", Accents.Amber, PcGroup.Status, TileKind.Sensor,
            "Shows how busy the PC's processor is. It only shows: tapping it does nothing."),
        new(PcPart.Memory, "pc.memory", "Memory", "memory", Accents.Amber, PcGroup.Status, TileKind.Sensor,
            "Shows how much of the PC's memory is in use. It only shows."),
        new(PcPart.Activity, "pc.activity", "PC activity", "monitor-account", Accents.Amber, PcGroup.Status, TileKind.Sensor,
            "Lights up while someone is using the PC; reads In use, Idle for how long, or Locked. It only shows."),
        new(PcPart.FocusedApp, "pc.app", "Focused app", "application-outline", Accents.Amber, PcGroup.Status, TileKind.Sensor,
            "Shows the app in front on the PC. It only shows."),
    ];

    public static PcPartInfo Of(PcPart part) => All.First(p => p.Part == part);
    public static string IdOf(PcPart part) => Of(part).Id;
    public static PcPartInfo? Find(string? id) => All.FirstOrDefault(p => p.Id == id);

    public static string GroupName(PcGroup group) => group switch
    {
        PcGroup.Media => "Media",
        PcGroup.Power => "Power",
        _ => "Status",
    };
}

/// <summary>What a shortcut does on the PC.</summary>
public enum ShortcutKind
{
    /// <summary>Opens <see cref="ShortcutDefinition.Target"/> as Windows would on a double-click: an app, file, folder or web address.</summary>
    Open,
    /// <summary>Runs the script at <see cref="ShortcutDefinition.Target"/>: PowerShell for .ps1, otherwise as Windows opens it.</summary>
    Script,
    /// <summary>Presses the keys in <see cref="ShortcutDefinition.Target"/>, such as "Win+Shift+S", in whatever app is in front.</summary>
    Keys,
}

/// <summary>Something of your own the Show can do on the PC: open something, run a script or press keys.</summary>
public sealed record ShortcutDefinition
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public ShortcutKind Does { get; init; } = ShortcutKind.Open;

    /// <summary>What to open, the script's path, or the keys; null until one is given. It stays on the PC.</summary>
    public string? Target { get; init; }

    /// <summary>The Show asks before doing it, as it does before leaving a meeting.</summary>
    public bool Ask { get; init; }

    public string Icon { get; init; } = "rocket-launch";
    public string Accent { get; init; } = Accents.Pink;

    /// <summary>Why it can't be done as it stands, or null. Whether a file exists is the PC's to say.</summary>
    public string? Problem()
    {
        if (string.IsNullOrWhiteSpace(Target))
            return Does switch
            {
                ShortcutKind.Open => "Say what to open.",
                ShortcutKind.Script => "Choose the script to run.",
                _ => "Say which keys to press.",
            };
        if (Does == ShortcutKind.Keys && KeyCombo.Parse(Target, out var problem) is null) return problem;
        return null;
    }
}
