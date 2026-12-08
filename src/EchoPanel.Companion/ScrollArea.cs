namespace EchoPanel.Companion;

/// <summary>
/// A scroll view for a star-sized row: it takes the height the row gives it and scrolls what is
/// longer. A plain ScrollView asks for the whole height of what it holds, and on Windows a Grid lets
/// that stretch a star row past the bottom of a fixed-size window, cutting off whatever sits below
/// it and leaving the list itself unable to scroll to its end.
/// </summary>
/// <remarks>
/// It is measured with no height at all, not merely reported as having none. WinUI never arranges
/// a control smaller than the size it measured: measured against the row's whole height before the
/// Auto rows above took theirs, the native scroller was laid out 44px taller than its row, and
/// the end of the Layout page's list of tiles was hidden under the panel's edge. Its extent is
/// unaffected, since a scroller measures its content with unlimited height whatever it is given.
/// </remarks>
public sealed class ScrollArea : ScrollView
{
    protected override Size MeasureOverride(double widthConstraint, double heightConstraint)
    {
        var size = base.MeasureOverride(widthConstraint, 0);
        return new Size(size.Width, 0);
    }
}
