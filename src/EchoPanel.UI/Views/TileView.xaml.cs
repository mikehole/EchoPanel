using EchoPanel.Core;

namespace EchoPanel.UI.Views;

public partial class TileView : ContentView
{
    public TileView() => InitializeComponent();

    async void OnTapped(object? sender, TappedEventArgs e)
    {
        if (BindingContext is not TileState tile) return;

        // A quick press-in and spring back, so a tap on glass feels like it landed.
        await Card.ScaleToAsync(0.94, 70, Easing.CubicOut);
        _ = Card.ScaleToAsync(1, 160, Easing.SpringOut);

        switch (tile.Kind)
        {
            case TileKind.Toggle:
                tile.IsOn = !tile.IsOn;
                break;
            case TileKind.Action:
                // A scene is run, not held: light up for a moment, then go back.
                tile.IsOn = true;
                await Task.Delay(900);
                tile.IsOn = false;
                break;
        }
    }
}
