using EchoPanel.Core.HomeAssistant;
using EchoPanel.Core.Link;
using EchoPanel.UI;

namespace EchoPanel.Companion;

/// <summary>
/// Connecting the companion to Home Assistant: find it on the network or type its address, then sign
/// in through Home Assistant's own login page or with a long-lived token. While connected, says what
/// it is connected to and offers Disconnect instead of the steps.
/// </summary>
public partial class HomeAssistantPage : ContentPage
{
    readonly CompanionHost host = CompanionHost.Instance;
    HomeAssistantLink Link => host.HomeAssistant;
    IReadOnlyList<FoundHomeAssistant> found = [];
    bool looking;

    public HomeAssistantPage()
    {
        InitializeComponent();
        Link.Changed += (_, _) => Refresh();
        host.PanelsChanged += (_, _) => RefreshShows();
        if (Link.Address is { } address) AddressEntry.Text = Shown(address);
        Refresh();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Refresh();
        if (Link.Status != HomeAssistantLink.State.Connected && found.Count == 0) _ = Look();
    }

    void Refresh()
    {
        var status = Link.Status;
        var connected = status == HomeAssistantLink.State.Connected;
        Steps.IsVisible = !connected && status != HomeAssistantLink.State.Checking || Link.SigningIn;

        StatusCard.IsVisible = Link.HasSignIn || status == HomeAssistantLink.State.Checking;
        (StatusText.Text, StatusText.TextColor, StatusPill.BackgroundColor) = status switch
        {
            HomeAssistantLink.State.Connected => ("Connected", Theme.Teal, Theme.Tint(Theme.Teal, 0.22f)),
            HomeAssistantLink.State.Checking => ("Checking…", Theme.TextSecondary, Color.FromArgb("#262D35")),
            _ => ("Not connected", Theme.Coral, Theme.Tint(Theme.Coral, 0.22f)),
        };
        Summary.Text = Link.Config is { } config
            ? string.Join(" · ", new[]
            {
                config.LocationName,
                config.Version is { } v ? $"Home Assistant {v}" : null,
                Link.Entities is { } n ? $"{n} {(n == 1 ? "entity" : "entities")}" : null,
            }.Where(s => !string.IsNullOrEmpty(s)))
            : "";
        Summary.IsVisible = connected && Summary.Text.Length > 0;
        AddressLine.Text = Link.Address is { } at ? $"At {Shown(at)}" : "";
        StatusProblem.Text = Link.Problem;
        StatusProblem.IsVisible = Link.HasSignIn && Link.Problem is not null;
        CheckAgain.IsVisible = status == HomeAssistantLink.State.Problem;
        CheckAgain.IsEnabled = DisconnectButton.IsEnabled = status != HomeAssistantLink.State.Checking;

        var signingIn = Link.SigningIn;
        SignInButton.IsEnabled = UseTokenButton.IsEnabled = !signingIn && status != HomeAssistantLink.State.Checking;
        SignInButton.Text = signingIn ? "Waiting for the browser…" : "Sign in with Home Assistant";
        SignInCaption.Text = signingIn
            ? "Sign in on the page that opened. It sends you back here when you're done."
            : "Opens Home Assistant's own login page in your browser.";
        CancelSignInButton.IsVisible = signingIn;
        SignInProblem.Text = Link.Problem;
        SignInProblem.IsVisible = !Link.HasSignIn && Link.Problem is not null;

        RefreshShows();
    }

    // ---- 1. Find it

    async Task Look()
    {
        if (looking) return;
        looking = true;
        Searching.Text = "Looking on this network…";
        Searching.IsVisible = true;
        LookAgain.IsVisible = false;
        try
        {
            found = await Link.Find();
        }
        catch (Exception e) when (e is System.Net.Sockets.SocketException or IOException)
        {
            found = [];
        }
        looking = false;
        Found.Children.Clear();
        foreach (var ha in found) Found.Children.Add(FoundRow(ha));
        Searching.Text = "None found on this network. Type its address below.";
        Searching.IsVisible = found.Count == 0;
        LookAgain.IsVisible = true;
        if (found.Count == 1 && string.IsNullOrWhiteSpace(AddressEntry.Text)) AddressEntry.Text = Shown(found[0].Address);
        HighlightFound();
    }

    View FoundRow(FoundHomeAssistant ha)
    {
        var row = new Border
        {
            WidthRequest = 380,
            HorizontalOptions = LayoutOptions.Start,
            Padding = new Thickness(14, 10),
            StrokeThickness = 1.5,
            BackgroundColor = Color.FromArgb("#1E242B"),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 8 },
            BindingContext = ha,
            Content = new VerticalStackLayout
            {
                Spacing = 2,
                Children =
                {
                    new Label { Text = ha.Name, FontSize = 14, TextColor = Theme.Text },
                    new Label
                    {
                        Text = Shown(ha.Address) + (ha.Version is { } v ? $" · {v}" : ""),
                        FontSize = 12, TextColor = Theme.TextSecondary,
                    },
                },
            },
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => AddressEntry.Text = Shown(ha.Address);
        row.GestureRecognizers.Add(tap);
        return row;
    }

