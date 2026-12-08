using EchoPanel.Core;
using EchoPanel.Core.HomeAssistant;
using EchoPanel.UI;

namespace EchoPanel.Companion;

/// <summary>
/// Where tiles are defined: widgets, which show one entity and can do something when tapped, and
/// actions, which call one service. Each is used by any number of tiles in any layout, and every
/// change is saved at once (a name, after a pause in typing) and sent to the Shows it changes.
/// </summary>
public partial class ActionsPage : ContentPage
{
    /// <summary>The widget or action to open when the page next appears, set by the layout designer.</summary>
    public static string? Requested { get; set; }

    /// <summary>The services an action is likeliest to want, first match wins.</summary>
    static readonly string[] PreferredServices = ["turn_on", "toggle", "press", "trigger", "open_cover", "lock"];

    static readonly string[] WidgetDomains =
        ["light", "switch", "fan", "climate", "cover", "lock", "media_player", "sensor", "binary_sensor", "input_boolean", "vacuum"];
    static readonly string[] ActionDomains = ["scene", "script", "button", "input_button", "automation"];

    readonly CompanionHost host = CompanionHost.Instance;
    readonly IDispatcherTimer saveTimer;
    TileCatalog? draft;   // typing not saved yet
    string? selectedId;
    bool populating;

    public ActionsPage()
    {
        InitializeComponent();
        saveTimer = Dispatcher.CreateTimer();
        saveTimer.Interval = TimeSpan.FromMilliseconds(500);
        saveTimer.IsRepeating = false;
        saveTimer.Tick += (_, _) => Flush();

        host.HomeAssistant.Changed += (_, _) => { RefreshList(); RefreshEditor(); };
        host.LayoutSaved += (_, _) => RefreshList();
        selectedId = host.Catalog.Widgets.FirstOrDefault()?.Id ?? host.Catalog.Actions.FirstOrDefault()?.Id;
        RefreshList();
        RefreshEditor();
        ShowIcons("");
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (Requested is { } id && Catalog.Contains(id)) selectedId = id;
        Requested = null;
        RefreshList();
        RefreshEditor();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        Flush();
    }

    TileCatalog Catalog => draft ?? host.Catalog;
    WidgetDefinition? Widget => Catalog.FindWidget(selectedId);
    ActionDefinition? Action => Catalog.FindAction(selectedId);
    HomeAssistantLink Ha => host.HomeAssistant;

    // ---- Saving

    /// <summary>Takes a change; <paramref name="soon"/> waits for a pause, as typing does.</summary>
    void Change(TileCatalog next, bool soon = false)
    {
        draft = next;
        if (soon) { saveTimer.Stop(); saveTimer.Start(); }
        else Flush();
    }

    void Flush()
    {
        saveTimer.Stop();
        if (draft is not { } next) return;
        draft = null;
        Status.Text = host.SaveCatalog(next);
        RefreshList();
        RefreshPreview();
    }

    // ---- The list

    void RefreshList()
    {
        var catalog = Catalog;
        List.Children.Clear();
        if (catalog.Widgets.Count > 0) List.Children.Add(Heading("Widgets"));
        foreach (var w in catalog.Widgets)
            List.Children.Add(Row(w.Id, w.Name, w.EntityId ?? "Not linked yet"));
        if (catalog.Actions.Count > 0) List.Children.Add(Heading("Actions"));
        foreach (var a in catalog.Actions)
            List.Children.Add(Row(a.Id, a.Name, a.Service is { } s && a.EntityId is { } e ? $"{s} · {e}" : "Not linked yet"));
        Nothing.IsVisible = catalog.IsEmpty;
    }

    static Label Heading(string text) => new()
    {
        Text = text, FontFamily = "OpenSansSemibold", FontSize = 13, TextColor = Theme.TextSecondary, Margin = new Thickness(4, 10, 0, 2),
    };

