using System.ComponentModel;
using EchoPanel.Core;
using EchoPanel.Core.Link;
using EchoPanel.Core.Weather;
using EchoPanel.UI;

namespace EchoPanel.Companion;

/// <summary>The Shows paired with this PC, and the settings of the one selected, edited live.</summary>
public partial class PanelsPage : ContentPage
{
    static readonly string[] ReturnHomeNames = ["Never", "After 30 seconds", "After 1 minute", "After 2 minutes", "After 5 minutes", "After 10 minutes"];
    static readonly string[] ClockNames = ["24-hour (21:05)", "12-hour (9:05)"];
    static readonly string[] UnitNames = ["Celsius (°C)", "Fahrenheit (°F)"];

    /// <summary>The Show to select when the page next appears, set by Home's Settings buttons.</summary>
    public static string? Requested { get; set; }

    /// <summary>Open on Add a Show when the page next appears, set by Home's Add a Show button.</summary>
    public static bool RequestAddShow { get; set; }

    /// <summary>The right-hand column shows Add a Show rather than a Show's settings.</summary>
    bool addingShow;

    readonly CompanionHost host = CompanionHost.Instance;
    readonly IDispatcherTimer sendTimer;
    readonly OpenMeteo weatherSource = new(new HttpClient { Timeout = TimeSpan.FromSeconds(15) });
    string? selectedId;
    bool populating;
    /// <summary>The selected Show's weather place as edited here; it has no control of its own to read back.</summary>
    WeatherPlace? weatherPlace;

    public PanelsPage()
    {
        InitializeComponent();

        // Sliders report every step; wait for them to settle before saving and sending.
        sendTimer = Dispatcher.CreateTimer();
        sendTimer.Interval = TimeSpan.FromMilliseconds(150);
        sendTimer.IsRepeating = false;
        sendTimer.Tick += (_, _) => Send();

        ReturnHomePicker.ItemsSource = ReturnHomeNames;
        ClockPicker.ItemsSource = ClockNames;
        UnitPicker.ItemsSource = UnitNames;

        host.PanelsChanged += (_, _) => Refresh();
        host.ShowUpdates.Changed += () => Dispatcher.Dispatch(RefreshApp);
        host.ShowInstaller.Changed += () => Dispatcher.Dispatch(RefreshAddShow);
        host.LayoutSaved += (_, _) => FillLayoutPicker();
        FillLayoutPicker();
        Refresh();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        // With no Show paired yet, adding one is all there is to do here.
        if (RequestAddShow || Panels.Count == 0)
        {
            RequestAddShow = false;
            OpenAddShow();
            return;
        }
        if (Requested is not { } id) return;
        Requested = null;
        if (Panels.All(p => p.Id != id) || id == selectedId && !addingShow) return;
        if (sendTimer.IsRunning) Send();
        selectedId = id;
        addingShow = false;
        LoadEditor();
        Refresh();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (host.ShowInstaller.Searching) host.ShowInstaller.StopSearch();
    }

    IReadOnlyList<PanelInfo> Panels => host.Server?.Panels ?? [];
    PanelInfo? Selected => Panels.FirstOrDefault(p => p.Id == selectedId);

