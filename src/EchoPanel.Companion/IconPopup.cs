namespace EchoPanel.Companion;

/// <summary>What came of choosing an icon: the icon, or null for "Use the default".</summary>
public sealed record IconChosen(string? Icon);

/// <summary>The icon chooser as a popup, so every page chooses icons the same way.</summary>
public sealed class IconPopup : Popup<IconChosen>
{
    IconPopup(string title, string? current, bool offerDefault, IconPicker picker) : base(title, current, picker)
    {
        picker.Picked += (_, icon) => Close(new IconChosen(icon));
        if (offerDefault) AddButton("Use the default", () => Close(new IconChosen(null)));
    }

    /// <summary>
    /// Opens the chooser over <paramref name="page"/> and waits: null when cancelled, otherwise the
    /// icon chosen, whose <see cref="IconChosen.Icon"/> is null for "Use the default" when that is offered.
    /// </summary>
    public static Task<IconChosen?> Choose(ContentPage page, string title, string? current, bool offerDefault = false) =>
        new IconPopup(title, current, offerDefault, new IconPicker { Span = 14, GridHeight = 400 }).Open(page);
}
