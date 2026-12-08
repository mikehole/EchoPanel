using System.Net.Sockets;
using EchoPanel.Core;
using EchoPanel.Core.Link;
using EchoPanel.UI;

namespace EchoPanel.Companion;

/// <summary>
/// The designer's side of the link: serves the layout to paired panels, announces this PC on the
/// LAN, asks the person at the PC before a panel is paired, and lists the paired panels.
/// </summary>
public partial class MainPage
{
    CompanionServer? server;
#if WINDOWS
    Platforms.Windows.MdnsAdvertiser? advertiser;
#endif

    void StartLink()
    {
        CompanionStateStore states = CompanionStateStore.Default();
        try
        {
            server = new CompanionServer(states, layout);
        }
        catch (LayoutException e)
        {
            // An unreadable state file is kept aside; panels paired with it will need pairing again.
            File.Move(states.Path, Path.ChangeExtension(states.Path, ".unreadable.json"), overwrite: true);
            Status.Text = $"{e.Message} Panels will need pairing again.";
            server = new CompanionServer(states, layout);
        }

        server.PairingRequested += (_, request) => Dispatcher.Dispatch(() => AskToPair(request));
        server.PanelsChanged += (_, _) => Dispatcher.Dispatch(RefreshPanels);
        try
        {
            server.Start();
        }
        catch (SocketException e)
        {
            Status.Text = $"Can't take port {PanelLink.Port} for the panels: {e.Message}";
            server = null;
            RefreshPanels();
            return;
        }

#if WINDOWS
        advertiser = new Platforms.Windows.MdnsAdvertiser(server.CompanionId, server.Name, server.Port);
        advertiser.Start();
        if (advertiser.Problem is { } problem) Status.Text = problem;
#endif
        RefreshPanels();
    }

    void StopLink()
    {
#if WINDOWS
        advertiser?.Dispose();
#endif
        _ = server?.DisposeAsync().AsTask();
    }

    /// <summary>Sends the layout to the panels; the tail of the status line saying so.</summary>
    string Publish()
    {
        if (server is null) return "";
        server.Publish(layout);
        var connected = server.Panels.Count(p => p.Connected);
        return connected switch { 0 => "", 1 => " · sent to the panel", _ => $" · sent to {connected} panels" };
    }

    async void AskToPair(PairingRequest request)
    {
#if WINDOWS
        Platforms.Windows.TrayIcon.ShowWindow();
#endif
        var code = $"{request.Code[..3]} {request.Code[3..]}";
        var pair = await DisplayAlertAsync("Pair a panel",
            $"“{request.Name}” at {request.Address} is asking to pair with this PC.\n\n" +
            $"Pair only if it is showing {code}.",
            "Pair", "Don't pair");
        if (pair) request.Approve(); else request.Refuse();
    }

    void RefreshPanels()
    {
        PanelList.Children.Clear();
        if (server is null)
        {
            PanelList.Children.Add(Caption("Not serving: see the status line."));
            return;
        }

        var panels = server.Panels;
        if (panels.Count == 0)
        {
            PanelList.Children.Add(Caption("None yet. On the Show, choose this PC."));
            return;
        }

        foreach (var panel in panels)
        {
            var forget = new Button { Text = "Forget", Padding = new Thickness(10, 2), MinimumHeightRequest = 28, FontSize = 12 };
            forget.Clicked += async (_, _) =>
            {
                if (await DisplayAlertAsync("Forget panel",
                        $"Forget “{panel.Name}”? It stops getting the layout until it is paired again.", "Forget", "Cancel"))
                    server?.Forget(panel.Id);
            };
            PanelList.Children.Add(new Grid
            {
                ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                Children =
                {
                    new VerticalStackLayout
                    {
                        Children =
                        {
                            new Label { Text = panel.Name, FontSize = 14, TextColor = Theme.Text },
                            new Label
                            {
                                Text = panel.Connected ? $"Connected · {panel.Address}" : "Not connected",
                                FontSize = 11, TextColor = panel.Connected ? Theme.Teal : Theme.TextMuted,
                            },
                        },
                    },
                },
            });
            var row = (Grid)PanelList.Children[^1];
            row.Add(forget, 1, 0);
        }
    }

    static Label Caption(string text) => new() { Text = text, FontSize = 12, TextColor = Theme.TextSecondary };
}