    void Refresh()
    {
        var panels = Panels;
        if (selectedId is null || panels.All(p => p.Id != selectedId))
        {
            selectedId = panels.FirstOrDefault()?.Id;
            LoadEditor();
        }

        PanelList.Children.Clear();
        foreach (var panel in panels)
        {
            var row = new Border
            {
                StrokeThickness = 0,
                Padding = new Thickness(12, 8),
                BackgroundColor = panel.Id == selectedId && !addingShow ? Color.FromArgb("#2C3540") : Colors.Transparent,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 },
                Content = new VerticalStackLayout
                {
                    Spacing = 2,
                    Children =
                    {
                        new Label { Text = panel.Name, FontSize = 14, TextColor = Theme.Text },
                        ConnectionLabel(panel, 11),
                    },
                },
            };
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) =>
            {
                if (sendTimer.IsRunning) Send();
                if (addingShow && host.ShowInstaller.Searching) host.ShowInstaller.StopSearch();
                addingShow = false;
                selectedId = panel.Id;
                LoadEditor();
                Refresh();
            };
            row.GestureRecognizers.Add(tap);
            PanelList.Children.Add(row);
        }

        if (host.Server is null)
            NoPanel.Text = host.LinkProblem ?? "The link to the panels isn't running.";
        else if (panels.Count == 0)
            NoPanel.Text = "No Show is paired with this PC yet.";
        Editor.IsVisible = !addingShow && Selected is not null;
        NoPanel.IsVisible = !addingShow && Selected is null;
        AddShow.IsVisible = addingShow;
        AddShowButton.IsEnabled = !addingShow;

        if (Selected is { } selected)
        {
            var label = ConnectionLabel(selected, 12);
            Connection.Text = label.Text;
            Connection.TextColor = label.TextColor;
        }
        RefreshApp();
    }

    // ---- Add a Show

    void OpenAddShow()
    {
        if (sendTimer.IsRunning) Send();
        addingShow = true;
        Refresh();
        RefreshAddShow();
        _ = host.ShowInstaller.SearchAsync();
    }

    void OnAddShow(object? sender, EventArgs e) => OpenAddShow();

    void OnSearchAgain(object? sender, EventArgs e) => _ = host.ShowInstaller.SearchAsync();

    void RefreshAddShow()
    {
        var installer = host.ShowInstaller;
        var found = installer.Found;
        SearchingLabel.IsVisible = installer.Searching;
        NothingFound.IsVisible = !installer.Searching && found.Count == 0;
        FoundList.Children.Clear();
        foreach (var device in found) FoundList.Children.Add(FoundRow(device, !installer.Busy));
        TypedInstallButton.IsEnabled = !installer.Busy;
        InstallStatus.Text = installer.Status;
        InstallStatus.IsVisible = installer.Status is not null;
    }

    View FoundRow(FoundDevice device, bool canInstall)
    {
        var title = !device.Allowed ? "Android device"
            : device.Kind switch
            {
                Core.Updates.DeviceKind.EchoShow5 => "Echo Show 5",
                Core.Updates.DeviceKind.Emulator => "Android emulator",
                _ => $"{device.Model ?? "Android device"} · not an Echo Show 5",
            };
        var detail = device.Address + (device.Port == Core.Updates.ShowInstallPlan.DefaultPort ? "" : $":{device.Port}") +
            (device.PairedAlready ? " · Paired already" : "") +
            (device.Allowed ? "" : " · asks to allow this PC when chosen");
        var install = new Button { Text = "Install", IsEnabled = canInstall, VerticalOptions = LayoutOptions.Center };
        install.Clicked += (_, _) => Install(device.Address, device.Port);
        return new Border
        {
            StrokeThickness = 0,
            Padding = new Thickness(12, 8),
            BackgroundColor = Color.FromArgb("#1E242B"),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 },
            Content = new Grid
            {
                ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                Children =
                {
                    new VerticalStackLayout
                    {
                        Spacing = 2,
                        Children =
                        {
                            new Label { Text = title, FontSize = 14, TextColor = Theme.Text },
                            new Label { Text = detail, FontSize = 11, TextColor = Theme.TextSecondary },
                        },
                    },
                    Placed(install, column: 1),
                },
            },
        };
    }

    static View Placed(View view, int column)
    {
        Grid.SetColumn(view, column);
        return view;
    }

    void OnInstallTyped(object? sender, EventArgs e)
    {
        if (!Core.Updates.ShowInstallPlan.TryParseTarget(TypedAddress.Text ?? "", TypedPort.Text ?? "", out var address, out var port, out var problem))
        {
            TypedProblem.Text = problem;
            TypedProblem.IsVisible = true;
            return;
        }
        TypedProblem.IsVisible = false;
        Install(address, port);
    }

    void Install(string address, int port)
    {
        if (host.ShowInstaller.Busy) return;
        if (host.ShowInstaller.Searching) host.ShowInstaller.StopSearch();
        _ = host.ShowInstaller.InstallAsync(address, port,
            (title, text, accept) => Dispatcher.DispatchAsync(() => DisplayAlertAsync(title, text, accept, "Cancel")),
            CancellationToken.None);
    }

    // ---- EchoPanel on the Show

    void RefreshApp()
    {
        if (Selected is not { } panel) return;
        var updates = host.ShowUpdates;
        AppVersion.Text = updates.InstalledBuild(panel.Id) is { } build
            ? $"Build {build}" + (CompanionFiles.IsDebug || !host.Updates.OwnReleaseExists ? ""
                : build < CompanionFiles.Version.Build ? $" · this PC has {CompanionFiles.Version}" : " · up to date")
            : "Version not read yet: Update reads it, and updates it if it's older";
        var status = updates.Status.GetValueOrDefault(panel.Id);
        AppStatus.Text = status?.Text;
        AppStatus.IsVisible = status is not null;
        AppUpdateButton.IsEnabled = panel.Connected && status?.Busy != true;
        if (!AdbPortEntry.IsFocused) AdbPortEntry.Text = updates.AdbPort(panel.Id).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    async void OnAppUpdate(object? sender, EventArgs e)
    {
        if (Selected is not { } panel) return;
        // A port typed and not yet left counts.
        if (int.TryParse(AdbPortEntry.Text, out var port)) host.ShowUpdates.SetAdbPort(panel.Id, port);
        AppUpdateButton.IsEnabled = false;
        if (await host.ShowTargetAsync(CancellationToken.None) is not { } target)
        {
            AppStatus.Text = "No release of EchoPanel found to update from.";
            AppStatus.IsVisible = true;
            AppUpdateButton.IsEnabled = true;
            return;
        }
        await host.ShowUpdates.UpdateAsync(panel.Id, target, CancellationToken.None, byHand: true);
    }

    void OnAdbPort(object? sender, EventArgs e)
    {
        if (Selected is { } panel && int.TryParse(AdbPortEntry.Text, out var port)) host.ShowUpdates.SetAdbPort(panel.Id, port);
        RefreshApp();
    }

    static Label ConnectionLabel(PanelInfo panel, double size) => new()
    {
        Text = panel.Connected ? $"Connected · {panel.Address}"
            : panel.NeedsPairing ? "Needs pairing again · the link is now encrypted; pair from the Show"
            : "Not connected · it gets changes when it next connects",
        FontSize = size,
        TextColor = panel.Connected ? Theme.Teal : panel.NeedsPairing ? Theme.Amber : Theme.TextMuted,
    };

    /// <summary>The layouts by name, the selected Show's chosen; kept current as layouts are added, renamed or deleted.</summary>
    void FillLayoutPicker()
    {
        var layouts = host.Layouts;
        populating = true;
        LayoutPicker.ItemsSource = layouts.Layouts.Select(l => l.Id == layouts.DefaultId ? $"{l.Name} (default)" : l.Name).ToList();
        LayoutPicker.SelectedIndex = Selected is { } panel ? layouts.Layouts.ToList().IndexOf(layouts.For(panel.Settings.LayoutId)) : -1;
        populating = false;
    }

    void LoadEditor()
    {
        if (Selected is not { } panel) return;
        var s = panel.Settings;
        populating = true;
        Heading.Text = s.Name;
        NameEntry.Text = s.Name;
        LayoutPicker.SelectedIndex = host.Layouts.Layouts.ToList().IndexOf(host.Layouts.For(s.LayoutId));
        ReturnHomePicker.SelectedIndex = Math.Max(0, PanelSettings.ReturnHomeChoices.ToList().IndexOf(s.ReturnHomeSeconds));
        ClockPicker.SelectedIndex = s.Clock24Hour ? 0 : 1;
        BrightnessSlider.Value = s.Brightness;
        NightCheck.IsChecked = s.NightDimming;
        NightFromPicker.Time = s.NightFrom.ToTimeSpan();
        NightToPicker.Time = s.NightTo.ToTimeSpan();
        NightSlider.Value = s.NightBrightness;
        weatherPlace = s.Weather;
        UnitPicker.SelectedIndex = s.Fahrenheit ? 1 : 0;
        WeatherSearchEntry.Text = "";
        WeatherResults.Children.Clear();
        WeatherSearchMessage.IsVisible = false;
        populating = false;
        RefreshLabels();
    }

    PanelSettings Read() => new PanelSettings
    {
        Name = NameEntry.Text ?? "",
        ReturnHomeSeconds = PanelSettings.ReturnHomeChoices[Math.Max(0, ReturnHomePicker.SelectedIndex)],
        Clock24Hour = ClockPicker.SelectedIndex != 1,
        Brightness = (int)Math.Round(BrightnessSlider.Value),
        NightDimming = NightCheck.IsChecked,
        NightFrom = TimeOnly.FromTimeSpan(NightFromPicker.Time ?? new TimeSpan(22, 0, 0)),
        NightTo = TimeOnly.FromTimeSpan(NightToPicker.Time ?? new TimeSpan(7, 0, 0)),
        NightBrightness = (int)Math.Round(NightSlider.Value),
        LayoutId = host.Layouts.Layouts.ElementAtOrDefault(LayoutPicker.SelectedIndex)?.Id ?? Selected?.Settings.LayoutId,
        Weather = weatherPlace,
        Fahrenheit = UnitPicker.SelectedIndex == 1,
    }.Normalised();

    void RefreshLabels()
    {
        BrightnessValue.Text = $"{(int)Math.Round(BrightnessSlider.Value)}%";
        NightValue.Text = $"{(int)Math.Round(NightSlider.Value)}%";
        NightFields.IsEnabled = NightCheck.IsChecked;
        NightFields.Opacity = NightCheck.IsChecked ? 1 : 0.4;
        WeatherPlaceLabel.Text = weatherPlace is { } place ? $"Showing the weather for {place.Name}" : "No weather on the home page. Search for the town the Show is in.";
        WeatherOffButton.IsVisible = weatherPlace is not null;
    }

    async void OnWeatherSearch(object? sender, EventArgs e)
    {
        var name = WeatherSearchEntry.Text?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        WeatherResults.Children.Clear();
        ShowSearchMessage("Searching…");
        try
        {
            var places = await weatherSource.Search(name);
            if (WeatherSearchEntry.Text?.Trim() != name) return; // another search has started
            if (places.Count == 0)
            {
                ShowSearchMessage($"No place called “{name}” was found.");
                return;
            }
            WeatherSearchMessage.IsVisible = false;
            foreach (var place in places)
            {
                var button = new Button { Text = place.Name, HorizontalOptions = LayoutOptions.Fill };
                button.Clicked += (_, _) => ChooseWeatherPlace(place);
                WeatherResults.Children.Add(button);
            }
        }
        catch (WeatherException ex) { ShowSearchMessage(ex.Message); }
    }

    void ShowSearchMessage(string text)
    {
        WeatherSearchMessage.Text = text;
        WeatherSearchMessage.IsVisible = true;
    }

    void ChooseWeatherPlace(WeatherPlace? place)
    {
        weatherPlace = place;
        WeatherResults.Children.Clear();
        WeatherSearchMessage.IsVisible = false;
        WeatherSearchEntry.Text = "";
        OnChanged(this, EventArgs.Empty);
    }

    void OnWeatherOff(object? sender, EventArgs e) => ChooseWeatherPlace(null);

    void OnChanged(object? sender, EventArgs e)
    {
        if (populating) return;
        RefreshLabels();
        sendTimer.Stop();
        sendTimer.Start();
    }

    void OnTimeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TimePicker.Time)) OnChanged(sender, EventArgs.Empty);
    }

    void Send()
    {
        sendTimer.Stop();
        if (host.Server is not { } server || selectedId is null) return;
        Heading.Text = server.UpdateSettings(selectedId, Read()).Name;
        // The list follows through PanelsChanged.
    }

    async void OnForget(object? sender, EventArgs e)
    {
        if (Selected is not { } panel) return;
        if (await DisplayAlertAsync("Forget this Show",
                $"Forget “{panel.Name}”? It stops getting the layout until it is paired again, and its Home Assistant token is deleted.", "Forget", "Cancel"))
        {
            selectedId = null;
            host.Server?.Forget(panel.Id);
        }
    }
}
