using System.Windows;
using System.Windows.Media;

namespace WpfGram.Shell
{
    /// <summary>
    /// A theme token (Themes/Colors.*.xaml) for code that draws once (tray icon, taskbar badge). Elements
    /// should use SetResourceReference instead, which follows a theme switch.
    /// </summary>
    public static class ThemeBrush
    {
        /// <summary>
        /// A frozen copy of the token's current brush: safe to put into a frozen drawing without freezing
        /// the shared resource itself (that one must stay unfrozen for theme switches).
        /// </summary>
        public static Brush Snapshot(string key)
        {
            var brush = Application.Current?.TryFindResource(key) as Brush;
            var copy = brush?.CloneCurrentValue() ?? new SolidColorBrush();
            copy.Freeze();
            return copy;
        }
    }
}
