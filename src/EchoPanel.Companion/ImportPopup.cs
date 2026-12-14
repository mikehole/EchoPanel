using System.ComponentModel;
using System.Runtime.CompilerServices;
using EchoPanel.Core;
using EchoPanel.Core.HomeAssistant;
using EchoPanel.UI;
using Microsoft.Maui.Controls.Shapes;

namespace EchoPanel.Companion;

/// <summary>
/// Import from Home Assistant: the entities of the kinds ticked, by room and search, each ticked to become a
/// widget or an action. Gives the ones ticked; the page adds them (<see cref="HaImport.Apply"/>).
/// </summary>
public sealed class ImportPopup : Popup<IReadOnlyList<ImportCandidate>>
{
    const string AllRooms = "All rooms";
    const string NoRoom = "No room";

    /// <summary>One entity's row: ticks are kept on the row, so they survive the room and search changing.</summary>
    internal sealed class Row(ImportCandidate candidate) : INotifyPropertyChanged
    {
        bool ticked;

        public ImportCandidate Candidate { get; } = candidate;
        public string Name => Candidate.Entity.Name;
        public string Detail => Candidate.Entity.State is "unavailable" or "unknown" ? $"{Candidate.Entity.EntityId} · {Candidate.Entity.State}" : Candidate.Entity.EntityId;
        public string Room => Candidate.Room ?? "";
        public string Icon => Candidate.Icon;
        public string Becomes => Candidate.AlreadyAdded ? "Already added" : Candidate.Kind switch
        {
            { Makes: ImportMakes.Widget, Tap: WidgetTap.Toggle } => "→ widget, toggles",
            { Makes: ImportMakes.Widget } => "→ widget, shows its state",
            { Service: "button.press" } => "→ action, presses it",
            _ => "→ action, runs it",
        };
        public Color TextColour => Candidate.AlreadyAdded ? Theme.TextMuted : Theme.Text;
        public bool Tickable => !Candidate.AlreadyAdded;

        public bool Ticked
        {
            get => ticked;
            set
            {
                if (ticked == value || (value && !Tickable)) return;
                ticked = value;
                Changed();
                Changed(nameof(Tick));
                Changed(nameof(TickColour));
            }
        }

        public string Tick => ticked ? "checkbox-marked" : "checkbox-blank-outline";
        public Color TickColour => ticked ? Theme.Teal : Theme.TextMuted;

        public event PropertyChangedEventHandler? PropertyChanged;
        void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    static readonly string EmptyText = "Nothing of the kinds ticked here.";

    readonly Label note;
    readonly FlexLayout kinds;
    readonly Picker room;
    readonly Entry search;
    readonly Button tickAll;
    readonly CollectionView list;
    readonly Button import;
    readonly HashSet<string> shownKinds = HaImport.Kinds.Where(k => k.ShownAtFirst).Select(k => k.Domain).ToHashSet();
    List<Row> rows = [];
    bool bulk;

    ImportPopup(View content, Label note, FlexLayout kinds, Picker room, Entry search, Button tickAll, CollectionView list)
        : base("Import from Home Assistant", "home-assistant", content)
    {
        this.note = note;
        this.kinds = kinds;
        this.room = room;
        this.search = search;
        this.tickAll = tickAll;
        this.list = list;
        import = AddButton("Import", () => Close(rows.Where(r => r.Ticked).Select(r => r.Candidate).ToList()));
        import.IsEnabled = false;
        room.SelectedIndexChanged += (_, _) => Show();
        search.TextChanged += (_, _) => Show();
        tickAll.Clicked += (_, _) =>
        {
            bulk = true;
            foreach (var row in Shown()) row.Ticked = true;
            bulk = false;
            Counted();
        };
    }

    async Task Load(HomeAssistantLink ha, TileCatalog catalog)
    {
        try { await LoadOnce(ha, catalog); }
        catch (Exception e) { note.Text = $"Couldn't read Home Assistant: {e.Message}"; note.IsVisible = true; }
    }

