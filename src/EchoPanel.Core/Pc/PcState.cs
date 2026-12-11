using EchoPanel.Core.Link;

namespace EchoPanel.Core.Pc;

/// <summary>What the PC is doing, as the companion reads it. A value is null when it couldn't be read.</summary>
public sealed record PcState
{
    public static readonly PcState Unknown = new();

    /// <summary>The volume, 0 to 100.</summary>
    public int? Volume { get; init; }
    public bool? Muted { get; init; }

    /// <summary>Something is playing; false when paused or stopped, null when nothing that plays is open.</summary>
    public bool? Playing { get; init; }

    /// <summary>What is playing or paused, as "Title · Artist".</summary>
    public string? Track { get; init; }

    /// <summary>How busy the processor is, and how much memory is in use, as percentages.</summary>
    public int? Cpu { get; init; }
    public int? Memory { get; init; }

    public bool? Locked { get; init; }

    /// <summary>How long since anyone touched the keyboard or mouse.</summary>
    public TimeSpan? Idle { get; init; }

    /// <summary>The app in front.</summary>
    public string? App { get; init; }

    /// <summary>The ids of the sound outputs Windows can play through now: plugged in, or connected over Bluetooth.</summary>
    public IReadOnlyList<string> Outputs { get; init; } = [];

    /// <summary>The output apps play through when they have none of their own.</summary>
    public string? DefaultOutput { get; init; }

    /// <summary>Where each app a sound shortcut moves is playing, for the apps the companion was asked about.</summary>
    public IReadOnlyList<AppSound> Sounds { get; init; } = [];

    // A record compares lists by reference; these two are compared by what they hold, so a reading that
    // hasn't changed doesn't count as a change.
    public bool Equals(PcState? other) =>
        other is not null && Volume == other.Volume && Muted == other.Muted && Playing == other.Playing && Track == other.Track
        && Cpu == other.Cpu && Memory == other.Memory && Locked == other.Locked && Idle == other.Idle && App == other.App
        && DefaultOutput == other.DefaultOutput && Outputs.SequenceEqual(other.Outputs) && Sounds.SequenceEqual(other.Sounds);

    public override int GetHashCode() => HashCode.Combine(Volume, Muted, Playing, Track, Cpu, Memory, Locked, HashCode.Combine(Idle, App, DefaultOutput, Outputs.Count, Sounds.Count));
}

/// <summary>An app whose sound a shortcut moves: whether it is running, and the output it plays through (null for Windows' default).</summary>
public sealed record AppSound(string App, bool Running, string? Output);

/// <summary>How each PC part that is switched on, and each shortcut, should look on the Show, given what the PC is doing.</summary>
public static class PcReadings
{
    /// <summary>How long with no keyboard or mouse before the PC reads as idle.</summary>
    public static readonly TimeSpan IdleAfter = TimeSpan.FromMinutes(2);

    /// <summary>By id, as tiles name them in <see cref="TileDefinition.Uses"/>.</summary>
    public static Dictionary<string, PcReading> For(TileCatalog catalog, PcState pc)
    {
        var readings = new Dictionary<string, PcReading>(StringComparer.Ordinal);
        foreach (var part in catalog.Pc) readings[PcParts.IdOf(part)] = Of(part, pc);
        foreach (var shortcut in catalog.Shortcuts) readings[shortcut.Id] = Of(shortcut, pc);
        return readings;
    }

    public static PcReading Of(PcPart part, PcState pc)
    {
        var volume = pc.Muted == true ? "Muted" : pc.Volume is { } v ? $"{v}%" : null;
        return part switch
        {
            PcPart.PlayPause => new PcReading { On = pc.Playing == true, Text = pc.Track ?? (pc.Playing is null ? "Nothing playing" : pc.Playing.Value ? "Playing" : "Paused") },
            PcPart.Volume => pc.Volume is null && pc.Muted is null
                ? new PcReading { Text = "Can't tell" }
                : new PcReading { On = pc.Muted != true, Text = volume },
            PcPart.VolumeUp or PcPart.VolumeDown => new PcReading { Text = volume },
            PcPart.Cpu => new PcReading { Text = pc.Cpu is { } cpu ? $"{cpu}%" : "Can't tell" },
            PcPart.Memory => new PcReading { Text = pc.Memory is { } memory ? $"{memory}% in use" : "Can't tell" },
            PcPart.Activity => pc.Locked == true ? new PcReading { Text = "Locked" }
                : pc.Idle is { } idle && idle >= IdleAfter ? new PcReading { Text = $"Idle {Duration(idle)}" }
                : pc.Idle is null ? new PcReading { Text = "Can't tell" }
                : new PcReading { On = true, Text = "In use" },
            PcPart.FocusedApp => new PcReading { Text = pc.Locked == true ? "Locked" : pc.App ?? "Nothing in front" },
            _ => new PcReading { Confirm = PcParts.Of(part).Confirm },
        };
    }

    public static PcReading Of(ShortcutDefinition shortcut, PcState pc)
    {
        if (shortcut.Problem() is not null) return new PcReading { Available = false, Text = "Not set up" };
        var confirm = shortcut.Ask ? $"{shortcut.Name}?" : null;
        if (shortcut.Does != ShortcutKind.Sound) return new PcReading { Confirm = confirm };

        // Lit while the app plays through the first output; the text says where it plays.
        var sound = pc.Sounds.FirstOrDefault(s => string.Equals(s.App, shortcut.App, StringComparison.OrdinalIgnoreCase));
        if (sound is null) return new PcReading { Text = "Can't tell", Confirm = confirm };
        if (!sound.Running) return new PcReading { Available = false, Text = $"{shortcut.App} isn't open" };
        var playing = PlayingOn(sound.Output, pc);
        var here = playing == shortcut.Output!.Id;
        // A tap can't send it to an output that isn't there, such as a Bluetooth speaker that isn't connected.
        if (shortcut.NextOutput(playing) is { } next && pc.Outputs.Count > 0 && !pc.Outputs.Contains(next.Id))
            return new PcReading { On = here, Available = false, Text = $"{next.Short} not connected" };
        var where = here ? shortcut.Output.Short : playing == shortcut.OtherOutput!.Id ? shortcut.OtherOutput.Short : "Another output";
        return new PcReading { On = here, Text = where, Confirm = confirm };
    }

    /// <summary>The output an app really plays through: its own (<paramref name="own"/>) while that is there, otherwise Windows' default.</summary>
    public static string? PlayingOn(string? own, PcState pc) =>
        own is not null && (pc.Outputs.Count == 0 || pc.Outputs.Contains(own)) ? own : pc.DefaultOutput;

    /// <summary>"5 min", "1 h 20 min", "3 h".</summary>
    public static string Duration(TimeSpan span)
    {
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes} min";
        var hours = (int)span.TotalHours;
        return span.Minutes == 0 || hours >= 3 ? $"{hours} h" : $"{hours} h {span.Minutes} min";
    }
}
