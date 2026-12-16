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
    Cut, Copy, Paste, Undo, Redo, SelectAll,
    Screenshot, ShowDesktop, SwitchApp,
}

/// <summary>The branch of the tree a PC part is under.</summary>
public enum PcGroup { Media, Editing, Desktop, Power, Status }

/// <summary>How one of the PC's built-in parts looks and behaves; the same on every Show.</summary>
/// <param name="Confirm">What the Show asks before doing it, or null when it just does it.</param>
/// <param name="Keys">The keys a tap presses on the PC (<see cref="KeyCombo"/>), for a part that is a key press; null otherwise.</param>
public sealed record PcPartInfo(
    PcPart Part, string Id, string Name, string Icon, string Accent, PcGroup Group, TileKind Kind, string Description,
    string? Confirm = null, string? Keys = null)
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

        new(PcPart.Cut, "pc.cut", "Cut", "content-cut", Accents.Pink, PcGroup.Editing, TileKind.Action,
            "Cuts what is selected in the app in front on the PC, as Ctrl+X does.", Keys: "Ctrl+X"),
        new(PcPart.Copy, "pc.copy", "Copy", "content-copy", Accents.Pink, PcGroup.Editing, TileKind.Action,
            "Copies what is selected in the app in front on the PC, as Ctrl+C does.", Keys: "Ctrl+C"),
        new(PcPart.Paste, "pc.paste", "Paste", "content-paste", Accents.Pink, PcGroup.Editing, TileKind.Action,
            "Pastes into the app in front on the PC, as Ctrl+V does.", Keys: "Ctrl+V"),
        new(PcPart.Undo, "pc.undo", "Undo", "undo", Accents.Pink, PcGroup.Editing, TileKind.Action,
            "Undoes the last change in the app in front on the PC, as Ctrl+Z does.", Keys: "Ctrl+Z"),
        new(PcPart.Redo, "pc.redo", "Redo", "redo", Accents.Pink, PcGroup.Editing, TileKind.Action,
            "Redoes what was undone in the app in front on the PC, as Ctrl+Y does.", Keys: "Ctrl+Y"),
        new(PcPart.SelectAll, "pc.selectall", "Select all", "select-all", Accents.Pink, PcGroup.Editing, TileKind.Action,
            "Selects everything in the app in front on the PC, as Ctrl+A does.", Keys: "Ctrl+A"),

        new(PcPart.Screenshot, "pc.screenshot", "Screenshot", "monitor-screenshot", Accents.Blue, PcGroup.Desktop, TileKind.Action,
            "Opens Windows' snipping bar on the PC, as Win+Shift+S does: drag out the part of the screen you want, and it is copied.", Keys: "Win+Shift+S"),
        new(PcPart.ShowDesktop, "pc.desktop", "Show desktop", "monitor", Accents.Blue, PcGroup.Desktop, TileKind.Action,
            "Shows the desktop on the PC, as Win+D does; tap again to bring the windows back.", Keys: "Win+D"),
        new(PcPart.SwitchApp, "pc.switchapp", "Switch app", "swap-horizontal", Accents.Blue, PcGroup.Desktop, TileKind.Action,
            "Switches the PC to the app used before the one in front, as Alt+Tab does.", Keys: "Alt+Tab"),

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
        PcGroup.Editing => "Editing",
        PcGroup.Desktop => "Desktop",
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
    /// <summary>
    /// Moves the sound of the app named in <see cref="ShortcutDefinition.Target"/> (as Windows names its process,
    /// such as "Spotify") between <see cref="ShortcutDefinition.Output"/> and <see cref="ShortcutDefinition.OtherOutput"/>,
    /// as Windows' Volume mixer does for one app; everything else stays where it is.
    /// </summary>
    Sound,
    /// <summary>
    /// Types <see cref="ShortcutDefinition.Target"/> as written into whatever app is in front, then presses Enter
    /// if <see cref="ShortcutDefinition.PressEnter"/>.
    /// </summary>
    Type,
}

