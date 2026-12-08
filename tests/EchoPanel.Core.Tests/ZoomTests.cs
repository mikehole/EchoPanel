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

    static readonly string Mic = ZoomParts.IdOf(ZoomPart.Microphone), InMeeting = ZoomParts.IdOf(ZoomPart.Meeting), Leave = ZoomParts.IdOf(ZoomPart.Leave);

    static TileCatalog Catalog(out string join)
    {
        var c = new TileCatalog().SwitchZoom(ZoomPart.Microphone, true).SwitchZoom(ZoomPart.Meeting, true).SwitchZoom(ZoomPart.Leave, true)
            .AddMeeting("Stand-up", out join).AddWidget("Lamp", out _);
        return c.Replace(c.FindMeeting(join)! with { Link = "https://zoom.us/j/123456789" });
    }

    [Fact]
    public void Between_meetings_the_controls_read_no_meeting_and_do_nothing()
    {
        var catalog = Catalog(out var join);
        var r = ZoomReadings.For(catalog, new ZoomState { Running = true });

        Assert.Equal(new PcReading { Available = false, Text = "No meeting" }, r[Mic]);
        Assert.Equal(new PcReading { Available = false, Text = "No meeting" }, r[Leave]);
        Assert.Equal(new PcReading { On = false, Text = "No meeting" }, r[InMeeting]);
        Assert.Equal(new PcReading { Text = "Tap to join" }, r[join]);
        Assert.Equal(4, r.Count); // parts switched off, and the Home Assistant widget, have no reading from the PC
    }

    [Fact]
    public void In_a_meeting_the_mic_lights_when_live_and_leaving_asks_by_name()
    {
        var catalog = Catalog(out var join);
        var zoom = new ZoomState { Running = true, InMeeting = true, Muted = false, Meeting = "Stand-up" };
        var r = ZoomReadings.For(catalog, zoom);

        Assert.Equal(new PcReading { On = true, Text = "Live" }, r[Mic]);
        Assert.Equal(new PcReading { On = true, Text = "Stand-up" }, r[InMeeting]);
        Assert.Equal(new PcReading { Available = false, Text = "In a meeting" }, r[join]);
        Assert.Equal("Leave Stand-up?", r[Leave].Confirm);
        Assert.True(r[Leave].Available);

        Assert.Equal(new PcReading { On = false, Text = "Muted" }, ZoomReadings.For(catalog, zoom with { Muted = true })[Mic]);
        Assert.Equal(new PcReading { Text = "Can't tell" }, ZoomReadings.For(catalog, zoom with { Muted = null })[Mic]);
        Assert.Equal("Leave the meeting?", ZoomReadings.For(catalog, zoom with { Meeting = null })[Leave].Confirm);
    }

    [Fact]
    public void A_meeting_with_no_usable_link_says_so()
    {
        var catalog = Catalog(out var join);
        catalog = catalog.Replace(catalog.FindMeeting(join)! with { Link = "https://zoom.us/my/someone" });
        Assert.Equal(new PcReading { Available = false, Text = "No link" }, ZoomReadings.For(catalog, new ZoomState { Running = true })[join]);
    }

    static TileDefinition TileUsing(string uses) => new() { Id = "t", Label = "", Icon = "x", Uses = uses };

    [Fact]
    public void Zoom_tiles_run_on_the_PC_look_fixed_and_leaving_asks_first()
    {
        var catalog = Catalog(out var join);
        static (bool, bool, string?, TileKind) Of(TileDefinition t) => (t.RunsOnPc, t.Confirm, t.TapService, t.Kind);

        Assert.Equal((true, false, null, TileKind.Toggle), Of(catalog.Resolve(TileUsing(Mic))!));
        Assert.Equal((false, false, null, TileKind.Sensor), Of(catalog.Resolve(TileUsing(InMeeting))!));
        Assert.Equal((true, false, null, TileKind.Action), Of(catalog.Resolve(TileUsing(join))!));
        Assert.Equal((true, true, null, TileKind.Action), Of(catalog.Resolve(TileUsing(Leave))!));

        var mic = catalog.Resolve(TileUsing(Mic))!;
        Assert.Equal(("Microphone", "microphone", Accents.Coral), (mic.Label, mic.Icon, mic.Accent));
        var meeting = catalog.Resolve(TileUsing(join))!;
        Assert.Equal(("Stand-up", "video-account", Accents.Blue), (meeting.Label, meeting.Icon, meeting.Accent));
    }

    [Fact]
    public void A_part_switched_off_draws_nothing_and_is_not_offered()
    {
        var catalog = Catalog(out _).SwitchZoom(ZoomPart.Microphone, false);
        Assert.Null(catalog.Resolve(TileUsing(Mic)));
        Assert.False(catalog.Contains(Mic));
        Assert.Equal("Microphone", catalog.NameOf(Mic)); // still has a name, for the tree
        Assert.True(catalog.Contains(Leave));
    }

    [Fact]
    public void Switching_parts_on_keeps_them_in_the_tree_order_and_once_each()
    {
        var catalog = new TileCatalog().SwitchZoom(ZoomPart.Leave, true).SwitchZoom(ZoomPart.Camera, true).SwitchZoom(ZoomPart.Camera, true);
        Assert.Equal([ZoomPart.Camera, ZoomPart.Leave], catalog.Zoom);
        Assert.True(catalog.UsesZoom);
        Assert.False(new TileCatalog().AddWidget("Lamp", out _).UsesZoom);
    }

    [Fact]
    public void Meetings_have_their_own_unique_names_and_ids()
    {
        var catalog = new TileCatalog().AddWidget("Stand-up", out var widget).AddMeeting("Stand-up", out var meeting).AddMeeting("New meeting", out var other);
        Assert.Equal("Stand-up 2", catalog.FindMeeting(meeting)!.Name);
        Assert.NotEqual(meeting, other);
        Assert.DoesNotContain(meeting, new[] { widget, Mic });
        catalog = catalog.Delete(meeting);
        Assert.Null(catalog.FindMeeting(meeting));
        Assert.Equal("New meeting", catalog.Replace(catalog.FindMeeting(other)! with { Name = "  " }).FindMeeting(other)!.Name);
    }

    // ---- Upgrading a version 1 catalog, where Zoom was widgets and actions

    const string Version1 = """
        {"version":1,
         "widgets":[
          {"id":"widget-1","name":"Camera","source":"zoom","zoom":"camera","tap":"toggle","icon":"video","accent":"blue"},
          {"id":"widget-2","name":"Lamp","source":"homeAssistant","entityId":"light.lamp","zoom":"microphone","tap":"toggle","icon":"lamp","accent":"amber"},
          {"id":"widget-3","name":"Raise / Lower Hand","source":"zoom","zoom":"hand","tap":"toggle","icon":"hand-back-right","accent":"amber"},
          {"id":"widget-4","name":"Meeting","source":"zoom","zoom":"meeting","tap":"runAction","actionId":"action-2","icon":"account-group","accent":"violet"},
          {"id":"widget-5","name":"Hang up","source":"homeAssistant","tap":"runAction","actionId":"action-2","icon":"x","accent":"coral"}],
         "actions":[
          {"id":"action-1","name":"Stand-up","does":"zoomJoin","meetingLink":"https://zoom.us/j/123456789?pwd=abc","icon":"video-account","accent":"blue"},
          {"id":"action-2","name":"Leave meeting","does":"zoomLeave","icon":"phone-hangup","accent":"coral"},
          {"id":"action-3","name":"Movie night","does":"homeAssistant","service":"scene.turn_on","entityId":"scene.movie","icon":"movie","accent":"violet"}]}
        """;

    static LayoutLibrary LibraryUsing(params string[] uses) => LayoutLibrary.Of(new PanelLayout
    {
        Pages = [new PageDefinition { Id = "p", Title = "Home", Style = PageStyle.Grid, Tiles = uses.Select((u, i) => new TileDefinition { Id = $"t{i}", Label = "", Icon = "x", Uses = u }).ToList() }],
    });

    [Fact]
    public void A_version_1_catalog_upgrades_to_built_in_parts_and_meetings_keeping_every_tile_in_place()
    {
        var old = System.Text.Json.JsonSerializer.Deserialize<TileCatalog>(Version1, LayoutJson.Options)!;
        Assert.Equal(1, old.Version);
        var (catalog, library) = old.Upgrade(LibraryUsing("widget-1", "widget-2", "widget-3", "widget-4", "action-1", "action-2", "action-3", "widget-5"));

        Assert.Equal(TileCatalog.CurrentVersion, catalog.Version);
        Assert.Equal([ZoomPart.Camera, ZoomPart.Hand, ZoomPart.Meeting, ZoomPart.Leave], catalog.Zoom);
        Assert.Equal(["widget-2", "widget-5"], catalog.Widgets.Select(w => w.Id));
        Assert.Equal(["action-3"], catalog.Actions.Select(a => a.Id));
        Assert.Equal(new MeetingDefinition { Id = "action-1", Name = "Stand-up", Link = "https://zoom.us/j/123456789?pwd=abc" }, catalog.Meetings.Single());

        // Tiles stay where they were, using the built-in now; the meeting keeps its id.
        Assert.Equal(["zoom.camera", "widget-2", "zoom.hand", "zoom.meeting", "action-1", "zoom.leave", "action-3", "widget-5"],
            library.Layouts[0].Layout.Pages[0].Tiles.Select(t => t.Uses));
        Assert.All(library.Layouts[0].Layout.Pages[0].Tiles, t => Assert.NotNull(catalog.Resolve(t)));

        // Home Assistant's own are untouched, but for a tap that ran a Zoom action, and nothing old is written back.
        Assert.Equal((WidgetTap.Toggle, "light.lamp"), (catalog.FindWidget("widget-2")!.Tap, catalog.FindWidget("widget-2")!.EntityId));
        Assert.Equal((WidgetTap.Nothing, (string?)null), (catalog.FindWidget("widget-5")!.Tap, catalog.FindWidget("widget-5")!.ActionId));
        Assert.Equal("scene.turn_on", catalog.FindAction("action-3")!.Service);
        var json = System.Text.Json.JsonSerializer.Serialize(catalog, LayoutJson.Options);
        Assert.DoesNotContain("\"source\"", json);
        Assert.DoesNotContain("\"does\"", json);
        Assert.DoesNotContain("meetingLink", json);
    }

    [Fact]
    public void Upgrading_is_done_once()
    {
        var catalog = new TileCatalog().SwitchZoom(ZoomPart.Camera, true);
        var library = LibraryUsing("zoom.camera");
        var (same, sameLibrary) = catalog.Upgrade(library);
        Assert.Same(catalog, same);
        Assert.Same(library, sameLibrary);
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
