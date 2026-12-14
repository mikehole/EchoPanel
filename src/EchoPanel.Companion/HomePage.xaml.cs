using EchoPanel.Core;
using EchoPanel.Core.Link;
using EchoPanel.UI;
using EchoPanel.UI.Views;

namespace EchoPanel.Companion;

/// <summary>
/// The first screen: each paired Show and whether it is connected, the layouts and which Show draws
/// which, and whether the link to the Shows is working, with what to do when it isn't.
/// </summary>
public partial class HomePage : ContentPage
{
    readonly CompanionHost host = CompanionHost.Instance;
#if WINDOWS
    (Platforms.Windows.FirewallVerdict Verdict, string? Problem)? firewall;
#endif

    public HomePage()
    {
        InitializeComponent();

        host.PanelsChanged += (_, _) => { RefreshShows(); RefreshLayouts(); RefreshConnection(); };
        host.LayoutSaved += (_, _) => { RefreshShows(); RefreshLayouts(); };
        host.CatalogSaved += (_, _) => RefreshLayouts();
        host.Updates.Changed += () => Dispatcher.Dispatch(() => { RefreshUpdate(); RefreshShows(); });
        host.ShowUpdates.Changed += () => Dispatcher.Dispatch(RefreshShows);
        RefreshUpdate();
        RefreshShows();
        RefreshLayouts();
        RefreshConnection();

#if WINDOWS
        // H.NotifyIcon's icon has to be in a page's visual tree, and this is the page shown first.
        Root.Children.Add(Platforms.Windows.TrayIcon.Create());
#endif
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        RefreshShows();
        RefreshLayouts();
        CheckFirewall();
    }

    IReadOnlyList<PanelInfo> Panels => host.Server?.Panels ?? [];

    // ---- A new release

    void RefreshUpdate()
    {
        var updates = host.Updates;
        // A companion that can't update itself (a debug build, say) has nothing to check.
        UpdatesSection.IsVisible = updates.CanUpdateItself;
        CheckLine.Text = EchoPanel.Core.Updates.UpdateCheck.Line(CompanionFiles.Version, updates.Available, updates.CheckedAt,
            updates.Checking, updates.CheckFailed);
        CheckButton.IsEnabled = !updates.Checking && !updates.Busy;
        UpdateBar.IsVisible = updates.Available is not null;
        if (updates.Available is not { } version) return;
        UpdateTitle.Text = $"EchoPanel {version} is available";
        UpdateLine.Text = updates.Busy
            ? "Downloading. The companion restarts when it's ready, then updates your Shows."
            : $"This is {CompanionFiles.Version}. Updating restarts the companion, then updates your Shows.";
        UpdateProblem.Text = updates.Problem;
        UpdateProblem.IsVisible = updates.Problem is not null;
        UpdateButton.IsEnabled = !updates.Busy;
        UpdateButton.Text = updates.Busy ? "Downloading…" : "Update";
        NotesButton.IsVisible = !string.IsNullOrWhiteSpace(updates.Notes);
        UpdateNotes.Text = updates.Notes?.Trim();
    }

    async void OnCheck(object? sender, EventArgs e) => await host.Updates.CheckAsync(CancellationToken.None);

    void OnNotes(object? sender, EventArgs e) => UpdateNotes.IsVisible = !UpdateNotes.IsVisible;

    async void OnUpdate(object? sender, EventArgs e) =>
        await host.Updates.UpdateAsync(host.ShowAssetsForUpdate(), CancellationToken.None);

    // ---- Your Shows

    void RefreshShows()
    {
        var panels = Panels;
        ShowCards.Children.Clear();
        foreach (var panel in panels) ShowCards.Children.Add(Card(panel));
        NoShows.IsVisible = panels.Count == 0 && host.Server is not null;
        // Shows known to be behind this companion, when there's a release of it to install from: a debug
        // companion, or one built and installed locally, has none.
        UpdateAllButton.IsVisible = !CompanionFiles.IsDebug && host.Updates.OwnReleaseExists &&
            panels.Any(p => p.Connected && host.ShowUpdates.IsOutOfDate(p.Id, CompanionFiles.Version));
        UpdateAllButton.IsEnabled = !host.ShowUpdates.Status.Values.Any(s => s.Busy);
    }

