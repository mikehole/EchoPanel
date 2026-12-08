using System.Collections.Specialized;
using EchoPanel.UI;

namespace EchoPanel.Companion;

/// <summary>
/// Chooses one of the apps on the PC, as Start lists them, Store apps among them: a search and the apps
/// with their own icons, filling in as the icons are drawn.
/// </summary>
public sealed class AppPopup : Popup<PcAppChoice>
{
    readonly Entry search;
    readonly CollectionView list;
    readonly Label note;
    readonly System.Collections.ObjectModel.ObservableCollection<PcAppChoice> apps;
    bool clearing;

    AppPopup(string title, View content, Entry search, CollectionView list, Label note) : base(title, "apps", content)
    {
        this.search = search;
        this.list = list;
        this.note = note;
        apps = IconChoices.AppsOnPc(Dispatcher);
        search.TextChanged += (_, _) => Show();
        list.SelectionChanged += (_, e) =>
        {
            if (!clearing && e.CurrentSelection.FirstOrDefault() is PcAppChoice app) Close(app);
        };
        // While the icons are still being drawn, a search is run again as more apps arrive.
        apps.CollectionChanged += OnMoreApps;
        Unloaded += (_, _) => apps.CollectionChanged -= OnMoreApps;
        Show();
        Loaded += (_, _) => search.Focus();
    }

    void OnMoreApps(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(search.Text)) Show();
        else ShowNote();
    }

    void Show()
    {
        var words = (search.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        clearing = true;
        list.SelectedItem = null;
        list.ItemsSource = words.Length == 0 ? apps
            : apps.Where(a => words.All(w => a.Name.Contains(w, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(a => a.Name.StartsWith(words[0], StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ToList();
        clearing = false;
        ShowNote();
    }

    void ShowNote()
    {
        var shown = list.ItemsSource is ICollection<PcAppChoice> c ? c.Count : 0;
        note.Text = apps.Count == 0 ? "Finding the apps on this PC…"
            : shown == 0 ? "No app by that name. Browse… opens anything else: a program, file or folder."
            : "";
        note.IsVisible = note.Text.Length > 0;
    }

    /// <summary>Opens the list over <paramref name="page"/> and waits for the app chosen; null when cancelled.</summary>
    public static Task<PcAppChoice?> Choose(ContentPage page, string title)
    {
        var search = new Entry { Placeholder = "Search the apps on this PC" };
        var note = new Label { FontSize = 13, TextColor = Theme.TextMuted, Margin = new Thickness(2, 4) };
        var list = new CollectionView
        {
            HeightRequest = 420,
            SelectionMode = SelectionMode.Single,
            ItemsLayout = new GridItemsLayout(3, ItemsLayoutOrientation.Vertical) { HorizontalItemSpacing = 4, VerticalItemSpacing = 2 },
            ItemTemplate = new DataTemplate(() =>
            {
                var icon = new IconView { Size = 28, VerticalOptions = LayoutOptions.Center };
                icon.SetBinding(IconView.IconProperty, static (PcAppChoice a) => a.Icon);
                var name = new Label { FontSize = 13, TextColor = Theme.Text, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
                name.SetBinding(Label.TextProperty, static (PcAppChoice a) => a.Name);
                var row = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 10, Padding = new Thickness(8, 6), Children = { icon } };
                row.Add(name, 1);
                row.SetBinding(ToolTipProperties.TextProperty, static (PcAppChoice a) => a.Name);
                return row;
            }),
        };
        var content = new VerticalStackLayout { Spacing = 6, Children = { search, note, list } };
        return new AppPopup(title, content, search, list, note).Open(page);
    }
}
