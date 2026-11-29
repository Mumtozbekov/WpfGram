using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;

namespace WpfGram.Localization
{
    /// <summary>
    /// <c>Text="{loc:Tr Settings_Title}"</c>: a one-way binding to <see cref="LocalizationService"/>'s
    /// indexer, so the text follows language changes.
    /// </summary>
    [MarkupExtensionReturnType(typeof(object))]
    public sealed class TrExtension : MarkupExtension
    {
        public TrExtension()
        {
        }

        public TrExtension(string key) => Key = key;

        [ConstructorArgument("key")]
        public string Key { get; set; } = string.Empty;

        public override object ProvideValue(IServiceProvider serviceProvider) =>
            new Binding($"[{Key}]") { Source = LocalizationService.Instance, Mode = BindingMode.OneWay }
                .ProvideValue(serviceProvider);
    }

    /// <summary>
    /// Formats a unix time (int seconds) with <see cref="RelativeDate"/>. Used in a MultiBinding whose
    /// second binding is <see cref="LocalizationService.Version"/>, so dates follow language changes.
    /// ConverterParameter: "ChatList" (default), "Time" or "DayAndTime".
    /// </summary>
    public sealed class RelativeDateConverter : MarkupExtension, IMultiValueConverter, IValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
            Convert(values.Length > 0 ? values[0] : null, targetType, parameter, culture);

        public object Convert(object? value, Type targetType, object parameter, CultureInfo culture)
        {
            DateTime time;
            switch (value)
            {
                case int seconds when seconds > 0:
                    time = DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime;
                    break;
                case long seconds when seconds > 0:
                    time = DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime;
                    break;
                case DateTime dt when dt != default:
                    time = dt;
                    break;
                default:
                    return string.Empty;
            }

            // The binding's culture is the element's xml:lang (en-US by default), not the UI language.
            var loc = LocalizationService.Instance;
            return (parameter as string) switch
            {
                "Time" => RelativeDate.Time(time, loc.Culture),
                "DayAndTime" => RelativeDate.DayAndTime(time, DateTime.Now, loc.Culture, loc.DateLabels),
                "Day" => RelativeDate.Day(time, DateTime.Now, loc.Culture, loc.DateLabels), // date separator
                _ => RelativeDate.ForChatList(time, DateTime.Now, loc.Culture, loc.DateLabels),
            };
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();

        public override object ProvideValue(IServiceProvider serviceProvider) => this;
    }
}

namespace WpfGram.Localization
{
    /// <summary>
    /// <c>Text="{loc:Date Message.Date, Mode=Time}"</c>: a unix time formatted by <see cref="RelativeDateConverter"/>
    /// that re-formats when the language changes (the binding also watches <see cref="LocalizationService.Version"/>).
    /// </summary>
    [System.Windows.Markup.MarkupExtensionReturnType(typeof(object))]
    public sealed class DateExtension : System.Windows.Markup.MarkupExtension
    {
        public DateExtension()
        {
        }

        public DateExtension(string path) => Path = path;

        [System.Windows.Markup.ConstructorArgument("path")]
        public string Path { get; set; } = string.Empty;

        /// <summary>"ChatList" (default), "Time" or "DayAndTime".</summary>
        public string Mode { get; set; } = "ChatList";

        public override object ProvideValue(System.IServiceProvider serviceProvider)
        {
            var binding = new System.Windows.Data.MultiBinding
            {
                Converter = new RelativeDateConverter(),
                ConverterParameter = Mode,
                Mode = System.Windows.Data.BindingMode.OneWay,
            };
            binding.Bindings.Add(new System.Windows.Data.Binding(Path));
            binding.Bindings.Add(new System.Windows.Data.Binding(nameof(LocalizationService.Version)) { Source = LocalizationService.Instance });
            return binding.ProvideValue(serviceProvider);
        }
    }
}
