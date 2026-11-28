using System;
using System.ComponentModel;
using System.Globalization;
using System.Resources;
using System.Threading;

namespace WpfGram.Localization
{
    /// <summary>
    /// The UI language. XAML binds to the indexer through <see cref="TrExtension"/>; changing the language
    /// raises PropertyChanged("Item[]"), so every bound text updates at once without a restart.
    /// Code that builds text itself listens to <see cref="LanguageChanged"/>.
    /// </summary>
    public sealed class LocalizationService : INotifyPropertyChanged
    {
        private static readonly ResourceManager Resources =
            new("WpfGram.Resources.Strings", typeof(LocalizationService).Assembly);

        public static LocalizationService Instance { get; } = new();

        private LocalizationService()
        {
            Culture = CultureInfo.GetCultureInfo(Languages.Get(Languages.English).CultureName);
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>Raised on the UI thread after the language changed.</summary>
        public event Action? LanguageChanged;

        /// <summary>"en", "uz" or "ru".</summary>
        public string Language { get; private set; } = Languages.English;

        /// <summary>Culture of the language, for dates and numbers.</summary>
        public CultureInfo Culture { get; private set; }

        /// <summary>Changes with every language switch; bind to it to re-run converters (dates).</summary>
        public int Version { get; private set; }

        /// <summary>The text for <paramref name="key"/>; "[key]" if it is missing, so a gap is visible, not blank.</summary>
        public string this[string key] => Resources.GetString(key, Culture) ?? $"[{key}]";

        public RelativeDateLabels DateLabels => new(this["Date_Today"], this["Date_Yesterday"]);

        public void SetLanguage(string code)
        {
            code = Languages.IsSupported(code) ? code : Languages.English;
            var culture = CultureInfo.GetCultureInfo(Languages.Get(code).CultureName);

            Language = code;
            Culture = culture;
            // New threads (and the TDLib callbacks that format text) use it too.
            CultureInfo.DefaultThreadCurrentCulture = culture;
            CultureInfo.DefaultThreadCurrentUICulture = culture;
            Thread.CurrentThread.CurrentCulture = culture;
            Thread.CurrentThread.CurrentUICulture = culture;
            Version++;

            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Culture)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Version)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            LanguageChanged?.Invoke();
        }
    }

    /// <summary>Short access from C#: <c>L.Tr("Key")</c>, <c>L.Format("Key", x)</c>, <c>L.Plural("Key", n)</c>.</summary>
    public static class L
    {
        public static string Tr(string key) => LocalizationService.Instance[key];

        public static string Format(string key, params object?[] args) =>
            string.Format(LocalizationService.Instance.Culture, LocalizationService.Instance[key], args);

        /// <summary>The plural form of <paramref name="key"/> for <paramref name="count"/>, with {0} = count.</summary>
        public static string Plural(string key, long count)
        {
            var loc = LocalizationService.Instance;
            string text = loc[key + Localization.Plural.Suffix(Localization.Plural.For(loc.Language, count))];
            if (text.StartsWith('['))
                text = loc[key + "_other"]; // a language without that form
            return string.Format(loc.Culture, text, count);
        }

        public static string Error(string titleKey, Exception ex) => Format("Common_ErrorWithDetails", Tr(titleKey), ex.Message);
    }
}
