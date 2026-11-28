using System;
using System.Globalization;
using System.Linq;
using System.Windows.Data;
using System.Windows.Markup;

namespace WpfGram.Converters
{
    public class GetFirstCharacterConverter : MarkupExtension, IValueConverter
    {
        /// <summary>
        /// Avatar initials: first letter of the first two words ("John Smith" -> "JS"), or of the
        /// only word. Empty or whitespace-only titles (deleted accounts, chats not loaded yet) give null.
        /// </summary>
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is not string text || text.Contains(','))
                return null;

            var words = text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0)
                return null;

            // Text elements, not chars, so an emoji or other surrogate pair is not cut in half.
            return string.Concat(words.Take(2).Select(word => StringInfo.GetNextTextElement(word)));
        }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }

        public override object ProvideValue(IServiceProvider serviceProvider)
        {
            return this;
        }
    }
}
