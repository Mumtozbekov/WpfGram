using System;
using System.Diagnostics;
using System.IO;
using System.Windows;

using CommunityToolkit.Mvvm.ComponentModel;

using WpfGram.Helpers;

namespace WpfGram.Shell
{
    /// <summary>Settings shown in the side drawer and the tray menu.</summary>
    public sealed class SettingsViewModel : ObservableObject
    {
        private readonly AppSettings _settings;
        private readonly string _path;

        public SettingsViewModel()
        {
            _path = Path.Combine(AppPaths.Root, "settings.json");
            _settings = AppSettings.Load(_path);
        }

        public bool CloseToTray
        {
            get => _settings.CloseToTray;
            set
            {
                if (_settings.CloseToTray == value)
                    return;
                _settings.CloseToTray = value;
                Save();
                OnPropertyChanged();
            }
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
                    MessageBox.Show($"Avtostart sozlamasini saqlab bo'lmadi:\n{ex.Message}", "WpfGram",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                OnPropertyChanged(); // the toggle shows what the registry really holds now
            }
        }

        /// <summary>Re-reads the registry (call before showing the settings).</summary>
        public void Refresh() => OnPropertyChanged(nameof(StartWithWindows));

        private void Save()
        {
            try
            {
                _settings.Save(_path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Debug.WriteLine($"[Settings.Save] {ex}");
            }
        }
    }
}
