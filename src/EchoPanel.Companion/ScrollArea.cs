namespace EchoPanel.Companion;

/// <summary>
/// A scroll view for a star-sized row: it takes the height the row gives it and scrolls what is
/// longer. A plain ScrollView asks for the whole height of what it holds, and on Windows a Grid lets
/// that stretch a star row past the bottom of a fixed-size window, cutting off whatever sits below
/// it and leaving the list itself unable to scroll to its end.
/// </summary>
public sealed class ScrollArea : ScrollView
{
    protected override Size MeasureOverride(double widthConstraint, double heightConstraint)
    {
        var size = base.MeasureOverride(widthConstraint, heightConstraint);
        return new Size(size.Width, 0);
    }
}
