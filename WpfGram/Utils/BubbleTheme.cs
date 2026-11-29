using System.Windows;
using System.Windows.Media;

namespace WpfGram.Utils
{
    /// <summary>
    /// Colours that differ between incoming and outgoing bubbles, inherited by everything inside the
    /// bubble, including inlines built in code (inline code, code blocks, reply quote). The main window sets
    /// the default (<c>WgCodeBg</c>) and an outgoing bubble overrides it (<c>WgBubbleOutInner</c>), both
    /// as DynamicResource, so a theme switch reaches them.
    /// </summary>
    public static class BubbleTheme
    {
        public static readonly DependencyProperty InnerBackgroundProperty = DependencyProperty.RegisterAttached(
            "InnerBackground", typeof(Brush), typeof(BubbleTheme),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));

        /// <summary>Secondary text inside a bubble (file size, voice duration): WgMeta / WgBubbleOutMeta.</summary>
        public static readonly DependencyProperty MetaForegroundProperty = DependencyProperty.RegisterAttached(
            "MetaForeground", typeof(Brush), typeof(BubbleTheme),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));

        public static Brush? GetMetaForeground(DependencyObject d) => (Brush?)d.GetValue(MetaForegroundProperty);

        public static void SetMetaForeground(DependencyObject d, Brush? value) => d.SetValue(MetaForegroundProperty, value);

        public static Brush? GetInnerBackground(DependencyObject d) => (Brush?)d.GetValue(InnerBackgroundProperty);

        public static void SetInnerBackground(DependencyObject d, Brush? value) => d.SetValue(InnerBackgroundProperty, value);

        /// <summary>Binds <paramref name="property"/> of <paramref name="target"/> to the inherited inner background.</summary>
        public static void BindInnerBackground(DependencyObject target, DependencyProperty property) =>
            System.Windows.Data.BindingOperations.SetBinding(target, property, new System.Windows.Data.Binding
            {
                RelativeSource = System.Windows.Data.RelativeSource.Self,
                Path = new PropertyPath(InnerBackgroundProperty),
            });
    }
}
