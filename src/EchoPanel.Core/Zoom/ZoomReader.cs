namespace EchoPanel.Core.Zoom;

/// <summary>
/// One thing in Zoom's accessibility tree: the window it is in, its MSAA name, and whether MSAA marks it
/// invisible (Zoom keeps its hidden toolbar in the tree, and some buttons long after they stop applying).
/// </summary>
public sealed record ZoomNode(string WindowClass, string Name, bool IsButton = false, bool Invisible = false);

/// <summary>
/// Works out what a Zoom meeting is doing from the names Zoom gives its controls for screen readers.
/// Read off Zoom Workplace 6.7 on Windows on 2026-12-08, in a meeting, through MSAA (its UI Automation
/// tree is nearly empty):
/// <list type="bullet">
/// <item>The meeting window is <c>ConfMultiTabContentWndClass</c>, titled "Zoom Meeting".</item>
/// <item>Its toolbar is a child window, <c>ZPControlPanelClass</c> "Meeting tools", kept in the tree
/// (marked invisible) while Zoom hides it, but only made once the toolbar has first been shown.</item>
/// <item>Toolbar buttons: "Unmute, currently muted, Alt+A, …" / "Mute, currently unmuted, Alt+A",
/// "Stop my video, Alt+V" / "Start my video, Alt+V", "Share, Alt+S", "End, Alt+Q" (the host's).</item>
/// <item>Each video tile is named for its person: "Sam Lee(Host, me), Computer audio muted,Video on,Hand raised, Active speaker";
/// the person's own carries "me)", and gives mute, video and hand even before the toolbar exists. It is what
/// decides the hand: Zoom leaves an invisible "Lower hand" button in the tree after the hand is lowered.</item>
/// <item>Leaving opens <c>zLeaveWndClass</c> "End meeting or leave meeting?" with "End meeting for all",
/// "Leave meeting" and "Cancel".</item>
/// </list>
/// Sharing is not yet confirmed: Zoom's own floating share toolbar (<c>ZPFloatToolbarClass</c>), or a button
/// beginning "Stop share", is taken to mean sharing.
/// </summary>
public static class ZoomReader
{
    public const string MeetingWindow = "ConfMultiTabContentWndClass";
    public const string ToolbarWindow = "ZPControlPanelClass";
    public const string ShareToolbarWindow = "ZPFloatToolbarClass";
    public const string LeaveWindow = "zLeaveWndClass";

    public static bool IsMeetingWindow(string windowClass) => windowClass is MeetingWindow or ShareToolbarWindow;

    /// <summary>What the meeting is doing, from every node in Zoom's meeting windows; <paramref name="running"/> is whether Zoom is running at all.</summary>
    public static ZoomState Read(IReadOnlyList<ZoomNode> nodes, bool running)
    {
        var inMeeting = nodes.Any(n => IsMeetingWindow(n.WindowClass));
        if (!inMeeting) return new ZoomState { Running = running };

        var buttons = nodes.Where(n => n.IsButton).Select(n => n.Name.Trim()).ToList();
        var me = nodes.Select(n => n.Name).FirstOrDefault(IsOwnTile);
        var tile = me is null ? [] : me.Split(',').Select(p => p.Trim()).ToList();

        bool? muted =
            buttons.Any(b => Starts(b, "Unmute,")) ? true :
            buttons.Any(b => Starts(b, "Mute,")) ? false :
            tile.Any(p => p.EndsWith("audio muted", StringComparison.OrdinalIgnoreCase)) ? true :
            tile.Any(p => p.EndsWith("audio unmuted", StringComparison.OrdinalIgnoreCase)) ? false : null;

        bool? video =
            buttons.Any(b => Starts(b, "Stop my video")) ? true :
            buttons.Any(b => Starts(b, "Start my video")) ? false :
            tile.Any(p => p.Equals("Video on", StringComparison.OrdinalIgnoreCase)) ? true :
            tile.Any(p => p.Equals("Video off", StringComparison.OrdinalIgnoreCase)) ? false : null;

        var toolbar = nodes.Any(n => n.WindowClass == ToolbarWindow);
        bool? hand =
            me is not null ? tile.Any(p => p.Equals("Hand raised", StringComparison.OrdinalIgnoreCase)) :
            nodes.Any(n => n is { IsButton: true, Invisible: false } && Starts(n.Name.Trim(), "Lower hand")) ? true :
            toolbar ? false : null;

        bool? sharing =
            nodes.Any(n => n.WindowClass == ShareToolbarWindow) || buttons.Any(b => Starts(b, "Stop share") || Starts(b, "Stop sharing")) ? true :
            buttons.Any(b => Starts(b, "Share,") || b.Equals("Share", StringComparison.OrdinalIgnoreCase)) ? false : null;

        return new ZoomState { Running = true, InMeeting = true, Muted = muted, VideoOn = video, HandRaised = hand, Sharing = sharing };
    }

    /// <summary>The person's own video tile: "Name(Host, me), …" or "Name(me), …".</summary>
    static bool IsOwnTile(string name)
    {
        var close = name.IndexOf("me)", StringComparison.Ordinal);
        return close > 0 && name[close - 1] is '(' or ' ' && name.Contains("audio", StringComparison.OrdinalIgnoreCase);
    }

    static bool Starts(string s, string prefix) => s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

    // ---- The controls to act on

    public static bool IsMicButton(string name) => Starts(name, "Mute,") || Starts(name, "Unmute,");
    public static bool IsVideoButton(string name) => Starts(name, "Stop my video") || Starts(name, "Start my video");
    public static bool IsShareButton(string name) => Starts(name, "Share,") || name.Trim().Equals("Share", StringComparison.OrdinalIgnoreCase);
    public static bool IsStopShareButton(string name) => Starts(name, "Stop share") || Starts(name, "Stop sharing");
    public static bool IsEndButton(string name) => Starts(name, "End,") || Starts(name, "Leave,") || name.Trim() is "End" or "Leave";
    public static bool IsLeaveConfirmButton(string name) => Starts(name, "Leave meeting");
}