    /// <summary>
    /// Lists the entities straight away from the states the companion already has, then, once Home
    /// Assistant's registries are read (or not), lists them again with rooms and without hidden ones,
    /// keeping what was ticked.
    /// </summary>
    async Task LoadOnce(HomeAssistantLink ha, TileCatalog catalog)
    {
        var icons = IconChoices.Index.All.Select(e => e.Icon).ToHashSet(StringComparer.Ordinal);
        List(HaImport.Candidates(ha.States, null, catalog, icons.Contains), rooms: false);
        note.Text = "Reading rooms from Home Assistant…";
        note.IsVisible = true;

        await ha.ReadAgain(); // for what was added in Home Assistant since the companion connected
        var registry = await ha.RegistryAsync();
        List(HaImport.Candidates(ha.States, registry, catalog, icons.Contains), rooms: registry is not null);
        note.Text = registry is null ? "Rooms and hidden entities couldn't be read from Home Assistant, so every entity of these kinds is listed." : "";
        note.IsVisible = note.Text.Length > 0;
    }

    void List(IReadOnlyList<ImportCandidate> candidates, bool rooms)
    {
        var ticked = rows.Where(r => r.Ticked).Select(r => r.Candidate.Entity.EntityId).ToHashSet(StringComparer.Ordinal);
        rows = candidates.Select(c => new Row(c)).ToList();
        bulk = true;
        foreach (var row in rows)
        {
            row.Ticked = ticked.Contains(row.Candidate.Entity.EntityId);
            row.PropertyChanged += (_, e) => { if (!bulk && e.PropertyName == nameof(Row.Ticked)) Counted(); };
        }
        bulk = false;

        var picked = room.SelectedIndex > 0 ? room.Items[room.SelectedIndex] : null;
        room.IsVisible = rooms;
        room.Items.Clear();
        room.Items.Add(AllRooms);
        foreach (var name in rows.Select(r => r.Candidate.Room).OfType<string>().Distinct().Order(StringComparer.CurrentCultureIgnoreCase))
            room.Items.Add(name);
        if (rows.Any(r => r.Candidate.Room is null)) room.Items.Add(NoRoom);
        room.SelectedIndex = picked is null ? 0 : Math.Max(0, room.Items.IndexOf(picked));

        search.IsEnabled = tickAll.IsEnabled = true;
        list.EmptyView = EmptyText;
        Show();
    }

    /// <summary>The rows the kinds ticked, the room and the search let through.</summary>
    IEnumerable<Row> Shown() => Filtered().Where(r => shownKinds.Contains(r.Candidate.Kind.Domain));

    /// <summary>The rows the room and search let through, of any kind.</summary>
    IEnumerable<Row> Filtered()
    {
        var picked = room.SelectedIndex > 0 ? room.Items[room.SelectedIndex] : null;
        var words = (search.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return rows.Where(r =>
            (picked is null || (picked == NoRoom ? r.Candidate.Room is null : r.Candidate.Room == picked)) &&
            words.All(w => r.Name.Contains(w, StringComparison.OrdinalIgnoreCase) || r.Candidate.Entity.EntityId.Contains(w, StringComparison.OrdinalIgnoreCase)));
    }

    void Show()
    {
        list.ItemsSource = Shown().ToList();
        Counted();
    }

    /// <summary>Redraws the kinds with their counts, and Import with how many are ticked.</summary>
    void Counted()
    {
        var counts = Filtered().Where(r => r.Tickable).GroupBy(r => r.Candidate.Kind.Domain).ToDictionary(g => g.Key, g => g.Count());
        kinds.Children.Clear();
        foreach (var kind in HaImport.Kinds) kinds.Children.Add(Chip(kind, counts.GetValueOrDefault(kind.Domain)));
        var ticked = rows.Count(r => r.Ticked);
        import.Text = ticked == 0 ? "Import" : $"Import {ticked}";
        import.IsEnabled = ticked > 0;
    }

    View Chip(ImportKind kind, int count)
    {
        var on = shownKinds.Contains(kind.Domain);
        var chip = new Border
        {
            StrokeThickness = 1,
            Stroke = on ? Theme.Teal : Color.FromArgb("#3A4552"),
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            Padding = new Thickness(8, 3, 12, 3),
            Margin = new Thickness(0, 0, 6, 6),
            Content = new HorizontalStackLayout
            {
                Spacing = 6,
                Children =
                {
                    new IconView { Icon = on ? "checkbox-marked" : "checkbox-blank-outline", Size = 18, Color = on ? Theme.Teal : Theme.TextMuted, VerticalOptions = LayoutOptions.Center },
                    new Label { Text = $"{kind.Label} {count}", FontSize = 13, TextColor = on ? Theme.Text : Theme.TextSecondary, VerticalOptions = LayoutOptions.Center },
                },
            },
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) =>
        {
            if (!shownKinds.Remove(kind.Domain)) shownKinds.Add(kind.Domain);
            else
            {
                bulk = true;
                foreach (var row in rows.Where(r => r.Candidate.Kind == kind)) row.Ticked = false;
                bulk = false;
            }
            Show();
        };
        chip.GestureRecognizers.Add(tap);
        return chip;
    }

    /// <summary>
    /// Opens the import over <paramref name="page"/> and waits for the entities ticked; null when cancelled.
    /// <paramref name="catalog"/> is what is there now, so what it has already shows as Already added.
    /// </summary>
    public static Task<IReadOnlyList<ImportCandidate>?> Choose(ContentPage page, HomeAssistantLink ha, TileCatalog catalog)
    {
        var note = new Label { Text = "Reading Home Assistant…", FontSize = 13, TextColor = Theme.TextMuted };
        var kinds = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap };
        var room = new Picker { WidthRequest = 180, FontSize = 13, TextColor = Theme.Text, IsVisible = false };
        var search = new Entry { Placeholder = "Search by name or entity id", FontSize = 13, TextColor = Theme.Text, PlaceholderColor = Theme.TextMuted, IsEnabled = false };
        var tickAll = new Button
        {
            Text = "Tick all shown", FontSize = 13, Padding = new Thickness(12, 4), MinimumHeightRequest = 32, CornerRadius = 6,
            BackgroundColor = Color.FromArgb("#262D35"), TextColor = Theme.Text, IsEnabled = false,
        };
        var filters = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 8 };
        filters.Add(room, 0);
        filters.Add(search, 1);
        filters.Add(tickAll, 2);

