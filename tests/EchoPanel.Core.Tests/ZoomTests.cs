using EchoPanel.Core.Link;
using EchoPanel.Core.Zoom;

namespace EchoPanel.Core.Tests;

public class ZoomTests
{
    // ---- Links, from what Zoom's invitations and apps actually produce

    [Theory]
    [InlineData("https://us02web.zoom.us/j/85012345678?pwd=AbCdEf123.1", "us02web.zoom.us", "85012345678", "AbCdEf123.1")]
    [InlineData("https://zoom.us/j/123456789", "zoom.us", "123456789", null)]
    [InlineData("http://zoom.us/j/1234567890?pwd=x", "zoom.us", "1234567890", "x")]
    [InlineData("  https://Company.Zoom.US/j/12345678901?from=addon&pwd=Zz-_9  ", "company.zoom.us", "12345678901", "Zz-_9")]
    [InlineData("https://zoom.us/j/123456789/", "zoom.us", "123456789", null)]
    [InlineData("https://zoom.us/j/123456789#success", "zoom.us", "123456789", null)]
    [InlineData("https://zoom.us/w/98765432101?pwd=web", "zoom.us", "98765432101", "web")]
    [InlineData("https://zoom.us/s/98765432101", "zoom.us", "98765432101", null)]
    [InlineData("https://agency.zoomgov.com/j/1601234567", "agency.zoomgov.com", "1601234567", null)]
    [InlineData("zoommtg://zoom.us/join?action=join&confno=85012345678&pwd=Ab%2BC", "zoom.us", "85012345678", "Ab+C")]
    [InlineData("850 1234 5678", "zoom.us", "85012345678", null)]
    [InlineData("850-1234-5678", "zoom.us", "85012345678", null)]
    [InlineData("123456789", "zoom.us", "123456789", null)]
    public void A_pasted_link_gives_the_meeting(string pasted, string host, string id, string? passcode)
    {
        var meeting = ZoomMeeting.Parse(pasted, out var problem);
        Assert.Null(problem);
        Assert.Equal(new ZoomMeeting(host, id, passcode), meeting);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("https://zoom.us.example.com/j/123456789")]   // only ends like Zoom
    [InlineData("https://notzoom.us/j/123456789")]
    [InlineData("https://example.com/j/123456789")]
    [InlineData("https://zoom.us/my/someone")]                // a personal link carries no ID
    [InlineData("https://zoom.us/j/12345678")]                // 8 digits
    [InlineData("https://zoom.us/j/123456789012")]            // 12 digits
    [InlineData("https://zoom.us/j/12345abcd")]
    [InlineData("https://zoom.us/")]
    [InlineData("12345678")]
    [InlineData("ftp://zoom.us/j/123456789")]
    [InlineData("javascript:alert(1)")]
    public void Anything_else_is_refused_with_a_reason(string? pasted)
    {
        Assert.Null(ZoomMeeting.Parse(pasted, out var problem));
        Assert.False(string.IsNullOrWhiteSpace(problem));
    }

    [Fact]
    public void Joining_opens_the_app_with_the_passcode_escaped()
    {
        var meeting = new ZoomMeeting("us02web.zoom.us", "85012345678", "a+b/c=&d");
        Assert.Equal("zoommtg://us02web.zoom.us/join?action=join&confno=85012345678&pwd=a%2Bb%2Fc%3D%26d", meeting.JoinUri.OriginalString);
        Assert.Equal("zoommtg://zoom.us/join?action=join&confno=123456789", new ZoomMeeting("zoom.us", "123456789", null).JoinUri.OriginalString);
    }

    [Theory]
    [InlineData("123456789", "123 456 789")]
    [InlineData("1234567890", "123 456 7890")]
    [InlineData("12345678901", "123 4567 8901")]
    public void The_id_is_shown_the_way_Zoom_spaces_it(string id, string shown) =>
        Assert.Equal(shown, new ZoomMeeting("zoom.us", id, null).DisplayId);

    // ---- Readings

    static TileCatalog Catalog(out string mic, out string meeting, out string join, out string leave)
    {
        var c = new TileCatalog().AddWidget("Mic", out mic).AddWidget("Meeting", out meeting)
            .AddAction("Stand-up", out join).AddAction("Leave", out leave).AddWidget("Lamp", out _);
        c = c.Replace(c.FindWidget(mic)! with { Source = WidgetSource.Zoom, Zoom = ZoomPart.Microphone, Tap = WidgetTap.Toggle });
        c = c.Replace(c.FindWidget(meeting)! with { Source = WidgetSource.Zoom, Zoom = ZoomPart.Meeting });
        c = c.Replace(c.FindAction(join)! with { Does = ActionKind.ZoomJoin, MeetingLink = "https://zoom.us/j/123456789" });
        c = c.Replace(c.FindAction(leave)! with { Does = ActionKind.ZoomLeave });
        return c;
    }