    async void OnAddShow(object? sender, EventArgs e)
    {
        PanelsPage.RequestAddShow = true;
        await Shell.Current.GoToAsync("//panels");
    }

    async void OnUpdateAll(object? sender, EventArgs e)
    {
        UpdateAllButton.IsEnabled = false;
        await host.ShowUpdates.UpdateAllAsync(CompanionFiles.Version, CancellationToken.None);
        RefreshShows();
    }

    View Card(PanelInfo panel)
    {
        var status = new Border
        {
            StrokeThickness = 0,
            Padding = new Thickness(8, 2),
            HorizontalOptions = LayoutOptions.Start,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 4 },
            BackgroundColor = panel.Connected ? Theme.Tint(Theme.Teal, 0.22f) : Color.FromArgb("#262D35"),
            Content = new Label
            {
                Text = panel.Connected ? "Connected" : panel.NeedsPairing ? "Needs pairing again" : "Not connected",
                FontSize = 12,
                TextColor = panel.Connected ? Theme.Teal : panel.NeedsPairing ? Theme.Amber : Theme.TextSecondary,
            },
        };

        var settings = new Button { Text = "Settings", Margin = new Thickness(0, 6, 0, 0) };
        settings.Clicked += async (_, _) =>
        {
            PanelsPage.Requested = panel.Id;
            await Shell.Current.GoToAsync("//panels");
        };

