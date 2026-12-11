using System.Text.Json.Serialization;
using EchoPanel.Core.Pc;
using EchoPanel.Core.Voice;

namespace EchoPanel.Core;

/// <summary>What a widget does when its tile is tapped.</summary>
public enum WidgetTap
{
    Nothing,
    /// <summary>Calls the entity's own domain's toggle service.</summary>
    Toggle,
    /// <summary>Runs one of the catalog's actions (<see cref="WidgetDefinition.ActionId"/>).</summary>
    RunAction,
}

/// <summary>Where a widget's state came from, in a version 1 catalog. Read only to upgrade one.</summary>
public enum WidgetSource
{
    HomeAssistant,
    Zoom,
}

/// <summary>
/// A part of Zoom on the companion's PC that a tile can show or work. Each is built in: its name, look
/// and what a tap does are fixed (<see cref="ZoomParts"/>), and it is only switched on or off.
/// </summary>
public enum ZoomPart { Microphone, Camera, Hand, Sharing, Meeting, Leave }

/// <summary>What an action did, in a version 1 catalog. Read only to upgrade one.</summary>
public enum ActionKind
{
    HomeAssistant,
    ZoomJoin,
    ZoomLeave,
}

/// <summary>How one of Zoom's built-in parts looks and behaves; the same on every Show.</summary>
public sealed record ZoomPartInfo(ZoomPart Part, string Id, string Name, string Icon, string Accent, string Description)
{
    /// <summary>Tapping it works Zoom: everything but <see cref="ZoomPart.Meeting"/>, which only shows.</summary>
    public bool Taps => Part != ZoomPart.Meeting;

    /// <summary>The tile is a button that does one thing (leaving), rather than one that is on or off.</summary>
    public bool IsAction => Part == ZoomPart.Leave;
}

/// <summary>Zoom's built-in parts, with ids of their own that no widget or action can take ("zoom.microphone").</summary>
public static class ZoomParts
{
    public static readonly IReadOnlyList<ZoomPartInfo> All =
    [
        // The microphone lights coral when it is live: the colour that says people can hear.
        new(ZoomPart.Microphone, "zoom.microphone", "Microphone", "microphone", Accents.Coral,
            "Lights up while people can hear you, and reads Live or Muted. Tap to mute or unmute."),
        new(ZoomPart.Camera, "zoom.camera", "Camera", "video", Accents.Blue,
            "Lights up while your video is on. Tap to turn it on or off."),
        new(ZoomPart.Hand, "zoom.hand", "Hand", "hand-back-right", Accents.Amber,
            "Lights up while your hand is raised. Tap to raise or lower it."),
        new(ZoomPart.Sharing, "zoom.share", "Share", "monitor-share", Accents.Teal,
            "Lights up while you're sharing. Tap to open Zoom's share picker on this PC, or to stop sharing."),
        new(ZoomPart.Meeting, "zoom.meeting", "Meeting", "account-group", Accents.Violet,
            "Lights up while you're in a meeting, and shows its name when one of your meetings started it. It only shows: tapping it does nothing."),
        new(ZoomPart.Leave, "zoom.leave", "Leave meeting", "phone-hangup", Accents.Coral,
            "Leaves the meeting you're in. The Show asks first."),
    ];

    public static ZoomPartInfo Of(ZoomPart part) => All.First(p => p.Part == part);
    public static string IdOf(ZoomPart part) => Of(part).Id;
    public static ZoomPartInfo? Find(string? id) => All.FirstOrDefault(p => p.Id == id);
}

/// <summary>A Zoom meeting the Show can join from a tile: a name and the invitation's link, which stays on the PC.</summary>
public sealed record MeetingDefinition
{
    public const string Icon = "video-account";
    public const string Accent = Accents.Blue;

    public required string Id { get; init; }
    public required string Name { get; init; }

    /// <summary>The meeting's link, passcode and all; null until one is pasted. Never sent to a Show.</summary>
    public string? Link { get; init; }
}

/// <summary>Shows one thing in Home Assistant, and can do something when tapped.</summary>
public sealed record WidgetDefinition
{
    public required string Id { get; init; }
    public required string Name { get; init; }

    /// <summary>The entity it shows, such as "light.kitchen"; null until one is chosen.</summary>
    public string? EntityId { get; init; }