    [Fact]
    public void Between_meetings_the_controls_read_no_meeting_and_do_nothing()
    {
        var catalog = Catalog(out var mic, out var meeting, out var join, out var leave);
        var r = ZoomReadings.For(catalog, new ZoomState { Running = true });

        Assert.Equal(new PcReading { Available = false, Text = "No meeting" }, r[mic]);
        Assert.Equal(new PcReading { Available = false, Text = "No meeting" }, r[leave]);
        Assert.Equal(new PcReading { On = false, Text = "No meeting" }, r[meeting]);
        Assert.Equal(new PcReading { Text = "Tap to join" }, r[join]);
        Assert.Equal(4, r.Count); // the Home Assistant widget has no reading from the PC
    }

    [Fact]
    public void In_a_meeting_the_mic_lights_when_live_and_leaving_asks_by_name()
    {
        var catalog = Catalog(out var mic, out var meeting, out var join, out var leave);
        var zoom = new ZoomState { Running = true, InMeeting = true, Muted = false, Meeting = "Stand-up" };
        var r = ZoomReadings.For(catalog, zoom);

        Assert.Equal(new PcReading { On = true, Text = "Live" }, r[mic]);
        Assert.Equal(new PcReading { On = true, Text = "Stand-up" }, r[meeting]);
        Assert.Equal(new PcReading { Available = false, Text = "In a meeting" }, r[join]);
        Assert.Equal("Leave Stand-up?", r[leave].Confirm);
        Assert.True(r[leave].Available);

        Assert.Equal(new PcReading { On = false, Text = "Muted" }, ZoomReadings.For(catalog, zoom with { Muted = true })[mic]);
        Assert.Equal(new PcReading { Text = "Can't tell" }, ZoomReadings.For(catalog, zoom with { Muted = null })[mic]);
        Assert.Equal("Leave the meeting?", ZoomReadings.For(catalog, zoom with { Meeting = null })[leave].Confirm);
    }

    [Fact]
    public void A_join_with_no_usable_link_says_so()
    {
        var catalog = Catalog(out _, out _, out var join, out _);
        catalog = catalog.Replace(catalog.FindAction(join)! with { MeetingLink = "https://zoom.us/my/someone" });
        Assert.Equal(new PcReading { Available = false, Text = "No link" }, ZoomReadings.For(catalog, new ZoomState { Running = true })[join]);
    }

    [Fact]
    public void Zoom_tiles_run_on_the_PC_and_leaving_asks_first()
    {
        var catalog = Catalog(out var mic, out var meeting, out var join, out var leave)
            .AddWidget("Leave button", out var leaveButton);
        catalog = catalog.Replace(catalog.FindWidget(leaveButton)! with { Tap = WidgetTap.RunAction, ActionId = leave });

        static TileDefinition Tile(string uses) => new() { Id = "t", Label = "", Icon = "x", Uses = uses };
        static (bool, bool, string?, string?) Of(TileDefinition t) => (t.RunsOnPc, t.Confirm, t.TapService, t.EntityId);

        Assert.Equal((true, false, null, null), Of(catalog.Resolve(Tile(mic))!));
        Assert.Equal((false, false, null, null), Of(catalog.Resolve(Tile(meeting))!));
        Assert.Equal((true, false, null, null), Of(catalog.Resolve(Tile(join))!));
        Assert.Equal((true, true, null, null), Of(catalog.Resolve(Tile(leave))!));
        Assert.Equal((true, true, null, null), Of(catalog.Resolve(Tile(leaveButton))!));
    }

    [Fact]
    public void A_zoom_widget_ignores_any_entity_left_over_from_home_assistant()
    {
        var catalog = new TileCatalog().AddWidget("Mic", out var mic);
        catalog = catalog.Replace(catalog.FindWidget(mic)! with { EntityId = "light.lamp", Tap = WidgetTap.Toggle, Source = WidgetSource.Zoom });
        var tile = catalog.Resolve(new TileDefinition { Id = "t", Label = "", Icon = "x", Uses = mic })!;
        Assert.Equal((null, null, true), (tile.EntityId, tile.TapService, tile.RunsOnPc));
    }
    // ---- Reading Zoom, from names recorded off Zoom Workplace 6.7 in a meeting (2026-12-08)

    const string Meeting = ZoomReader.MeetingWindow, Toolbar = ZoomReader.ToolbarWindow, Video = "ATL:00007FFDF35E0470";
    static ZoomNode Button(string name, string window = Toolbar) => new(window, name, IsButton: true);
    static ZoomNode Tile(string name) => new(Video, name);
    static readonly ZoomNode Window = new(Meeting, "Zoom Meeting");

