using System.Collections.Concurrent;
using EchoPanel.Core;

namespace EchoPanel.UI;

/// <summary>
/// Any icon a tile, page or catalog entry can name (<see cref="Icons"/>): one of Material Design
/// Icons in <see cref="Color"/>, a brand's logo in the brand's own colour, or a picture in its own.
/// <see cref="Size"/> is the font size of a glyph, and the width and height of a picture.
/// </summary>
public sealed class IconView : ContentView
{
    public static readonly BindableProperty IconProperty = BindableProperty.Create(
        nameof(Icon), typeof(string), typeof(IconView), propertyChanged: (b, _, _) => ((IconView)b).Update());

    public static readonly BindableProperty ColorProperty = BindableProperty.Create(
        nameof(Color), typeof(Color), typeof(IconView), Theme.Text, propertyChanged: (b, _, _) => ((IconView)b).Update());

    public static readonly BindableProperty SizeProperty = BindableProperty.Create(
        nameof(Size), typeof(double), typeof(IconView), 24.0, propertyChanged: (b, _, _) => ((IconView)b).Update());

    public string? Icon { get => (string?)GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public Color Color { get => (Color)GetValue(ColorProperty); set => SetValue(ColorProperty, value); }
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    readonly Label glyph = new() { HorizontalTextAlignment = TextAlignment.Center, VerticalTextAlignment = TextAlignment.Center };
    Image? picture;

    public IconView()
    {
        Content = glyph;
        Update();
    }

    void Update()
    {
        var icon = Icons.Parse(Icon);
        if (icon.Kind == IconKind.Picture && Pictures.Source(icon.Name) is { } source)
        {
            picture ??= new Image { Aspect = Aspect.AspectFit };
            picture.Source = source;
            picture.WidthRequest = picture.HeightRequest = Size;
            Content = picture;
            return;
        }
        Content = glyph;
        glyph.FontSize = Size;
        if (icon.Kind == IconKind.Brand && Brands.Find(icon.Name) is { } brand)
        {
            glyph.FontFamily = Brands.FontFamily;
            glyph.Text = brand.Glyph;
            glyph.TextColor = Readable(Color.FromArgb("#" + brand.Colour));
            return;
        }
        glyph.FontFamily = Mdi.FontFamily;
        glyph.Text = icon.Kind == IconKind.Mdi ? Mdi.Glyph(icon.Name) : Mdi.Glyph("help-circle-outline");
        glyph.TextColor = Color;
    }

    /// <summary>
    /// A brand's colour, lightened until it stands out from the dark background: some brands are
    /// near black (GitHub, Apple), which would vanish on a tile.
    /// </summary>
    public static Color Readable(Color colour)
    {
        for (var i = 0; i < 10 && Contrast(colour, Theme.Background) < 3; i++)
            colour = new Color(colour.Red + (1 - colour.Red) * 0.25f, colour.Green + (1 - colour.Green) * 0.25f, colour.Blue + (1 - colour.Blue) * 0.25f);
        return colour;
    }

    static double Contrast(Color a, Color b)
    {
        static double Channel(float c) => c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        static double Luminance(Color c) => 0.2126 * Channel(c.Red) + 0.7152 * Channel(c.Green) + 0.0722 * Channel(c.Blue);
        var (la, lb) = (Luminance(a), Luminance(b));
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }
}

/// <summary>
/// The pictures icons can name ("app:" and an id), as PNG bytes by id: on the panel from the layout
/// the companion sent, on the companion from its own store.
/// </summary>
public static class Pictures
{
    static readonly ConcurrentDictionary<string, byte[]> pictures = new(StringComparer.Ordinal);

    /// <summary>Takes the pictures a layout carried (<see cref="PanelLayout.Pictures"/>); one that isn't base64 is left out.</summary>
    public static void Use(IReadOnlyDictionary<string, string>? carried)
    {
        if (carried is null) return;
        foreach (var (id, base64) in carried)
        {
            try { pictures[id] = Convert.FromBase64String(base64); }
            catch (FormatException) { }
        }
    }

    public static void Add(string id, byte[] png) => pictures[id] = png;

    public static bool Has(string id) => pictures.ContainsKey(id);

    public static ImageSource? Source(string id) =>
        pictures.TryGetValue(id, out var png) ? ImageSource.FromStream(() => new MemoryStream(png)) : null;
}
