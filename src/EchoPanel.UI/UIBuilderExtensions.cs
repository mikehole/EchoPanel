namespace EchoPanel.UI;

public static class UIBuilderExtensions
{
    /// <summary>Registers what the shared views need: their fonts and the two icon fonts.</summary>
    public static MauiAppBuilder UseEchoPanelUI(this MauiAppBuilder builder)
    {
        builder.ConfigureFonts(fonts =>
        {
            fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
            fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
            fonts.AddFont("materialdesignicons-webfont.ttf", Mdi.FontFamily);
            fonts.AddFont("SimpleIcons.ttf", EchoPanel.Core.Brands.FontFamily);
        });
        return builder;
    }
}