    [Fact]
    public void No_meeting_window_is_no_meeting_whatever_else_is_open()
    {
        var state = ZoomReader.Read([new ZoomNode("ZPPTMainFrmWndClassEx", "Zoom Workplace"), Button("Unmute, currently muted, Alt+A", "zoom_acc_notify_wnd")], running: true);
        Assert.Equal(new ZoomState { Running = true }, state);
        Assert.Equal(ZoomState.NotRunning, ZoomReader.Read([], running: false));
    }

    [Fact]
    public void The_toolbar_gives_mute_video_and_sharing()
    {
        var state = ZoomReader.Read([Window,
            Button("Unmute, currently muted, Alt+A, Unmute my audio (Alt+A). Or you can simply press and hold the Space bar to temporarily unmute. "),
            Button("Stop my video, Alt+V"), Button("Share, Alt+S"), Button("End, Alt+Q")], running: true);
        Assert.Equal((true, true, false, false, true), (state.Muted, state.VideoOn, state.Sharing, state.HandRaised, state.InMeeting));

        state = ZoomReader.Read([Window, Button("Mute, currently unmuted, Alt+A"), Button("Start my video, Alt+V")], running: true);
        Assert.Equal((false, false), (state.Muted, state.VideoOn));
    }

    [Fact]
    public void Before_the_toolbar_exists_the_own_tile_gives_mute_video_and_hand()
    {
        var state = ZoomReader.Read([Window, Tile("Someone Else, Computer audio unmuted,Video off"),
            Tile("Sam Lee(Host, me), Computer audio muted,Video on,Hand raised, Active speaker")], running: true);
        Assert.Equal((true, true, true, (bool?)null), (state.Muted, state.VideoOn, state.HandRaised, state.Sharing));

        state = ZoomReader.Read([Window, Tile("Sam Lee(Host, me), Computer audio unmuted,Video off, Active speaker")], running: true);
        Assert.Equal((false, false, false), (state.Muted, state.VideoOn, state.HandRaised));

        state = ZoomReader.Read([Window, Tile("Alex(me), Computer audio muted,Video on")], running: true);
        Assert.Equal(true, state.Muted);
    }

    [Fact]
    public void A_lowered_hand_reads_as_down_though_zoom_keeps_a_hidden_lower_hand_button()
    {
        // As read off Zoom 6.7 with the participants panel open, after raising and lowering the hand.
        var hidden = new ZoomNode(Toolbar, "Lower hand", IsButton: true, Invisible: true);
        var state = ZoomReader.Read([Window, hidden, Tile("Sam Lee(Host, me), Computer audio unmuted,Video on, Active speaker")], running: true);
        Assert.False(state.HandRaised);

        // With no tile of its own to go by, only a Lower hand button on screen means the hand is up.
        Assert.False(ZoomReader.Read([Window, hidden, Button("Mute, currently unmuted, Alt+A")], running: true).HandRaised);
        Assert.True(ZoomReader.Read([Window, Button("Lower hand Press F6 to return to the meeting controls")], running: true).HandRaised);
    }

    [Fact]
    public void Nothing_readable_is_unknown_never_a_guess()
    {
        var state = ZoomReader.Read([Window, Tile("Jaime), Computer audio muted,Video on")], running: true);
        Assert.Equal(new ZoomState { Running = true, InMeeting = true }, state);
    }

    [Fact]
    public void Sharing_shows_as_the_share_toolbar_or_a_stop_share_button()
    {
        Assert.True(ZoomReader.Read([new ZoomNode(ZoomReader.ShareToolbarWindow, "")], running: true).Sharing);
        Assert.True(ZoomReader.Read([Window, Button("Stop Share, Alt+S")], running: true).Sharing);
    }

    [Theory]
    [InlineData("Unmute, currently muted, Alt+A, Unmute my audio (Alt+A).", true, false, false)]
    [InlineData("Mute, currently unmuted, Alt+A", true, false, false)]
    [InlineData("Stop my video, Alt+V", false, true, false)]
    [InlineData("End, Alt+Q", false, false, true)]
    [InlineData("Leave, Alt+Q", false, false, true)]
    [InlineData("End meeting for all", false, false, false)]
    [InlineData("Audio settings", false, false, false)]
    public void Each_control_is_found_by_its_own_name(string name, bool mic, bool video, bool end) =>
        Assert.Equal((mic, video, end), (ZoomReader.IsMicButton(name), ZoomReader.IsVideoButton(name), ZoomReader.IsEndButton(name)));

    [Fact]
    public void Leaving_presses_leave_never_end_for_all()
    {
        Assert.True(ZoomReader.IsLeaveConfirmButton("Leave meeting"));
        Assert.False(ZoomReader.IsLeaveConfirmButton("End meeting for all"));
        Assert.False(ZoomReader.IsLeaveConfirmButton("Cancel"));
    }
}
