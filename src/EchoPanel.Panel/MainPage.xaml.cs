using EchoPanel.Core;
using EchoPanel.UI;

namespace EchoPanel.Panel;

public partial class MainPage : ContentPage
{
    // The last layout the companion sent, so the Show draws it at start-up even with the PC off.
    readonly LayoutStore cache = new(Path.Combine(FileSystem.AppDataDirectory, "layout.json"));
    readonly CompanionLink link = new();

    public MainPage()
    {
        InitializeComponent();
        Draw(LoadCached());

        link.LayoutReceived += layout =>
        {
            Draw(layout);
            try { cache.Save(layout); }
            catch (IOException) { /* drawn anyway; cached next time */ }
        };
        link.Changed += RefreshPairing;
        link.Start();
    }

    PanelLayout? LoadCached()
    {
        try { return cache.Load(); }
        catch (LayoutException) { return null; }
    }

    void Draw(PanelLayout? layout)
    {
        // Stay on the page being looked at when a change arrives, if it still exists.
        var at = Panel.Pages is null ? 0 : Panel.CurrentPage;
        Panel.Pages = layout is null
            ? PageState.From(SampleLayout.Create(), SampleLayout.InitiallyOn) // the sample until a companion sends one
            : PageState.From(layout);
        if (at > 0) Panel.ShowPage(at, animate: false);
    }

    void RefreshPairing()
    {
        PairingScreen.IsVisible = link.State != LinkState.Paired;
        PairMessage.Text = link.Message;
        PairMessage.IsVisible = !string.IsNullOrEmpty(link.Message);
        CompanionList.Children.Clear();

        if (link.State == LinkState.Pairing)
        {
            PairTitle.Text = $"Approve on {link.PairingWith}";
            PairHint.Text = link.Code is null ? "Asking…" : "EchoPanel Companion is asking whether to pair. Pair if it shows this code:";
            PairCode.Text = link.Code is { } code ? $"{code[..3]} {code[3..]}" : "";
            PairCode.IsVisible = link.Code is not null;
            CancelButton.IsVisible = true;
            return;
        }

        PairCode.IsVisible = false;
        CancelButton.IsVisible = false;
        if (link.State == LinkState.Paired) return;

        PairTitle.Text = "Pair with your PC";
        var companions = link.Companions;
        PairHint.Text = companions.Count == 0
            ? "Looking for EchoPanel Companion on this network…"
            : "Choose the PC that designs this panel's layout.";
        foreach (var companion in companions)
        {
            var button = new Button
            {
                Text = companion.Name,
                FontSize = 18,
                BackgroundColor = Theme.TileOff,
                TextColor = Theme.Text,
                CornerRadius = 14,
                Padding = new Thickness(20, 14),
            };
            button.Clicked += (_, _) => link.Pair(companion);
            CompanionList.Children.Add(button);
        }
    }

    void OnCancel(object? sender, EventArgs e) => link.CancelPairing();
}