    /// <summary>Version 1 only, where a widget could show Zoom: read to upgrade, and null after.</summary>
    public WidgetSource? Source { get; init; }

    /// <summary>Version 1 only: the part of Zoom a Zoom widget showed.</summary>
    public ZoomPart? Zoom { get; init; }

    public WidgetTap Tap { get; init; } = WidgetTap.Nothing;
    public string? ActionId { get; init; }

    public string Icon { get; init; } = "gesture-tap";
    public string Accent { get; init; } = Accents.Amber;
}

/// <summary>Does one thing: calls a Home Assistant service on an entity, such as scene.turn_on on scene.movie_night.</summary>
public sealed record ActionDefinition
{
    public required string Id { get; init; }
    public required string Name { get; init; }

    /// <summary>Version 1 only, where an action could join or leave Zoom: read to upgrade, and null after.</summary>
    public ActionKind? Does { get; init; }

    /// <summary>Version 1 only: a join action's meeting link.</summary>
    public string? MeetingLink { get; init; }

    /// <summary>The service as domain.service, such as "scene.turn_on"; null until one is chosen.</summary>
    public string? Service { get; init; }

    /// <summary>The entity the service acts on; null until one is chosen.</summary>
    public string? EntityId { get; init; }

    public string Icon { get; init; } = "gesture-tap-button";
    public string Accent { get; init; } = Accents.Violet;
}

/// <summary>
/// Text sent to the OpenClaw agent through Home Assistant when its tile is tapped, after the Show asks.
/// The agent carries it out and answers through the <c>echopanel_reply</c> script.
/// </summary>
public sealed record PromptDefinition
{
    public const int MaxTextLength = 2000;

    public required string Id { get; init; }
    public required string Name { get; init; }

    /// <summary>What the agent is asked, as typed; null until something is.</summary>
    public string? Text { get; init; }

    public string Icon { get; init; } = "message-processing-outline";
    public string Accent { get; init; } = Accents.Violet;
}

/// <summary>
/// What tiles are made from: Home Assistant widgets and actions, the built-in parts of Zoom and of the
/// PC that are switched on, Zoom meetings, and shortcuts on the PC. A tile in a layout names one of them (<see cref="TileDefinition.Uses"/>)
/// and takes its name, icon and colour from it, so changing one changes every tile that uses it, in
/// every layout. With nothing here there is nothing to put on a page.
/// </summary>
public sealed record TileCatalog
{
    public int Version { get; init; } = CurrentVersion;
    /// <summary>Version 2 made Zoom's parts built in, and meetings a list of their own (<see cref="Upgrade"/>).</summary>
    public const int CurrentVersion = 2;
    public const int MaxNameLength = 40;

    public IReadOnlyList<WidgetDefinition> Widgets { get; init; } = [];
    public IReadOnlyList<ActionDefinition> Actions { get; init; } = [];

    /// <summary>Zoom's built-in parts that are switched on, so tiles can show them.</summary>
    public IReadOnlyList<ZoomPart> Zoom { get; init; } = [];

    public IReadOnlyList<MeetingDefinition> Meetings { get; init; } = [];

    /// <summary>The PC's built-in parts that are switched on, so tiles can show them.</summary>
    public IReadOnlyList<PcPart> Pc { get; init; } = [];

    public IReadOnlyList<ShortcutDefinition> Shortcuts { get; init; } = [];

    /// <summary>The voice parts that are switched on, so tiles can show them. Absent in a catalog from before them.</summary>
    public IReadOnlyList<VoicePart> Voice { get; init; } = [];

    /// <summary>Text for the OpenClaw agent, each with a tile that sends it. Absent in a catalog from before them.</summary>
    public IReadOnlyList<PromptDefinition> Prompts { get; init; } = [];

    [JsonIgnore]
    public bool IsEmpty => Widgets.Count == 0 && Actions.Count == 0 && Zoom.Count == 0 && Meetings.Count == 0 && Pc.Count == 0 && Shortcuts.Count == 0
        && Voice.Count == 0 && Prompts.Count == 0;

    /// <summary>Anything here works Zoom on the PC, so the companion should watch it.</summary>
    [JsonIgnore]
    public bool UsesZoom => Zoom.Count > 0 || Meetings.Count > 0;

    /// <summary>Anything here shows or works the PC, so the companion should watch it.</summary>
    [JsonIgnore]
    public bool UsesPc => Pc.Count > 0 || Shortcuts.Count > 0;

