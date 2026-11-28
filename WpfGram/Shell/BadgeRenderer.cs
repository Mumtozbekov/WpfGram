using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace WpfGram.Shell
{
    /// <summary>
    /// Draws the unread count for <c>TaskbarItemInfo.Overlay</c> (shown 16×16 in the corner of the taskbar
    /// button): WgOnAccent on WgAccent of the current theme; redrawn when the theme changes.
    /// </summary>
    public static class BadgeRenderer
    {
        private static readonly Typeface Typeface = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

        /// <summary>The overlay image, or null for no badge.</summary>
        public static ImageSource? Create(int count)
        {
            string? text = UnreadBadge.Format(count);
            if (text == null)
                return null;

            const double size = 16;
            double fontSize = text.Length switch { 1 => 11, 2 => 9.5, _ => 7 };
            var fill = ThemeBrush.Snapshot("WgAccent");
            var foreground = ThemeBrush.Snapshot("WgOnAccent");
            var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                Typeface, fontSize, foreground, 1.0);
            var textGeometry = formatted.BuildGeometry(new Point(
                (size - formatted.Width) / 2,
                (size - formatted.Height) / 2));

            var group = new DrawingGroup();
            group.Children.Add(new GeometryDrawing(fill, null, new EllipseGeometry(new Rect(0, 0, size, size))));
            group.Children.Add(new GeometryDrawing(foreground, null, textGeometry));
            var image = new DrawingImage(group);
            image.Freeze();
            return image;
        }
    }
}
