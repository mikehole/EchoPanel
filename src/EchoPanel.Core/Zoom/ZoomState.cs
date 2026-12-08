using EchoPanel.Core.Link;

namespace EchoPanel.Core.Zoom;

/// <summary>
/// What the Zoom app on the PC is doing, as read from its meeting window. A value is null when it
/// couldn't be read; outside a meeting only <see cref="Running"/> means anything.
/// </summary>
public sealed record ZoomState
{
    public static readonly ZoomState NotRunning = new();

    public bool Running { get; init; }
    public bool InMeeting { get; init; }
    public bool? Muted { get; init; }
    public bool? VideoOn { get; init; }
    public bool? HandRaised { get; init; }
    public bool? Sharing { get; init; }

    /// <summary>The name of the meeting that joined it, when one of the catalog's did, so the Show can ask "Leave Stand-up?".</summary>
    public string? Meeting { get; init; }
}

/// <summary>How each Zoom part that is switched on, and each meeting, should look on the Show, given what Zoom is doing.</summary>
public static class ZoomReadings
{
    public const string NoMeeting = "No meeting";

    /// <summary>By id, as tiles name them in <see cref="TileDefinition.Uses"/>.</summary>
    public static Dictionary<string, PcReading> For(TileCatalog catalog, ZoomState zoom)
    {
        var readings = new Dictionary<string, PcReading>(StringComparer.Ordinal);
        foreach (var part in catalog.Zoom) readings[ZoomParts.IdOf(part)] = Of(part, zoom);
        foreach (var meeting in catalog.Meetings) readings[meeting.Id] = Join(meeting, zoom);
        return readings;
    }

    public static PcReading Of(ZoomPart part, ZoomState zoom)
    {
        if (part == ZoomPart.Meeting)
            return new PcReading { On = zoom.InMeeting, Text = zoom.InMeeting ? zoom.Meeting ?? "In a meeting" : NoMeeting };
        if (!zoom.InMeeting) return new PcReading { Available = false, Text = NoMeeting };
        if (part == ZoomPart.Leave)
            return new PcReading { Text = "Tap to leave", Confirm = zoom.Meeting is { } name ? $"Leave {name}?" : "Leave the meeting?" };

        var (on, onText, offText) = part switch
        {
            // The microphone is "on" when it is live, so the tile lights up when people can hear.
            ZoomPart.Microphone => (zoom.Muted is { } m ? !m : (bool?)null, "Live", "Muted"),
            ZoomPart.Camera => (zoom.VideoOn, "On", "Off"),
            ZoomPart.Hand => (zoom.HandRaised, "Raised", "Down"),
            _ => (zoom.Sharing, "Sharing", "Not sharing"),
        };
        return on is { } value
            ? new PcReading { On = value, Text = value ? onText : offText }
            : new PcReading { Text = "Can't tell" };
    }

    public static PcReading Join(MeetingDefinition meeting, ZoomState zoom)
    {
        if (ZoomMeeting.Parse(meeting.Link, out _) is null) return new PcReading { Available = false, Text = "No link" };
        if (zoom.InMeeting) return new PcReading { Available = false, Text = "In a meeting" };
        return new PcReading { Text = "Tap to join" };
    }
}