        // Spaced by a wrapper: FlexLayout on Windows draws a card's margin on the wrong side.
        var card = new Border
        {
            WidthRequest = 300,
            Padding = new Thickness(18, 16),
            StrokeThickness = 0,
            BackgroundColor = Color.FromArgb("#1E242B"),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 10 },
            Content = new VerticalStackLayout
            {
                Spacing = 8,
                Children =
                {
                    new Label { Text = panel.Name, FontFamily = "OpenSansSemibold", FontSize = 16, TextColor = Theme.Text, LineBreakMode = LineBreakMode.TailTruncation },
                    status,
                    new Label { Text = $"Layout: {host.Layouts.For(panel.Settings.LayoutId).Name}", FontSize = 13, TextColor = Theme.Text },
                    new Label { Text = panel.Connected ? Brightness(panel.Settings) : LastSeen(panel.LastSeen), FontSize = 13, TextColor = Theme.TextSecondary },
                    new Label
                    {
                        Text = host.ShowUpdates.Status.GetValueOrDefault(panel.Id)?.Text,
                        IsVisible = host.ShowUpdates.Status.ContainsKey(panel.Id),
                        FontSize = 12, TextColor = Theme.TextSecondary, LineBreakMode = LineBreakMode.WordWrap,
                    },
                    settings,
                },
            },
        };
        return new ContentView { Padding = new Thickness(0, 0, 16, 16), Content = card };
    }

    static string Brightness(PanelSettings s) =>
        $"Brightness {s.Brightness}%" + (s.NightDimming ? $" · dims {s.NightFrom:HH:mm} to {s.NightTo:HH:mm}" : " · doesn't dim at night");

    static string LastSeen(DateTimeOffset? seen)
    {
        if (seen is not { } at) return "Not seen since the companion started";
        var local = at.ToLocalTime();
        return local.Date == DateTime.Today ? $"Last seen {local:HH:mm}" : $"Last seen {local:d MMM, HH:mm}";
    }

    // ---- Layouts

    void RefreshLayouts()
    {
        var layouts = host.Layouts;
        SavedLine.Text = host.LastSaved is { } at
            ? at.Date == DateTime.Today ? $"Saved {at:HH:mm}" : $"Saved {at:d MMM, HH:mm}"
            : "Not saved yet: this is the sample";
        LayoutRows.Children.Clear();
        foreach (var layout in layouts.Layouts) LayoutRows.Children.Add(LayoutRow(layout, layout.Id == layouts.DefaultId));
    }

    View LayoutRow(NamedLayout named, bool isDefault)
    {
        var layout = named.Layout;
        var pages = layout.Pages.Count;
        var tiles = layout.Pages.Sum(p => p.Tiles.Count);
        var users = host.ShowsUsing(named.Id);
        var problems = LayoutRules.Problems(layout);

        // The panel's own views at 30%: 787×393 is what the Show lays out in.
        var drawn = host.Catalog.Resolve(layout, e => host.HomeAssistant.Entity(e)?.StateText);
        var preview = new PanelView { ReturnHomeAfter = null, BackdropStyle = layout.Backdrop, Pages = PageState.From(drawn, drawn.Ids().ToHashSet()) };
        var frame = new AbsoluteLayout { WidthRequest = 236, HeightRequest = 118, IsClippedToBounds = true };
        var scaled = new Border
        {
            StrokeThickness = 0, AnchorX = 0, AnchorY = 0, Scale = 0.3, InputTransparent = true,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 26 },
            Content = preview,
        };
        AbsoluteLayout.SetLayoutBounds(scaled, new Rect(0, 0, 787, 393));
        frame.Children.Add(scaled);
        var open = new TapGestureRecognizer();
        open.Tapped += (_, _) => OpenDesigner(named.Id);
        frame.GestureRecognizers.Add(open);

        var edit = new Button { Text = "Edit", Margin = new Thickness(0, 4, 0, 0) };
        edit.Clicked += (_, _) => OpenDesigner(named.Id);

        var details = new VerticalStackLayout
        {
            Spacing = 4,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new Label
                {
                    FormattedText = new FormattedString
                    {
                        Spans =
                        {
                            new Span { Text = named.Name, FontFamily = "OpenSansSemibold", FontSize = 15, TextColor = Theme.Text },
                            new Span { Text = isDefault ? "   default, for new Shows" : "", FontSize = 12, TextColor = Theme.TextMuted },
                        },
                    },
                },
                new Label { Text = $"{pages} {(pages == 1 ? "page" : "pages")} · {tiles} {(tiles == 1 ? "tile" : "tiles")}", FontSize = 13, TextColor = Theme.TextSecondary },
                new Label
                {
                    Text = problems.Count > 0 ? string.Join(" ", problems)
                         : users.Count == 0 ? "No Show uses it"
                         : $"On {string.Join(", ", users.Select(u => u.Name))}",
                    FontSize = 13,
                    TextColor = problems.Count > 0 ? Theme.Coral : Theme.TextSecondary,
                },
                edit,
            },
        };

        var row = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 24 };
        row.Add(frame);
        row.Add(details, 1);
        return row;
    }

    static async void OpenDesigner(string layoutId)
    {
        LayoutPage.Requested = layoutId;
        await Shell.Current.GoToAsync("//layout");
    }

    // ---- Connection

    async void CheckFirewall()
    {
#if WINDOWS
        if (host.Server is not { } server) return;
        var port = server.Port;
        firewall = await Task.Run(() => Platforms.Windows.FirewallCheck.Check(port));
        RefreshConnection();
#else
        await Task.CompletedTask;
#endif
    }

    void RefreshConnection()
    {
        if (host.Server is null)
        {
            Listening.Text = "Not listening for Shows";
            ShowProblem(host.LinkProblem ?? "The link to the Shows didn't start.");
            FindHint.IsVisible = false;
            return;
        }

        var connected = Panels.Count(p => p.Connected);
        var line = "Listening for Shows";
        if (connected > 0) line += $" · {connected} connected";
        string? problem = host.LinkProblem;
#if WINDOWS
        if (firewall is { } check)
        {
            if (check.Verdict == Platforms.Windows.FirewallVerdict.Open) line += " · firewall open";
            else if (check.Verdict == Platforms.Windows.FirewallVerdict.Off) line += " · firewall off";
            // A Show that is connected got through, whatever the rules seem to say.
            else if (connected == 0) problem ??= check.Problem;
        }
#endif
        Listening.Text = line;
        ShowProblem(problem);
        FindHint.IsVisible = true;
    }

    void ShowProblem(string? text)
    {
        Problem.Text = text;
        Problem.IsVisible = !string.IsNullOrEmpty(text);
    }
}