    IEnumerable<string> Ids => Widgets.Select(w => w.Id).Concat(Actions.Select(a => a.Id)).Concat(Meetings.Select(m => m.Id)).Concat(Shortcuts.Select(s => s.Id)).Concat(Prompts.Select(p => p.Id));

    public WidgetDefinition? FindWidget(string? id) => Widgets.FirstOrDefault(w => w.Id == id);
    public ActionDefinition? FindAction(string? id) => Actions.FirstOrDefault(a => a.Id == id);
    public MeetingDefinition? FindMeeting(string? id) => Meetings.FirstOrDefault(m => m.Id == id);
    public PromptDefinition? FindPrompt(string? id) => Prompts.FirstOrDefault(p => p.Id == id);

    /// <summary>The Zoom part with this id, when it is switched on.</summary>
    public ZoomPartInfo? FindZoom(string? id) => ZoomParts.Find(id) is { } part && Zoom.Contains(part.Part) ? part : null;

    public bool IsOn(ZoomPart part) => Zoom.Contains(part);

    public ShortcutDefinition? FindShortcut(string? id) => Shortcuts.FirstOrDefault(s => s.Id == id);

    /// <summary>The PC part with this id, when it is switched on.</summary>
    public PcPartInfo? FindPc(string? id) => PcParts.Find(id) is { } part && Pc.Contains(part.Part) ? part : null;

    public bool IsOn(PcPart part) => Pc.Contains(part);

    /// <summary>The voice part with this id, when it is switched on.</summary>
    public VoicePartInfo? FindVoice(string? id) => VoiceParts.Find(id) is { } part && Voice.Contains(part.Part) ? part : null;

    public bool IsOn(VoicePart part) => Voice.Contains(part);

    public bool Contains(string? id) => FindWidget(id) is not null || FindAction(id) is not null || FindMeeting(id) is not null || FindZoom(id) is not null
        || FindShortcut(id) is not null || FindPc(id) is not null || FindVoice(id) is not null || FindPrompt(id) is not null;

    /// <summary>The name of whatever has this id, switched on or not, or null.</summary>
    public string? NameOf(string? id) => FindWidget(id)?.Name ?? FindAction(id)?.Name ?? FindMeeting(id)?.Name ?? FindShortcut(id)?.Name ?? FindPrompt(id)?.Name
        ?? ZoomParts.Find(id)?.Name ?? PcParts.Find(id)?.Name ?? VoiceParts.Find(id)?.Name;

