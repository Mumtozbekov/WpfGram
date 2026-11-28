using System;
using System.Windows;
using System.Windows.Media;

using Microsoft.Win32;

using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace WpfGram.Shell
{
    /// <summary>
    /// Light / dark theme: swaps the app's colour tokens (Themes/Colors.Light|Dark.xaml, one slot in
    /// App.xaml) and keeps WPF-UI in step: its own theme and its accent, which is set to WgAccentColor so
    /// WPF-UI controls (toggles, progress rings, primary buttons) match the design. UI thread.
    /// </summary>
    /// <remarks>
    /// In <see cref="AppTheme.System"/> mode WPF-UI's <see cref="SystemThemeWatcher"/> notices a Windows
    /// light/dark switch and applies its theme; <see cref="ApplicationThemeManager.Changed"/> then brings
    /// the tokens and the accent along.
    /// </remarks>
    public sealed class ThemeService
    {
        private const string SlotMarker = "/Themes/Colors.";
        private static readonly Uri LightUri = new("pack://application:,,,/WpfGram;component/Themes/Colors.Light.xaml");
        private static readonly Uri DarkUri = new("pack://application:,,,/WpfGram;component/Themes/Colors.Dark.xaml");

        private AppTheme _mode = AppTheme.Dark;
        private Window? _window;
        private bool _watching;

        public ThemeService()
        {
            ApplicationThemeManager.Changed += (theme, _) =>
            {
                // A Windows switch picked up by the watcher (System mode), or our own Apply.
                if (theme is ApplicationTheme.Light or ApplicationTheme.Dark)
                    ApplyTokens(theme);
            };
        }

        /// <summary>The theme in use now (System resolved to Light or Dark).</summary>
        public ApplicationTheme Current { get; private set; } = ApplicationTheme.Dark;

        /// <summary>Raised after the tokens were swapped.</summary>
        public event Action<ApplicationTheme>? Changed;

        /// <summary>
        /// Applies <paramref name="mode"/>. Called before the main window exists (so it opens in the right
        /// colours) and again whenever the setting changes.
        /// </summary>
        public void Apply(AppTheme mode)
        {
            _mode = mode;
            var theme = Resolve(mode, IsWindowsLight());
            // WPF-UI's dictionaries first (raises Changed → ApplyTokens), then ours in case it did not.
            ApplicationThemeManager.Apply(theme, WindowBackdropType.None, updateAccent: false, forceBackground: false);
            ApplyTokens(theme);
            UpdateWatcher();
        }

        /// <summary>The main window: needed to follow the Windows theme in System mode.</summary>
        public void Attach(Window window)
        {
            _window = window;
            UpdateWatcher();
        }

        /// <summary>Light or dark for <paramref name="mode"/>; pure.</summary>
        public static ApplicationTheme Resolve(AppTheme mode, bool windowsIsLight) => mode switch
        {
            AppTheme.Light => ApplicationTheme.Light,
            AppTheme.Dark => ApplicationTheme.Dark,
            _ => windowsIsLight ? ApplicationTheme.Light : ApplicationTheme.Dark,
        };

        private void ApplyTokens(ApplicationTheme theme)
        {
            var resources = Application.Current?.Resources;
            if (resources == null)
                return;

            var dictionaries = resources.MergedDictionaries;
            int slot = -1;
            for (int i = 0; i < dictionaries.Count; i++)
            {
                if (dictionaries[i].Source?.OriginalString.Contains(SlotMarker, StringComparison.Ordinal) == true)
                {
                    slot = i;
                    break;
                }
            }

            var uri = theme == ApplicationTheme.Light ? LightUri : DarkUri;
            if (slot < 0 || dictionaries[slot].Source != uri)
            {
                var tokens = new ResourceDictionary { Source = uri };
                if (slot < 0)
                    dictionaries.Insert(Math.Min(1, dictionaries.Count), tokens);
                else
                    dictionaries[slot] = tokens; // DynamicResource references follow the new brushes
            }

            // WPF-UI's accent = ours, with its light/dark variants (SystemAccentColorPrimary...).
            if (resources["WgAccentColor"] is Color accent)
                ApplicationAccentColorManager.Apply(accent, theme, false);

            bool changed = Current != theme;
            Current = theme;
            if (changed)
                Changed?.Invoke(theme);
        }

        private void UpdateWatcher()
        {
            if (_window == null)
                return;
            bool watch = _mode == AppTheme.System;
            if (watch && !_watching)
                SystemThemeWatcher.Watch(_window, WindowBackdropType.None, updateAccents: false);
            else if (!watch && _watching)
                SystemThemeWatcher.UnWatch(_window);
            _watching = watch;
        }

        /// <summary>Windows "app mode" (Settings → Personalization → Colors); light when unknown.</summary>
        private static bool IsWindowsLight()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return key?.GetValue("AppsUseLightTheme") is not int value || value != 0;
            }
            catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException)
            {
                return true;
            }
        }
    }
}