/// <summary>One of the PC's sound outputs: Windows' id for it, and its name as Windows shows it.</summary>
public sealed record SoundOutput(string Id, string Name)
{
    /// <summary>
    /// The name a tile shows. Windows names an output "kind (device)": "Speakers (Echo Show 5)",
    /// "Headphones (Realtek(R) Audio)", "U32J59x (NVIDIA High Definition Audio)". The kind says it best
    /// ("Headphones", or a monitor's name), except plain "Speakers", where the device does ("Echo Show 5").
    /// A name without brackets is shown as it is.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Short
    {
        get
        {
            var name = Name.Trim();
            if (!name.EndsWith(')')) return name;
            // The bracket that opens the last one: device names may hold brackets of their own, "Realtek(R) Audio".
            var depth = 0;
            for (var i = name.Length - 1; i > 0; i--)
            {
                if (name[i] == ')') depth++;
                else if (name[i] == '(' && --depth == 0)
                {
                    var kind = name[..i].Trim();
                    var device = name[(i + 1)..^1].Trim();
                    if (kind.Length == 0 || device.Length == 0) return name;
                    return kind.Equals("Speakers", StringComparison.OrdinalIgnoreCase) ? device : kind;
                }
            }
            return name;
        }
    }
}

/// <summary>Something of your own the Show can do on the PC: open something, run a script or press keys.</summary>
public sealed record ShortcutDefinition
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public ShortcutKind Does { get; init; } = ShortcutKind.Open;

    /// <summary>What to open, the script's path, the keys, or the text to type; null until one is given. It stays on the PC.</summary>
    public string? Target { get; init; }

    /// <summary>The Show asks before doing it, as it does before leaving a meeting.</summary>
    public bool Ask { get; init; }

    /// <summary>
    /// For <see cref="ShortcutKind.Open"/>: when the app is already open, its window is brought to the
    /// front instead of the app being started again.
    /// </summary>
    public bool SwitchTo { get; init; }

    /// <summary>
    /// For <see cref="ShortcutKind.Sound"/>: where a tap sends the app's sound, and where the next tap sends
    /// it back. Its tile lights up while the app plays through <see cref="Output"/>.
    /// </summary>
    public SoundOutput? Output { get; init; }
    public SoundOutput? OtherOutput { get; init; }

    /// <summary>For <see cref="ShortcutKind.Type"/>: Enter is pressed after the text, to send a message or start a new line.</summary>
    public bool PressEnter { get; init; }

    public string Icon { get; init; } = "rocket-launch";
    public string Accent { get; init; } = Accents.Pink;

    /// <summary>For <see cref="ShortcutKind.Sound"/>: the app's process name as Windows lists it, "Spotify" for "Spotify.exe".</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? App => Does != ShortcutKind.Sound || string.IsNullOrWhiteSpace(Target) ? null
        : Target.Trim().EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Target.Trim()[..^4] : Target.Trim();

    /// <summary>Why it can't be done as it stands, or null. Whether a file exists is the PC's to say.</summary>
    public string? Problem()
    {
        if (string.IsNullOrWhiteSpace(Target))
            return Does switch
            {
                ShortcutKind.Open => "Say what to open.",
                ShortcutKind.Script => "Choose the script to run.",
                ShortcutKind.Sound => "Say which app's sound to move.",
                ShortcutKind.Type => "Say what to type.",
                _ => "Say which keys to press.",
            };
        if (Does == ShortcutKind.Keys && KeyCombo.Parse(Target, out var problem) is null) return problem;
        if (Does == ShortcutKind.Sound)
        {
            if (Output is null || OtherOutput is null) return "Choose the two outputs to switch between.";
            if (Output.Id == OtherOutput.Id) return "Choose two different outputs.";
        }
        return null;
    }

    /// <summary>For <see cref="ShortcutKind.Sound"/>: where a tap sends the app's sound from <paramref name="current"/> (an output's id, or null for Windows' default).</summary>
    public SoundOutput? NextOutput(string? current) => current is not null && current == Output?.Id ? OtherOutput : Output;
}

/// <summary>
/// The apps Windows lists in Start, Store apps among them, as a shortcut opens them: through the shell's
/// Applications folder by the app's id (its AppUserModelID), exactly as Start does, arguments and all.
/// </summary>
public static class PcApps
{
    public const string Prefix = @"shell:AppsFolder\";

    /// <summary>What a shortcut opens for the app with <paramref name="appId"/>.</summary>
    public static string TargetOf(string appId) => Prefix + appId;

    /// <summary>The app id a shortcut's target opens, or null when it opens something else.</summary>
    public static string? IdOf(string? target) =>
        target is not null && target.Length > Prefix.Length && target.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
            ? target[Prefix.Length..]
            : null;
}