        var list = new CollectionView
        {
            HeightRequest = 400,
            SelectionMode = SelectionMode.None,
            ItemTemplate = new DataTemplate(() =>
            {
                var tick = new IconView { Size = 20, VerticalOptions = LayoutOptions.Center };
                tick.SetBinding(IconView.IconProperty, static (Row r) => r.Tick);
                tick.SetBinding(IconView.ColorProperty, static (Row r) => r.TickColour);
                tick.SetBinding(IsVisibleProperty, static (Row r) => r.Tickable);
                var icon = new IconView { Size = 20, Color = Theme.TextSecondary, VerticalOptions = LayoutOptions.Center };
                icon.SetBinding(IconView.IconProperty, static (Row r) => r.Icon);
                var name = new Label { FontSize = 13, LineBreakMode = LineBreakMode.TailTruncation };
                name.SetBinding(Label.TextProperty, static (Row r) => r.Name);
                name.SetBinding(Label.TextColorProperty, static (Row r) => r.TextColour);
                var detail = new Label { FontSize = 11, TextColor = Theme.TextMuted, LineBreakMode = LineBreakMode.TailTruncation };
                detail.SetBinding(Label.TextProperty, static (Row r) => r.Detail);
                var where = new Label { FontSize = 12, TextColor = Theme.TextSecondary, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
                where.SetBinding(Label.TextProperty, static (Row r) => r.Room);
                var becomes = new Label { FontSize = 12, TextColor = Theme.TextSecondary, VerticalOptions = LayoutOptions.Center };
                becomes.SetBinding(Label.TextProperty, static (Row r) => r.Becomes);

                var row = new Grid
                {
                    ColumnDefinitions = { new(26), new(26), new(GridLength.Star), new(130), new(170) },
                    ColumnSpacing = 8, Padding = new Thickness(6, 4),
                };
                row.Add(tick, 0);
                row.Add(icon, 1);
                row.Add(new VerticalStackLayout { VerticalOptions = LayoutOptions.Center, Children = { name, detail } }, 2);
                row.Add(where, 3);
                row.Add(becomes, 4);
                var tap = new TapGestureRecognizer();
                tap.Tapped += (_, _) =>
                {
                    if (row.BindingContext is not Row r || !r.Tickable) return;
                    r.Ticked = !r.Ticked;
                };
                row.GestureRecognizers.Add(tap);
                return row;
            }),
        };

        var content = new VerticalStackLayout { Spacing = 10, Children = { note, kinds, filters, list } };
        var popup = new ImportPopup(content, note, kinds, room, search, tickAll, list);
        var chosen = popup.Open(page);
        _ = popup.Load(ha, catalog);
        return chosen;
    }
}

