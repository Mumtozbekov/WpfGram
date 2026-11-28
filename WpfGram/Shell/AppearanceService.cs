using System.Windows;

using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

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
        private Window? _window;
        private bool _watching;

        public AppearanceService(ISettingsService settings)
        {
            _settings = settings;
            _settings.Changed += (old, now) =>
            {
                if (old.Theme != now.Theme)
                    ApplyTheme(now.Theme);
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

        /// <summary>Theme and text size; the main window is needed to follow the Windows theme.</summary>
        public void Apply(Window mainWindow)
        {
            _window = mainWindow;
            var current = _settings.Current;
            ApplyTheme(current.Theme);
            ApplyTextSize(current.MessageTextSize);
        }

        private void ApplyTheme(AppTheme theme)
        {
            if (theme == AppTheme.System)
            {
                ApplicationThemeManager.ApplySystemTheme(true);
                if (_window != null && !_watching)
                {
                    // Follows a Windows light/dark switch while the app runs.
                    SystemThemeWatcher.Watch(_window, WindowBackdropType.Mica, true, false);
                    _watching = true;
                }
                return;
            }

            if (_window != null && _watching)
            {
                SystemThemeWatcher.UnWatch(_window);
                _watching = false;
            }
            ApplicationThemeManager.Apply(theme == AppTheme.Light ? ApplicationTheme.Light : ApplicationTheme.Dark,
                WindowBackdropType.Mica, true, false);
        }

        private static void ApplyTextSize(MessageTextSize size) =>
            Application.Current.Resources[MessageFontSizeKey] = AppSettings.FontSizeFor(size);
    }
}
