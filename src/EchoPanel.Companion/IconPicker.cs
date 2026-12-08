using System.Collections;
using EchoPanel.UI;

namespace EchoPanel.Companion;

/// <summary>
/// Chooses an icon: a category or a search, the icons in a grid, and a button to take one from a
/// program, shortcut or picture file. Used wherever an icon is chosen, so every icon works everywhere.
/// </summary>
public sealed class IconPicker : ContentView
{
    readonly Picker category = new() { WidthRequest = 210, ItemsSource = IconChoices.Categories.ToList() };
    readonly Entry search = new() { Placeholder = "Search icons, logos and pictures" };
    readonly Label empty = new() { FontSize = 13, TextColor = Theme.TextMuted, IsVisible = false, Margin = new Thickness(2, 8) };
    readonly CollectionView grid;
    bool populating;

    /// <summary>An icon was picked: what a tile, page or catalog entry stores for it.</summary>
    public event EventHandler<string>? Picked;

    /// <summary>How many icons to a row.</summary>
    public int Span { get => layout.Span; set => layout.Span = value; }

    /// <summary>The height of the grid of icons, which scrolls.</summary>
    public double GridHeight { get => grid.HeightRequest; set => grid.HeightRequest = value; }

    readonly GridItemsLayout layout = new(10, ItemsLayoutOrientation.Vertical);

    public IconPicker()
    {
        grid = new CollectionView
        {
            HeightRequest = 190,
            SelectionMode = SelectionMode.Single,
            ItemsLayout = layout,
            ItemTemplate = new DataTemplate(() =>
            {
                var icon = new IconView { Size = 26, Color = Theme.Text, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
                icon.SetBinding(IconView.IconProperty, static (IconChoice c) => c.Icon);
                var cell = new Grid { HeightRequest = 42, Children = { icon } };
                cell.SetBinding(ToolTipProperties.TextProperty, static (IconChoice c) => c.Name);
                return cell;
            }),
        };
        grid.SelectionChanged += OnSelected;

        var fromFile = new Button { Text = "From an app or file…" };
        ToolTipProperties.SetText(fromFile, "Use a program's or shortcut's own icon, or a picture file");
        fromFile.Clicked += OnFromFile;

        category.SelectedIndexChanged += (_, _) =>
        {
            if (populating) return;
            populating = true;
            search.Text = "";
            populating = false;
            Show();
        };
        search.TextChanged += (_, _) => { if (!populating) Show(); };

        var top = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 6 };
        top.Add(category, 0);
        top.Add(search, 1);
        top.Add(fromFile, 2);
        Content = new VerticalStackLayout { Spacing = 6, Children = { top, empty, grid } };

        populating = true;
        category.SelectedIndex = 0;
        populating = false;
        Show();
    }

    /// <summary>Back to the suggested icons and an empty search, as when a different thing's icon is to be chosen.</summary>
    public void Reset()
    {
        populating = true;
        category.SelectedIndex = 0;
        search.Text = "";
        populating = false;
        Show();
    }

    void Show()
    {
        var query = search.Text ?? "";
        var chosen = category.SelectedItem as string ?? IconChoices.Suggested;
        IEnumerable items = query.Trim().Length > 0 ? IconChoices.Find(query)
            : chosen == IconChoices.Apps ? IconChoices.StartMenuApps(Dispatcher)
            : IconChoices.In(chosen);
        populating = true;
        grid.SelectedItem = null;
        grid.ItemsSource = items;
        populating = false;
        var none = items is ICollection { Count: 0 } && chosen != IconChoices.Apps;
        empty.IsVisible = none;
        empty.Text = query.Trim().Length > 0 ? "Nothing found." : chosen == IconChoices.Pictures
            ? "No pictures yet: pick one from Apps on this PC, or use From an app or file."
            : "";
    }

    void OnSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (populating || e.CurrentSelection.FirstOrDefault() is not IconChoice choice) return;
        populating = true;
        grid.SelectedItem = null;
        populating = false;
        Picked?.Invoke(this, IconChoices.Keep(choice.Icon));
    }

    async void OnFromFile(object? sender, EventArgs e)
    {
        var types = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
        {
            [DevicePlatform.WinUI] = [".exe", ".lnk", ".png", ".jpg", ".jpeg", ".ico", ".bmp", ".gif"],
        });
        var file = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "A program, shortcut or picture", FileTypes = types });
        if (file is null) return;
        if (await IconChoices.FromFile(file.FullPath) is { } icon) Picked?.Invoke(this, icon);
        else if (Window?.Page is { } page) await page.DisplayAlertAsync("No icon", $"Windows couldn't draw an icon for {file.FileName}.", "OK");
    }
}