    View Row(string id, string name, string detail)
    {
        var tiles = TileCatalog.TilesUsing(host.Layouts, id);
        var row = new Border
        {
            StrokeThickness = 0,
            Padding = new Thickness(10, 7),
            BackgroundColor = id == selectedId ? Color.FromArgb("#2C3540") : Colors.Transparent,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 },
            Content = new VerticalStackLayout
            {
                Children =
                {
                    new Label { Text = name, FontSize = 14, TextColor = Theme.Text, LineBreakMode = LineBreakMode.TailTruncation },
                    new Label
                    {
                        Text = $"{detail} · {(tiles == 0 ? "on no tile" : tiles == 1 ? "on 1 tile" : $"on {tiles} tiles")}",
                        FontSize = 11, TextColor = Theme.TextMuted, LineBreakMode = LineBreakMode.TailTruncation,
                    },
                },
            },
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => Select(id);
        row.GestureRecognizers.Add(tap);
        return row;
    }

    void Select(string id)
    {
        Flush();
        selectedId = id;
        Status.Text = "";
        EntitySearch.Text = "";
        RefreshList();
        RefreshEditor();
    }

    void OnAddWidget(object? sender, EventArgs e)
    {
        Flush();
        Change(Catalog.AddWidget("New widget", out var id));
        Select(id);
        NameEntry.Focus();
    }

    void OnAddAction(object? sender, EventArgs e)
    {
        Flush();
        Change(Catalog.AddAction("New action", out var id));
        Select(id);
        NameEntry.Focus();
    }

    // ---- The editor

    void RefreshEditor()
    {
        var widget = Widget;
        var action = Action;
        EditorScroll.IsVisible = widget is not null || action is not null;
        if (widget is null && action is null) return;

        populating = true;
        var name = widget?.Name ?? action!.Name;
        if (NameEntry.Text != name && !NameEntry.IsFocused) NameEntry.Text = name;
        populating = false;

        KindLine.Text = widget is not null ? "Widget: shows one thing, and can do something when tapped" : "Action: does one thing";
        EntityCaption.Text = widget is not null ? "Shows" : "Acts on";
        var entityId = widget?.EntityId ?? action?.EntityId;
        EntityLine.Text = entityId is null
            ? "Nothing chosen yet"
            : Ha.Entity(entityId) is { } entity ? $"{entity.Name} · {entity.EntityId} · {entity.StateText}" : entityId;

        var connected = Ha.Status == HomeAssistantLink.State.Connected;
        NotConnected.IsVisible = !connected;
        EntityChooser.IsVisible = connected;
        EntitySearch.Placeholder = $"Search {Ha.States.Count} entities";
        ShowEntities(EntitySearch.Text ?? "");

        ServiceField.IsVisible = action is not null;
        TapField.IsVisible = widget is not null;
        if (action is not null) RefreshServices(action);
        if (widget is not null) RefreshTap(widget);

        RefreshSwatches(widget?.Accent ?? action!.Accent);
        IconCaption.Text = $"Icon: {widget?.Icon ?? action!.Icon}";
        var tiles = TileCatalog.TilesUsing(host.Layouts, selectedId!);
        UsedOn.Text = tiles == 0 ? "Not on any tile yet: add it to a layout in Layout." : tiles == 1 ? "On 1 tile." : $"On {tiles} tiles.";
        RefreshPreview();
    }

    void RefreshPreview()
    {
        if (selectedId is null) return;
        var tile = Catalog.Resolve(new TileDefinition { Id = "preview", Label = "", Icon = "", Uses = selectedId }, e => Ha.Entity(e)?.StateText);
        if (tile is null) return;
        var entityId = Widget?.EntityId;
        PreviewTile.BindingContext = new TileState(tile) { IsOn = Ha.Entity(entityId)?.State == "on" };
        PreviewNote.Text = Widget is { EntityId: not null }
            ? "With its state as Home Assistant has it now. The Show draws it this way once it is linked to Home Assistant."
            : "";
    }

    void OnNameChanged(object? sender, TextChangedEventArgs e)
    {
        if (populating || string.IsNullOrWhiteSpace(e.NewTextValue)) return;
        var name = e.NewTextValue;
        if (Widget is { } w) Change(Catalog.Replace(w with { Name = name }), soon: true);
        else if (Action is { } a) Change(Catalog.Replace(a with { Name = name }), soon: true);
    }

    // ---- Entities

    void OnGoToHomeAssistant(object? sender, EventArgs e) => _ = Shell.Current.GoToAsync("//homeassistant");

    void OnEntitySearchChanged(object? sender, TextChangedEventArgs e) => ShowEntities(e.NewTextValue ?? "");

