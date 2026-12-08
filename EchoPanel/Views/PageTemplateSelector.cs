using EchoPanel.Models;

namespace EchoPanel.Views;

/// <summary>The first page is the clock-and-tiles home page; the rest are plain tile pages.</summary>
public sealed class PageTemplateSelector : DataTemplateSelector
{
    public DataTemplate? Home { get; set; }
    public DataTemplate? Grid { get; set; }

    protected override DataTemplate OnSelectTemplate(object item, BindableObject container)
        => (item as PanelPage)?.IsHome == true ? Home! : Grid!;
}
