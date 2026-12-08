using System.Globalization;
using Microsoft.Maui.Controls.Xaml;

namespace EchoPanel.UI;

/// <summary>
/// Material Design Icons by name. Names are the ones Home Assistant uses ("mdi:lightbulb" or just
/// "lightbulb"), so an entity's own icon can be shown as it is.
/// </summary>
public static class Mdi
{
    public const string FontFamily = "MDI";

    static readonly Lazy<Dictionary<string, string>> Map = new(Load);

    /// <summary>The glyph for an icon name; a question-mark icon for a name the font doesn't have.</summary>
    public static string Glyph(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var key = name.StartsWith("mdi:", StringComparison.Ordinal) ? name[4..] : name;
        return Map.Value.TryGetValue(key, out var glyph) ? glyph
             : Map.Value.GetValueOrDefault("help-circle-outline", "?");
    }

    /// <summary>Every icon name the font has, in alphabetical order.</summary>
    public static IReadOnlyList<string> Names => names.Value;

    static readonly Lazy<string[]> names = new(() => Map.Value.Keys.Order(StringComparer.Ordinal).ToArray());

    static Dictionary<string, string> Load()
    {
        var map = new Dictionary<string, string>(8000, StringComparer.Ordinal);
        using var stream = typeof(Mdi).Assembly.GetManifestResourceStream("EchoPanel.mdi-codepoints.txt")
            ?? throw new InvalidOperationException("mdi-codepoints.txt is not embedded");
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var space = line.IndexOf(' ');
            if (space <= 0) continue;
            var code = int.Parse(line.AsSpan(space + 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            map[line[..space]] = char.ConvertFromUtf32(code);
        }
        return map;
    }
}

/// <summary>Binds an icon name to its glyph: Text="{Binding Icon, Converter={x:Static ui:MdiGlyphConverter.Instance}}".</summary>
public sealed class MdiGlyphConverter : IValueConverter
{
    public static MdiGlyphConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Mdi.Glyph(value as string ?? parameter as string);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>A fixed icon in XAML: Text="{local:Icon wifi}".</summary>
[ContentProperty(nameof(Name))]
public sealed class IconExtension : IMarkupExtension<string>
{
    public string? Name { get; set; }
    public string ProvideValue(IServiceProvider serviceProvider) => Mdi.Glyph(Name);
    object IMarkupExtension.ProvideValue(IServiceProvider serviceProvider) => ProvideValue(serviceProvider);
}