    void ShowEntities(string query)
    {
        var words = query.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        IEnumerable<HaEntity> found = Ha.States;
        if (words.Length > 0)
            found = found.Where(en => words.All(w => en.Name.Contains(w, StringComparison.OrdinalIgnoreCase) || en.EntityId.Contains(w, StringComparison.OrdinalIgnoreCase)));
        else
            // Before anything is typed, what a tile most often shows or runs comes first: the
            // entity list is in name order, and starts with backups and updates otherwise.
            found = found.OrderBy(en => Array.IndexOf(Action is not null ? ActionDomains : WidgetDomains, en.Domain) is var i and >= 0 ? i : int.MaxValue);
        populating = true;
        EntityResults.SelectedItem = null;
        EntityResults.ItemsSource = found.Take(80).ToList();
        populating = false;
    }

    void OnEntityPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (populating || e.CurrentSelection.FirstOrDefault() is not HaEntity entity) return;
        var services = Ha.ServicesFor(entity.EntityId);
        // A name nobody has chosen yet ("New widget", or "New tile" from before the catalog) takes the entity's.
        var named = (string current) => current.StartsWith("New ", StringComparison.Ordinal) ? entity.Name : current;
        if (Widget is { } w)
        {
            // A first entity names the widget, and one that can be toggled is toggled by a tap.
            var tap = w.EntityId is null && w.Tap == WidgetTap.Nothing && services.Contains("toggle") ? WidgetTap.Toggle : w.Tap;
            if (tap == WidgetTap.Toggle && services.Count > 0 && !services.Contains("toggle")) tap = WidgetTap.Nothing;
            Change(Catalog.Replace(w with { EntityId = entity.EntityId, Name = named(w.Name), Tap = tap }));
        }
        else if (Action is { } a)
        {
            var service = PreferredServices.FirstOrDefault(services.Contains) ?? services.FirstOrDefault();
            Change(Catalog.Replace(a with
            {
                EntityId = entity.EntityId,
                Name = named(a.Name),
                Service = service is null ? null : $"{entity.Domain}.{service}",
            }));
        }
        populating = true;
        EntityResults.SelectedItem = null;
        populating = false;
        RefreshEditor();
    }

    // ---- An action's service

    void RefreshServices(ActionDefinition action)
    {
        var domain = action.EntityId?.Split('.')[0];
        var names = Ha.ServicesFor(action.EntityId).Select(s => $"{domain}.{s}").ToList();
        if (action.Service is { } current && !names.Contains(current)) names.Insert(0, current);
        populating = true;
        ServicePicker.ItemsSource = names;
        ServicePicker.SelectedIndex = action.Service is null ? -1 : names.IndexOf(action.Service);
        ServicePicker.IsEnabled = names.Count > 0;
        populating = false;
    }

    void OnServicePicked(object? sender, EventArgs e)
    {
        if (populating || Action is not { } a || ServicePicker.SelectedItem is not string service) return;
        Change(Catalog.Replace(a with { Service = service }));
    }

    // ---- A widget's tap

    void RefreshTap(WidgetDefinition widget)
    {
        var services = Ha.ServicesFor(widget.EntityId);
        // Unknown until connected: then nothing is ruled out.
        var canToggle = widget.EntityId is not null && (Ha.Services.Count == 0 || services.Contains("toggle"));
        TapToggle.IsEnabled = canToggle || widget.Tap == WidgetTap.Toggle;
        TapAction.IsEnabled = Catalog.Actions.Count > 0;
        foreach (var (button, tap) in new[] { (TapNothing, WidgetTap.Nothing), (TapToggle, WidgetTap.Toggle), (TapAction, WidgetTap.RunAction) })
            button.BackgroundColor = widget.Tap == tap ? Color.FromArgb("#1F4F5C") : Color.FromArgb("#262D35");

        TapNote.Text = widget.EntityId is null ? "Choose what it shows first to toggle it."
            : !canToggle ? $"{Ha.Entity(widget.EntityId)?.Name ?? widget.EntityId} can't be toggled."
            : Catalog.Actions.Count == 0 ? "Make an action to run one from here."
            : "";
        TapNote.IsVisible = TapNote.Text.Length > 0;

        TapActionPicker.IsVisible = widget.Tap == WidgetTap.RunAction;
        populating = true;
        TapActionPicker.ItemsSource = Catalog.Actions.Select(a => a.Name).ToList();
        TapActionPicker.SelectedIndex = Catalog.Actions.ToList().FindIndex(a => a.Id == widget.ActionId);
        populating = false;
    }

    void OnTapNothing(object? sender, EventArgs e) => SetTap(WidgetTap.Nothing);
    void OnTapToggle(object? sender, EventArgs e) => SetTap(WidgetTap.Toggle);

    void OnTapAction(object? sender, EventArgs e)
    {
        if (Widget is not { } w || Catalog.Actions.Count == 0) return;
        Change(Catalog.Replace(w with { Tap = WidgetTap.RunAction, ActionId = w.ActionId ?? Catalog.Actions[0].Id }));
        RefreshEditor();
    }

    void SetTap(WidgetTap tap)
    {
        if (Widget is not { } w) return;
        Change(Catalog.Replace(w with { Tap = tap, ActionId = null }));
        RefreshEditor();
    }

    void OnTapActionPicked(object? sender, EventArgs e)
    {
        if (populating || Widget is not { } w || TapActionPicker.SelectedIndex < 0) return;
        Change(Catalog.Replace(w with { Tap = WidgetTap.RunAction, ActionId = Catalog.Actions[TapActionPicker.SelectedIndex].Id }));
    }

    // ---- Looks

    void RefreshSwatches(string selected)
    {
        AccentSwatches.Children.Clear();
        foreach (var name in Accents.All)
        {
            var swatch = new Border
            {
                WidthRequest = 30, HeightRequest = 30,
                BackgroundColor = Theme.Accent(name),
                Stroke = name == selected ? Theme.Text : Colors.Transparent,
                StrokeThickness = 3,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.Ellipse(),
            };
            ToolTipProperties.SetText(swatch, name);
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) =>
            {
                if (Widget is { } w) Change(Catalog.Replace(w with { Accent = name }));
                else if (Action is { } a) Change(Catalog.Replace(a with { Accent = name }));
                RefreshSwatches(name);
            };
            swatch.GestureRecognizers.Add(tap);
            AccentSwatches.Children.Add(swatch);
        }
    }

    void OnIconSearchChanged(object? sender, TextChangedEventArgs e) => ShowIcons(e.NewTextValue ?? "");

    void ShowIcons(string query)
    {
        populating = true;
        IconResults.SelectedItem = null;
        IconResults.ItemsSource = IconChoices.Find(query);
        populating = false;
    }

    void OnIconPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (populating || e.CurrentSelection.FirstOrDefault() is not string icon) return;
        if (Widget is { } w) Change(Catalog.Replace(w with { Icon = icon }));
        else if (Action is { } a) Change(Catalog.Replace(a with { Icon = icon }));
        IconCaption.Text = $"Icon: {icon}";
        populating = true;
        IconResults.SelectedItem = null;
        populating = false;
    }

    // ---- Deleting

    async void OnDelete(object? sender, EventArgs e)
    {
        if (selectedId is not { } id) return;
        Flush();
        var name = Catalog.NameOf(id);
        var tiles = TileCatalog.TilesUsing(host.Layouts, id);
        var tapping = Catalog.Widgets.Where(w => w.ActionId == id).Select(w => w.Name).ToList();
        var consequences = string.Join(" ", new[]
        {
            tiles == 0 ? null : tiles == 1 ? "Its tile is taken off its layout." : $"Its {tiles} tiles are taken off their layouts.",
            tapping.Count == 0 ? null : $"{string.Join(", ", tapping)} will do nothing when tapped.",
        }.OfType<string>());
        if (!await DisplayAlertAsync("Delete", $"Delete “{name}”? {consequences} This can't be undone.".Replace("  ", " "), "Delete", "Cancel"))
            return;

        var layouts = tiles == 0 ? null : TileCatalog.WithoutTilesUsing(host.Layouts, id);
        Status.Text = host.SaveCatalog(Catalog.Delete(id), layouts);
        selectedId = host.Catalog.Widgets.FirstOrDefault()?.Id ?? host.Catalog.Actions.FirstOrDefault()?.Id;
        RefreshList();
        RefreshEditor();
    }
}
