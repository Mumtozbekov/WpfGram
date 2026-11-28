using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;

using WpfGram.Utils;

namespace WpfGram.Converters
{
    /// <summary>
    /// User or chat id → avatar background (<see cref="PeerColor.AvatarColors"/>, same in both themes).
    /// Sender names use <see cref="PeerName"/> instead, whose colours differ per theme.
    /// </summary>
    public class IdToColorConverter : MarkupExtension, IValueConverter
    {
        private static readonly Brush[] Avatars = CreateAvatarBrushes();

        private static Brush[] CreateAvatarBrushes()
        {
            var brushes = new Brush[PeerColor.Count];
            for (int i = 0; i < brushes.Length; i++)
            {
                var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(PeerColor.AvatarColors[i]));
                brush.Freeze(); // theme-independent, shared by every avatar
                brushes[i] = brush;
            }
            return brushes;
        }

        public static Brush AvatarBrush(long id) => Avatars[PeerColor.Index(id)];

        public object? Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value != null && long.TryParse(value.ToString(), out long id) ? AvatarBrush(id) : null;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();

        public override object ProvideValue(IServiceProvider serviceProvider) => this;
    }

    /// <summary>
    /// <c>converters:PeerName.Id="{Binding SenderId}"</c> on a text element: its Foreground becomes the
    /// sender-name token of that id (WgSenderName1..7) as a resource reference, so it follows a theme change.
    /// </summary>
    public static class PeerName
    {
        public static readonly DependencyProperty IdProperty = DependencyProperty.RegisterAttached(
            "Id", typeof(long), typeof(PeerName), new PropertyMetadata(0L, OnIdChanged));

        public static long GetId(DependencyObject d) => (long)d.GetValue(IdProperty);

        public static void SetId(DependencyObject d, long value) => d.SetValue(IdProperty, value);

        private static void OnIdChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            string key = PeerColor.SenderNameKey((long)e.NewValue);
            // TextBlock.Foreground and Control.Foreground are owners of TextElement.Foreground.
            switch (d)
            {
                case FrameworkElement element:
                    element.SetResourceReference(TextElement.ForegroundProperty, key);
                    break;
                case FrameworkContentElement content:
                    content.SetResourceReference(TextElement.ForegroundProperty, key);
                    break;
            }
        }
    }
}
