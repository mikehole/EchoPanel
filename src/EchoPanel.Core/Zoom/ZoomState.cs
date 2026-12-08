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

    /// <summary>The name of the action that joined this meeting, when one did, so the Show can ask "Leave Stand-up?".</summary>
    public string? Meeting { get; init; }
}

/// <summary>How each Zoom widget and action in the catalog should look on the Show, given what Zoom is doing.</summary>
public static class ZoomReadings
{
    public const string NoMeeting = "No meeting";

    public static Dictionary<string, PcReading> For(TileCatalog catalog, ZoomState zoom)
    {
        var readings = new Dictionary<string, PcReading>(StringComparer.Ordinal);
        foreach (var widget in catalog.Widgets.Where(w => w.Source == WidgetSource.Zoom))
            readings[widget.Id] = Widget(widget.Zoom, zoom);
        foreach (var action in catalog.Actions)
        {
            if (action.Does == ActionKind.ZoomJoin) readings[action.Id] = Join(action, zoom);
            else if (action.Does == ActionKind.ZoomLeave) readings[action.Id] = Leave(zoom);
        }
        return readings;
    }

    static PcReading Widget(ZoomPart part, ZoomState zoom)
    {
        if (part == ZoomPart.Meeting)
            return new PcReading { On = zoom.InMeeting, Text = zoom.InMeeting ? zoom.Meeting ?? "In a meeting" : NoMeeting };
        if (!zoom.InMeeting) return new PcReading { Available = false, Text = NoMeeting };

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

    static PcReading Join(ActionDefinition action, ZoomState zoom)
    {
        if (ZoomMeeting.Parse(action.MeetingLink, out _) is null) return new PcReading { Available = false, Text = "No link" };
        if (zoom.InMeeting) return new PcReading { Available = false, Text = "In a meeting" };
        return new PcReading { Text = "Tap to join" };
    }

    static PcReading Leave(ZoomState zoom) => zoom.InMeeting
        ? new PcReading { Text = "Tap to leave", Confirm = zoom.Meeting is { } name ? $"Leave {name}?" : "Leave the meeting?" }
        : new PcReading { Available = false, Text = NoMeeting };
}
