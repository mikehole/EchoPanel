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
        // No height inside its margin, rather than none at all: the margin comes off what is given, and
        // a negative height had the native scroller measure what it holds 0 wide, then centre it, so
        // the Layout page's short list of tiles on a new install began halfway across.
        var size = base.MeasureOverride(widthConstraint, Margin.VerticalThickness);
        return new Size(size.Width, 0);
    }

    /// <summary>
    /// What it holds can be left measured 0 wide: with a search box above it on the Layout page, the
    /// list of tiles was, every row with no room for its icon or name, although this was 238 wide.
    /// Invalidating its measure left the rows as they were. It only ever scrolls up and down, so what
    /// it holds is given this one's width outright, once that is known: only content that fills the
    /// width and asks for no width of its own (as the Panels page's 480-wide editor does).
    /// </summary>
    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (Content is not View content || width <= 0) return;
        if (content.HorizontalOptions.Alignment != LayoutAlignment.Fill) return;
        if (content.WidthRequest >= 0 && content.WidthRequest != pinned) return;
        pinned = width - content.Margin.HorizontalThickness - Padding.HorizontalThickness;
        if (Math.Abs(content.WidthRequest - pinned) > 0.5) content.WidthRequest = pinned;
    }

    /// <summary>The width this last gave what it holds, to tell it from one the content asked for.</summary>
    double pinned = -1;
}
