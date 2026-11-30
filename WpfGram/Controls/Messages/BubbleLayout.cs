using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace WpfGram.Controls;

/// <summary>
/// The space the footer (time, ✓✓) takes at the end of a bubble's last line. The footer is drawn over the
/// bottom right corner of the bubble; the last line keeps this much room free for it: a text ends with a
/// <see cref="FooterSpacer"/>, the reactions are in a <see cref="TrailingWrapPanel"/>. If the room is not there,
/// the spacer goes to a new line, and so does the footer, as in Telegram.
/// </summary>
public static class BubbleLayout
{
    /// <summary>Inherited: set on the part of the bubble whose last line holds the footer, 0 elsewhere.</summary>
    public static readonly DependencyProperty TrailingSpaceProperty = DependencyProperty.RegisterAttached(
        "TrailingSpace", typeof(double), typeof(BubbleLayout),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static double GetTrailingSpace(DependencyObject element) => (double)element.GetValue(TrailingSpaceProperty);

    public static void SetTrailingSpace(DependencyObject element, double value) => element.SetValue(TrailingSpaceProperty, value);

    /// <summary>TrailingSpace as a right margin or padding: for a row that has free room on its right anyway.</summary>
    public static IValueConverter RightThickness { get; } = new RightThicknessConverter();

    private sealed class RightThicknessConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            new Thickness(0, 0, value is double d ? d : 0, 0);

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    /// <summary>A rectangle with four corner radii, for clipping a photo to the bubble's corners.</summary>
    public static Geometry RoundedRect(Size size, CornerRadius radius)
    {
        double w = size.Width, h = size.Height;
        double max = Math.Min(w, h) / 2;
        double tl = Math.Min(radius.TopLeft, max), tr = Math.Min(radius.TopRight, max);
        double br = Math.Min(radius.BottomRight, max), bl = Math.Min(radius.BottomLeft, max);

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(tl, 0), true, true);
            ctx.LineTo(new Point(w - tr, 0), false, false);
            ctx.ArcTo(new Point(w, tr), new Size(tr, tr), 0, false, SweepDirection.Clockwise, false, false);
            ctx.LineTo(new Point(w, h - br), false, false);
            ctx.ArcTo(new Point(w - br, h), new Size(br, br), 0, false, SweepDirection.Clockwise, false, false);
            ctx.LineTo(new Point(bl, h), false, false);
            ctx.ArcTo(new Point(0, h - bl), new Size(bl, bl), 0, false, SweepDirection.Clockwise, false, false);
            ctx.LineTo(new Point(0, tl), false, false);
            ctx.ArcTo(new Point(tl, 0), new Size(tl, tl), 0, false, SweepDirection.Clockwise, false, false);
        }
        geometry.Freeze();
        return geometry;
    }
}

/// <summary>
/// An empty element as wide as the inherited <see cref="BubbleLayout.TrailingSpaceProperty"/>, put at the end
/// of a message's text (FormattedTextView): the last line wraps around the footer like around a word.
/// </summary>
public sealed class FooterSpacer : FrameworkElement
{
    public FooterSpacer()
    {
        IsHitTestVisible = false;
        Focusable = false;
    }

    protected override Size MeasureOverride(Size availableSize) => new(BubbleLayout.GetTrailingSpace(this), 1);
}

/// <summary>
/// A wrap panel (for reaction chips) that keeps <see cref="BubbleLayout.TrailingSpaceProperty"/> free at the end
/// of its last row, or adds a short row for it when the last row is full.
/// </summary>
public sealed class TrailingWrapPanel : Panel
{
    /// <summary>The height of a row added only for the footer.</summary>
    private const double FooterRowHeight = 18;

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (UIElement child in InternalChildren)
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        return Layout(availableSize.Width, arrange: false);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Layout(finalSize.Width, arrange: true);
        return finalSize;
    }

    private Size Layout(double maxWidth, bool arrange)
    {
        double trailing = BubbleLayout.GetTrailingSpace(this);
        double x = 0, y = 0, rowHeight = 0, width = 0;
        int rowStart = 0;
        var children = InternalChildren;

        void FinishRow(int end)
        {
            if (arrange)
            {
                double cx = 0;
                for (int i = rowStart; i < end; i++)
                {
                    var c = children[i];
                    var size = c.DesiredSize;
                    c.Arrange(new Rect(cx, y + (rowHeight - size.Height) / 2, size.Width, size.Height));
                    cx += size.Width;
                }
            }
            width = Math.Max(width, x);
            y += rowHeight;
        }

        for (int i = 0; i < children.Count; i++)
        {
            var size = children[i].DesiredSize;
            if (x > 0 && x + size.Width > maxWidth)
            {
                FinishRow(i);
                rowStart = i;
                x = 0;
                rowHeight = 0;
            }
            x += size.Width;
            rowHeight = Math.Max(rowHeight, size.Height);
        }

        if (children.Count == 0)
            return new Size(0, 0);

        if (trailing > 0 && x + trailing > maxWidth)
        {
            FinishRow(children.Count);   // the footer gets a row of its own
            width = Math.Max(width, trailing);
            y += FooterRowHeight;
        }
        else
        {
            x += trailing;
            FinishRow(children.Count);
        }
        return new Size(width, y);
    }
}
