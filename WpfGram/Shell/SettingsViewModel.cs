using System;
using System.Diagnostics;
using System.IO;
using System.Windows;

using CommunityToolkit.Mvvm.ComponentModel;

using WpfGram.Localization;

namespace WpfGram.Shell
{
    /// <summary>The window settings shared by the tray menu and the settings page.</summary>
    public sealed class SettingsViewModel : ObservableObject
    {
        private readonly ISettingsService _settings;

        public SettingsViewModel(ISettingsService settings)
        {
            _settings = settings;
            _settings.Changed += (old, now) =>
            {
                if (old.CloseToTray != now.CloseToTray)
                    OnPropertyChanged(nameof(CloseToTray));
            };
        }

        public bool CloseToTray
        {
            get => _settings.Current.CloseToTray;
            set => _settings.Update(s => s.CloseToTray = value);
        }

        /// <summary>Read from and written to the registry every time, so it is right even if the user removed the entry elsewhere.</summary>
        public bool StartWithWindows
        {
            get => AutoStart.IsEnabled();
            set
            {
                try
                {
                    AutoStart.SetEnabled(value);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is IOException || ex is InvalidOperationException)
                {
                    Debug.WriteLine($"[Settings.StartWithWindows] {ex}");
                    MessageBox.Show(L.Format("Settings_AutoStartFailed", ex.Message), "WpfGram",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                OnPropertyChanged(); // the toggle shows what the registry really holds now
            }
        }

        /// <summary>Re-reads the registry (call before showing the settings).</summary>
        public void Refresh() => OnPropertyChanged(nameof(StartWithWindows));
    }
}
