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
}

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
        foreach (var shortcut in catalog.Shortcuts) readings[shortcut.Id] = Of(shortcut);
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

    public static PcReading Of(ShortcutDefinition shortcut) => shortcut.Problem() is not null
        ? new PcReading { Available = false, Text = "Not set up" }
        : new PcReading { Confirm = shortcut.Ask ? $"{shortcut.Name}?" : null };

    /// <summary>"5 min", "1 h 20 min", "3 h".</summary>
    public static string Duration(TimeSpan span)
    {
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes} min";
        var hours = (int)span.TotalHours;
        return span.Minutes == 0 || hours >= 3 ? $"{hours} h" : $"{hours} h {span.Minutes} min";
    }
}
