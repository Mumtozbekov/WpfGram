using System.Windows;

using WpfGram.Localization;

namespace WpfGram.Shell
{
    /// <summary>
    /// Applies the theme, the message text size and the language from <see cref="ISettingsService"/>,
    /// at start-up and whenever they change. UI thread.
    /// </summary>
    public sealed class AppearanceService
    {
        /// <summary>Application resource with the message text size (DynamicResource in the message templates).</summary>
        public const string MessageFontSizeKey = "MessageFontSize";

        private readonly ISettingsService _settings;
        private readonly ThemeService _theme;

        public AppearanceService(ISettingsService settings, ThemeService theme)
        {
            _settings = settings;
            _theme = theme;
            _settings.Changed += (old, now) =>
            {
                if (old.Theme != now.Theme)
                    _theme.Apply(now.Theme);
                if (old.MessageTextSize != now.MessageTextSize)
                    ApplyTextSize(now.MessageTextSize);
                if (old.Language != now.Language && now.Language != null)
                    LocalizationService.Instance.SetLanguage(now.Language);
            };
        }

        /// <summary>
        /// Language first (start-up message boxes already use it). On the first start the Windows display
        /// language is picked and saved, so a later change of the Windows language does not switch the app.
        /// </summary>
        public void ApplyLanguage()
        {
            var current = _settings.Current;
            string language = Languages.Resolve(current.Language,
                System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
            if (current.Language != language)
                _settings.Update(s => s.Language = language); // raises Changed → SetLanguage
            LocalizationService.Instance.SetLanguage(language);
        }

        /// <summary>
        /// Theme and text size, before the main window is created: it then opens in the right colours
        /// instead of flashing the default theme first.
        /// </summary>
        public void ApplyBeforeWindow()
        {
            var current = _settings.Current;
            _theme.Apply(current.Theme);
            ApplyTextSize(current.MessageTextSize);
        }

        /// <summary>The main window: in System mode the theme follows Windows through it.</summary>
        public void Attach(Window mainWindow) => _theme.Attach(mainWindow);

        private static void ApplyTextSize(MessageTextSize size) =>
            Application.Current.Resources[MessageFontSizeKey] = AppSettings.FontSizeFor(size);
    }
}