    /// <summary>A name like <paramref name="wanted"/> that nothing here has yet, ignoring case: "Lounge", then "Lounge 2".</summary>
    public string UniqueName(string wanted, string? except = null)
    {
        var name = Clean(wanted) is { Length: > 0 } clean ? clean : "New";
        var taken = Widgets.Where(w => w.Id != except).Select(w => w.Name)
            .Concat(Actions.Where(a => a.Id != except).Select(a => a.Name))
            .Concat(Meetings.Where(m => m.Id != except).Select(m => m.Name))
            .Concat(Shortcuts.Where(x => x.Id != except).Select(x => x.Name))
            .Concat(Prompts.Where(p => p.Id != except).Select(p => p.Name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!taken.Contains(name)) return name;
        for (var n = 2; ; n++)
        {
            var suffix = $" {n}";
            var candidate = (name.Length + suffix.Length > MaxNameLength ? name[..(MaxNameLength - suffix.Length)] : name) + suffix;
            if (!taken.Contains(candidate)) return candidate;
        }
    }

    static string Clean(string name)
    {
        var trimmed = name.Trim();
        return trimmed.Length > MaxNameLength ? trimmed[..MaxNameLength].TrimEnd() : trimmed;
    }

    public TileCatalog AddWidget(string name, out string id)
    {
        id = LayoutRules.NewId("widget", Ids);
        return this with { Widgets = [.. Widgets, new WidgetDefinition { Id = id, Name = UniqueName(name) }] };
    }

    public TileCatalog AddAction(string name, out string id)
    {
        id = LayoutRules.NewId("action", Ids);
        return this with { Actions = [.. Actions, new ActionDefinition { Id = id, Name = UniqueName(name) }] };
    }

    public TileCatalog AddMeeting(string name, out string id)
    {
        id = LayoutRules.NewId("meeting", Ids);
        return this with { Meetings = [.. Meetings, new MeetingDefinition { Id = id, Name = UniqueName(name) }] };
    }

    public TileCatalog AddShortcut(string name, out string id)
    {
        id = LayoutRules.NewId("shortcut", Ids);
        return this with { Shortcuts = [.. Shortcuts, new ShortcutDefinition { Id = id, Name = UniqueName(name) }] };
    }

    public TileCatalog AddPrompt(string name, out string id)
    {
        id = LayoutRules.NewId("prompt", Ids);
        return this with { Prompts = [.. Prompts, new PromptDefinition { Id = id, Name = UniqueName(name) }] };
    }

    /// <summary>Switches one of the PC's parts on, so tiles can show it, or off. Tiles already showing it are the caller's to take off.</summary>
    public TileCatalog SwitchPc(PcPart part, bool on) => this with
    {
        Pc = on
            ? PcParts.All.Select(p => p.Part).Where(p => p == part || Pc.Contains(p)).ToList()
            : Pc.Where(p => p != part).ToList(),
    };

    /// <summary>Switches one of the voice parts on, so tiles can show it, or off. Tiles already showing it are the caller's to take off.</summary>
    public TileCatalog SwitchVoice(VoicePart part, bool on) => this with
    {
        Voice = on
            ? VoiceParts.All.Select(p => p.Part).Where(p => p == part || Voice.Contains(p)).ToList()
            : Voice.Where(p => p != part).ToList(),
    };

    /// <summary>Switches one of Zoom's parts on, so tiles can show it, or off. Tiles already showing it are the caller's to take off.</summary>
    public TileCatalog SwitchZoom(ZoomPart part, bool on) => this with
    {
        Zoom = on
            ? ZoomParts.All.Select(p => p.Part).Where(p => p == part || Zoom.Contains(p)).ToList()
            : Zoom.Where(p => p != part).ToList(),
    };

    /// <summary>
    /// Replaces a widget. Its name is kept unique and never blank: a blank one keeps the old name. A
    /// tap that runs an action naming no action that exists falls back to doing nothing.
    /// </summary>
    public TileCatalog Replace(WidgetDefinition widget)
    {
        var old = FindWidget(widget.Id) ?? throw new ArgumentException($"No widget '{widget.Id}'.", nameof(widget));
        var name = string.IsNullOrWhiteSpace(widget.Name) ? old.Name : UniqueName(widget.Name, except: widget.Id);
        var tapsAnAction = widget.Tap == WidgetTap.RunAction && FindAction(widget.ActionId) is not null;
        widget = widget with
        {
            Name = name,
            Tap = widget.Tap == WidgetTap.RunAction && !tapsAnAction ? WidgetTap.Nothing : widget.Tap,
            ActionId = tapsAnAction ? widget.ActionId : null,
        };
        return this with { Widgets = Widgets.Select(w => w.Id == widget.Id ? widget : w).ToList() };
    }

    public TileCatalog Replace(ActionDefinition action)
    {
        var old = FindAction(action.Id) ?? throw new ArgumentException($"No action '{action.Id}'.", nameof(action));
        var name = string.IsNullOrWhiteSpace(action.Name) ? old.Name : UniqueName(action.Name, except: action.Id);
        return this with { Actions = Actions.Select(a => a.Id == action.Id ? action with { Name = name } : a).ToList() };
    }

    /// <summary>A meeting's name is kept unique and never blank: a blank one keeps the old name.</summary>
    public TileCatalog Replace(MeetingDefinition meeting)
    {
        var old = FindMeeting(meeting.Id) ?? throw new ArgumentException($"No meeting '{meeting.Id}'.", nameof(meeting));
        var name = string.IsNullOrWhiteSpace(meeting.Name) ? old.Name : UniqueName(meeting.Name, except: meeting.Id);
        return this with { Meetings = Meetings.Select(m => m.Id == meeting.Id ? meeting with { Name = name } : m).ToList() };
    }

    /// <summary>A shortcut's name is kept unique and never blank: a blank one keeps the old name.</summary>
    public TileCatalog Replace(ShortcutDefinition shortcut)
    {
        var old = FindShortcut(shortcut.Id) ?? throw new ArgumentException($"No shortcut '{shortcut.Id}'.", nameof(shortcut));
        var name = string.IsNullOrWhiteSpace(shortcut.Name) ? old.Name : UniqueName(shortcut.Name, except: shortcut.Id);
        return this with { Shortcuts = Shortcuts.Select(x => x.Id == shortcut.Id ? shortcut with { Name = name } : x).ToList() };
    }

    /// <summary>
    /// A prompt's name is kept unique and never blank: a blank one keeps the old name. Its text is trimmed
    /// and cut to <see cref="PromptDefinition.MaxTextLength"/>; blank is none.
    /// </summary>
    public TileCatalog Replace(PromptDefinition prompt)
    {
        var old = FindPrompt(prompt.Id) ?? throw new ArgumentException($"No prompt '{prompt.Id}'.", nameof(prompt));
        var name = string.IsNullOrWhiteSpace(prompt.Name) ? old.Name : UniqueName(prompt.Name, except: prompt.Id);
        var text = prompt.Text?.Trim() is { Length: > 0 } t ? t[..Math.Min(t.Length, PromptDefinition.MaxTextLength)] : null;
        return this with { Prompts = Prompts.Select(p => p.Id == prompt.Id ? prompt with { Name = name, Text = text } : p).ToList() };
    }

    /// <summary>Removes a widget, action, meeting, shortcut or prompt. A widget whose tap ran a deleted action goes back to doing nothing.</summary>
    public TileCatalog Delete(string id) => this with
    {
        Widgets = Widgets.Where(w => w.Id != id)
            .Select(w => w.ActionId == id ? w with { Tap = WidgetTap.Nothing, ActionId = null } : w)
            .ToList(),
        Actions = Actions.Where(a => a.Id != id).ToList(),
        Meetings = Meetings.Where(m => m.Id != id).ToList(),
        Shortcuts = Shortcuts.Where(x => x.Id != id).ToList(),
        Prompts = Prompts.Where(p => p.Id != id).ToList(),
    };

    /// <summary>
    /// The tile a layout entry draws as, from the widget or action it uses; null when it uses nothing
    /// that exists. <paramref name="stateText"/> gives an entity's current state as text, where known.
    /// </summary>
    public TileDefinition? Resolve(TileDefinition tile, Func<string, string?>? stateText = null)
    {
        tile = tile with { Voice = null, Prompt = null };   // only a voice part's tile listens, and only a prompt's sends
        if (FindWidget(tile.Uses) is { } widget)
        {
            var entityId = widget.EntityId;
            var reading = entityId is { } entity ? stateText?.Invoke(entity) : null;
            var runs = widget.Tap == WidgetTap.RunAction ? FindAction(widget.ActionId) : null;
            return tile with
            {
                EntityId = entityId,
                TapService = widget.Tap switch
                {
                    WidgetTap.Toggle when entityId is not null => "homeassistant.toggle",
                    WidgetTap.RunAction => runs?.Service,
                    _ => null,
                },
                TapEntityId = widget.Tap switch
                {
                    WidgetTap.Toggle => entityId,
                    WidgetTap.RunAction => runs?.EntityId,
                    _ => null,
                },
                RunsOnPc = false,
                Confirm = false,
                Label = widget.Name,
                Icon = widget.Icon,
                Accent = widget.Accent,
                Kind = widget.Tap switch
                {
                    WidgetTap.Toggle => TileKind.Toggle,
                    _ => TileKind.Sensor,
                },
                OnText = widget.Tap == WidgetTap.Toggle ? null : reading,
                OffText = null,
            };
        }
        if (FindAction(tile.Uses) is { } action)
        {
            return tile with
            {
                Label = action.Name, Icon = action.Icon, Accent = action.Accent, Kind = TileKind.Action, OnText = null, OffText = null,
                EntityId = null, TapService = action.Service, TapEntityId = action.EntityId, RunsOnPc = false, Confirm = false,
            };
        }
        if (FindZoom(tile.Uses) is { } part)
        {
            return tile with
            {
                Label = part.Name, Icon = part.Icon, Accent = part.Accent, OnText = null, OffText = null,
                Kind = part.IsAction ? TileKind.Action : part.Taps ? TileKind.Toggle : TileKind.Sensor,
                EntityId = null, TapService = null, TapEntityId = null,
                RunsOnPc = part.Taps, Confirm = part.Part == ZoomPart.Leave,
            };
        }
        if (FindPc(tile.Uses) is { } pc)
        {
            return tile with
            {
                Label = pc.Name, Icon = pc.Icon, Accent = pc.Accent, Kind = pc.Kind, OnText = null, OffText = null,
                EntityId = null, TapService = null, TapEntityId = null, RunsOnPc = pc.Taps, Confirm = pc.Confirm is not null,
            };
        }
        if (FindShortcut(tile.Uses) is { } shortcut)
        {
            return tile with
            {
                // Moving an app's sound lights up while it plays through the first output.
                Label = shortcut.Name, Icon = shortcut.Icon, Accent = shortcut.Accent,
                Kind = shortcut.Does == ShortcutKind.Sound ? TileKind.Toggle : TileKind.Action, OnText = null, OffText = null,
                EntityId = null, TapService = null, TapEntityId = null, RunsOnPc = true, Confirm = shortcut.Ask,
            };
        }
        if (FindVoice(tile.Uses) is { } voice)
        {
            return tile with
            {
                Label = voice.Name, Icon = voice.Icon, Accent = voice.Accent, Kind = TileKind.Action, OnText = null, OffText = null,
                EntityId = null, TapService = null, TapEntityId = null, RunsOnPc = false, Confirm = false, Voice = voice.Part,
            };
        }
        if (FindPrompt(tile.Uses) is { } prompt)
        {
            return tile with
            {
                Label = prompt.Name, Icon = prompt.Icon, Accent = prompt.Accent, Kind = TileKind.Action, OnText = null,
                OffText = prompt.Text is null ? "No prompt yet" : null,
                EntityId = null, TapService = null, TapEntityId = null, RunsOnPc = false, Confirm = prompt.Text is not null, Prompt = prompt.Text,
            };
        }
        if (FindMeeting(tile.Uses) is { } meeting)
        {
            return tile with
            {
                Label = meeting.Name, Icon = MeetingDefinition.Icon, Accent = MeetingDefinition.Accent, Kind = TileKind.Action,
                OnText = null, OffText = null, EntityId = null, TapService = null, TapEntityId = null, RunsOnPc = true, Confirm = false,
            };
        }
        return null;
    }

    /// <summary>
    /// A layout as the Show draws it: every tile filled in from what it uses, page tiles from the
    /// layout's own pages (<see cref="PageJumps"/>), and tiles using nothing that exists left out.
    /// </summary>
    public PanelLayout Resolve(PanelLayout layout, Func<string, string?>? stateText = null) => layout with
    {
        Pages = layout.Pages
            .Select(p => p with
            {
                Tiles = p.Tiles.Select(t => PageJumps.IsLayoutTile(t.Uses) ? PageJumps.Resolve(t, layout) : Resolve(t, stateText)).OfType<TileDefinition>().ToList(),
            })
            .ToList(),
    };

    /// <summary>Every layout resolved (<see cref="Resolve(PanelLayout, Func{string, string?}?)"/>).</summary>
    public LayoutLibrary Resolve(LayoutLibrary library) => library with
    {
        Layouts = library.Layouts.Select(l => l with { Layout = Resolve(l.Layout) }).ToList(),
    };

    /// <summary>How many tiles use the widget or action, across every layout.</summary>
    public static int TilesUsing(LayoutLibrary library, string id) =>
        library.Layouts.Sum(l => l.Layout.Pages.Sum(p => p.Tiles.Count(t => t.Uses == id)));

    /// <summary>Every layout with the tiles that use <paramref name="id"/> taken off.</summary>
    public static LayoutLibrary WithoutTilesUsing(LayoutLibrary library, string id) => library with
    {
        Layouts = library.Layouts
            .Select(l => l with { Layout = l.Layout with { Pages = l.Layout.Pages.Select(p => p with { Tiles = p.Tiles.Where(t => t.Uses != id).ToList() }).ToList() } })
            .ToList(),
    };

    /// <summary>
    /// A version 1 catalog as version 2. Zoom widgets become the built-in part they showed, switched on;
    /// actions that joined a meeting become meetings, keeping their ids; the action that left becomes
    /// the built-in Leave meeting. Tiles that used a Zoom widget or the leave action use the built-in
    /// instead, where they were. A Home Assistant widget that ran a Zoom action does nothing when tapped.
    /// </summary>
    public (TileCatalog Catalog, LayoutLibrary Library) Upgrade(LayoutLibrary library)
    {
        if (Version >= CurrentVersion) return (this, library);

        var moved = new Dictionary<string, string>(StringComparer.Ordinal);
        var on = new HashSet<ZoomPart>(Zoom);
        foreach (var w in Widgets.Where(w => w.Source == WidgetSource.Zoom))
        {
            var part = w.Zoom is { } shown and not ZoomPart.Leave ? shown : ZoomPart.Microphone;
            on.Add(part);
            moved[w.Id] = ZoomParts.IdOf(part);
        }
        var meetings = Meetings.ToList();
        foreach (var a in Actions)
        {
            if (a.Does == ActionKind.ZoomJoin)
                meetings.Add(new MeetingDefinition { Id = a.Id, Name = a.Name, Link = a.MeetingLink });
            else if (a.Does == ActionKind.ZoomLeave)
            {
                on.Add(ZoomPart.Leave);
                moved[a.Id] = ZoomParts.IdOf(ZoomPart.Leave);
            }
        }
        var zoomActions = Actions.Where(a => a.Does is ActionKind.ZoomJoin or ActionKind.ZoomLeave).Select(a => a.Id).ToHashSet();

        var catalog = this with
        {
            Version = CurrentVersion,
            Widgets = Widgets.Where(w => w.Source != WidgetSource.Zoom)
                .Select(w => (w.ActionId is { } runs && zoomActions.Contains(runs) ? w with { Tap = WidgetTap.Nothing, ActionId = null } : w) with { Source = null, Zoom = null })
                .ToList(),
            Actions = Actions.Where(a => !zoomActions.Contains(a.Id)).Select(a => a with { Does = null, MeetingLink = null }).ToList(),
            Zoom = ZoomParts.All.Select(p => p.Part).Where(on.Contains).ToList(),
            Meetings = meetings,
        };
        var upgraded = library with
        {
            Layouts = library.Layouts
                .Select(l => l with
                {
                    Layout = l.Layout with
                    {
                        Pages = l.Layout.Pages
                            .Select(p => p with { Tiles = p.Tiles.Select(t => t.Uses is { } uses && moved.TryGetValue(uses, out var to) ? t with { Uses = to } : t).ToList() })
                            .ToList(),
                    },
                })
                .ToList(),
        };
        return (catalog, upgraded);
    }

    /// <summary>
    /// Tiles from before the catalog draw what they hold themselves. Each becomes a widget, or an
    /// action for an action tile, linked to nothing in Home Assistant yet; tiles that look the same
    /// share one. Returns null when every tile already uses something.
    /// </summary>
    public (TileCatalog Catalog, LayoutLibrary Library)? Adopt(LayoutLibrary library)
    {
        if (library.Layouts.All(l => l.Layout.Pages.All(p => p.Tiles.All(t => t.Uses is not null)))) return null;

        var catalog = this;
        var made = new Dictionary<(string, string, string, bool), string>();
        string For(TileDefinition tile)
        {
            var isAction = tile.Kind == TileKind.Action;
            var key = (tile.Label.Trim().ToLowerInvariant(), tile.Icon, tile.Accent, isAction);
            if (made.TryGetValue(key, out var existing)) return existing;
            string id;
            if (isAction)
            {
                catalog = catalog.AddAction(tile.Label, out id);
                var added = catalog.FindAction(id)!;
                catalog = catalog with { Actions = catalog.Actions.Select(a => a.Id == id ? added with { Icon = tile.Icon, Accent = tile.Accent } : a).ToList() };
            }
            else
            {
                catalog = catalog.AddWidget(tile.Label, out id);
                var added = catalog.FindWidget(id)!;
                var tap = tile.Kind == TileKind.Toggle ? WidgetTap.Toggle : WidgetTap.Nothing;
                catalog = catalog with { Widgets = catalog.Widgets.Select(w => w.Id == id ? added with { Icon = tile.Icon, Accent = tile.Accent, Tap = tap } : w).ToList() };
            }
            made[key] = id;
            return id;
        }

        var adopted = library with
        {
            Layouts = library.Layouts
                .Select(l => l with
                {
                    Layout = l.Layout with
                    {
                        Pages = l.Layout.Pages
                            .Select(p => p with { Tiles = p.Tiles.Select(t => t.Uses is not null ? t : t with { Uses = For(t) }).ToList() })
                            .ToList(),
                    },
                })
                .ToList(),
        };
        return (catalog, adopted);
    }
}