    void HighlightFound()
    {
        HaAddress.TryParse(AddressEntry.Text, out var typed, out _);
        foreach (var row in Found.Children.OfType<Border>())
            row.Stroke = typed is not null && row.BindingContext is FoundHomeAssistant ha && Same(ha.Address, typed)
                ? Theme.Teal : Color.FromArgb("#262D35");
    }

    static bool Same(Uri a, Uri b) => Uri.Compare(a, b, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0;

    static string Shown(Uri address) => address.GetLeftPart(UriPartial.Authority);

    void OnLookAgain(object? sender, EventArgs e) => _ = Look();

    void OnAddressChanged(object? sender, TextChangedEventArgs e)
    {
        AddressProblem.IsVisible = false;
        HighlightFound();
    }

    /// <summary>
    /// The address to sign in to, or null with the reason shown under the box. One typed without a
    /// scheme is tried over HTTPS first, then under its certificate's name, then over HTTP.
    /// </summary>
    async Task<Uri?> ChosenAddress()
    {
        if (string.IsNullOrWhiteSpace(AddressEntry.Text))
        {
            AddressProblem.Text = found.Count > 0 ? "Choose one above, or type its address." : "Type its address first.";
            AddressProblem.IsVisible = true;
            return null;
        }
        if (!HaAddress.TryParse(AddressEntry.Text, out var address, out var problem))
        {
            AddressProblem.Text = problem;
            AddressProblem.IsVisible = true;
            return null;
        }
        if (AddressEntry.Text.Contains("://", StringComparison.Ordinal)) return address;
        if (await HaProbe.FindAsync(address!.Host, address.Port) is not { } answers)
        {
            AddressProblem.Text = $"Nothing answered at {address.Host}:{address.Port}, over HTTPS or HTTP.";
            AddressProblem.IsVisible = true;
            return null;
        }
        AddressEntry.Text = Shown(answers);
        return answers;
    }

    // ---- 2. Sign in

    async void OnSignIn(object? sender, EventArgs e)
    {
        if (await ChosenAddress() is not { } address) return;
        await Link.SignIn(address);
    }

    void OnCancelSignIn(object? sender, EventArgs e) => Link.CancelSignIn();

    async void OnUseToken(object? sender, EventArgs e)
    {
        if (await ChosenAddress() is not { } address) return;
        if (string.IsNullOrWhiteSpace(TokenEntry.Text))
        {
            TokenEntry.Focus();
            return;
        }
        var token = TokenEntry.Text;
        await Link.UseToken(address, token);
        if (Link.Status == HomeAssistantLink.State.Connected) TokenEntry.Text = "";
    }

    // ---- Connected

    async void OnCheckAgain(object? sender, EventArgs e) => await Link.Check();

    async void OnDisconnect(object? sender, EventArgs e)
    {
        var where = Link.Config?.LocationName ?? "Home Assistant";
        if (!await DisplayAlertAsync("Disconnect from Home Assistant?",
                $"The companion forgets its sign-in to {where}, and deletes the Shows' tokens, so they stop working their tiles. " +
                "You can sign in again at any time.", "Disconnect", "Cancel"))
            return;
        await Link.Disconnect();
        if (found.Count == 0) _ = Look();
    }

    // ---- Your Shows

    void RefreshShows()
    {
        var panels = host.Server?.Panels ?? [];
        ShowLines.Children.Clear();
        foreach (var panel in panels)
        {
            var (text, colour) = panel.NeedsPairing ? ("Pair it again first: its link to this PC isn't encrypted yet", Theme.Amber)
                : Link.HasShowToken(panel.Id) ? ("Has its own token, and talks to Home Assistant itself", Theme.Teal)
                : Link.Status == HomeAssistantLink.State.Connected ? ("Getting its token…", Theme.TextSecondary)
                : ("Gets its own token once the companion is connected", Theme.TextSecondary);
            ShowLines.Children.Add(new HorizontalStackLayout
            {
                Spacing = 10,
                Children =
                {
                    new Label { Text = panel.Name, FontSize = 14, TextColor = Theme.Text, WidthRequest = 160, LineBreakMode = LineBreakMode.TailTruncation },
                    new Label { Text = text, FontSize = 13, TextColor = colour },
                },
            });
        }
        NoShows.IsVisible = panels.Count == 0;
    }
}
