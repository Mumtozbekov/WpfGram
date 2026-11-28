using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

using CommunityToolkit.Mvvm.Input;

using H.NotifyIcon;
using H.NotifyIcon.Core;

using WpfGram.Localization;

namespace WpfGram.Shell
{
    /// <summary>The notification-area icon: left click opens the window, the menu has Ochish / settings / Chiqish.</summary>
    public sealed class TrayService : IDisposable
    {
        private readonly SettingsViewModel _settings;
        private readonly UnreadCounter _unread;
        private TaskbarIcon? _icon;

        public TrayService(SettingsViewModel settings, UnreadCounter unread)
        {
            _settings = settings;
            _unread = unread;
        }

        /// <summary>Creates the icon. UI thread.</summary>
        public void Show(Action open, Action exit)
        {
            if (_icon != null)
                return;

            var openCommand = new RelayCommand(open);
            _icon = new TaskbarIcon
            {
                ToolTipText = ToolTip(_unread.Count),
                IconSource = new GeneratedIconSource
                {
                    Text = "W",
                    Foreground = Brushes.White,
                    Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x8B, 0xD8)),
                    FontWeight = FontWeights.Bold,
                    Size = 64,
                    CornerRadius = new CornerRadius(32),
                },
                LeftClickCommand = openCommand,
                NoLeftClickDelay = true,
                MenuActivation = PopupActivationMode.RightClick,
                ContextMenu = BuildMenu(openCommand, new RelayCommand(exit)),
            };
            _icon.ForceCreate(enablesEfficiencyMode: false);

            _unread.Changed += OnUnreadChanged;
            LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
        }

        private static string ToolTip(int count) => count > 0 ? L.Plural("Tray_Unread", count) : "WpfGram";

        private void OnLanguageChanged()
        {
            if (_icon != null)
                _icon.ToolTipText = ToolTip(_unread.Count);
        }

        private ContextMenu BuildMenu(IRelayCommand open, IRelayCommand exit)
        {
            var menu = new ContextMenu();
            menu.Items.Add(Localized(new MenuItem { Command = open, FontWeight = FontWeights.SemiBold }, "Tray_Open"));
            menu.Items.Add(new Separator());
            menu.Items.Add(CheckItem("Settings_CloseToTray", nameof(SettingsViewModel.CloseToTray)));
            menu.Items.Add(CheckItem("Settings_StartWithWindows", nameof(SettingsViewModel.StartWithWindows)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Localized(new MenuItem { Command = exit }, "Tray_Exit"));
            menu.Opened += (_, _) => _settings.Refresh();
            return menu;
        }

        // The header follows the UI language.
        private static MenuItem Localized(MenuItem item, string key)
        {
            item.SetBinding(HeaderedItemsControl.HeaderProperty,
                new Binding($"[{key}]") { Source = LocalizationService.Instance, Mode = BindingMode.OneWay });
            return item;
        }

        private MenuItem CheckItem(string headerKey, string property)
        {
            var item = Localized(new MenuItem { IsCheckable = true }, headerKey);
            item.SetBinding(MenuItem.IsCheckedProperty, new Binding(property) { Source = _settings, Mode = BindingMode.TwoWay });
            return item;
        }

        // TDLib thread.
        private void OnUnreadChanged(int count) =>
            Application.Current?.Dispatcher.InvokeAsync(() =>
            {
                if (_icon != null)
                    _icon.ToolTipText = ToolTip(count);
            });

        public void Dispose()
        {
            _unread.Changed -= OnUnreadChanged;
            LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
            _icon?.Dispose(); // otherwise a dead icon stays in the tray until the mouse passes over it
            _icon = null;
        }
    }
}
