using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

using CommunityToolkit.Mvvm.Input;

using H.NotifyIcon;
using H.NotifyIcon.Core;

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
                ToolTipText = UnreadBadge.ToolTip(_unread.Count),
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
        }

        private ContextMenu BuildMenu(IRelayCommand open, IRelayCommand exit)
        {
            var menu = new ContextMenu();
            menu.Items.Add(new MenuItem { Header = "Ochish", Command = open, FontWeight = FontWeights.SemiBold });
            menu.Items.Add(new Separator());
            menu.Items.Add(CheckItem("✕ bosilganda tray'ga yashirish", nameof(SettingsViewModel.CloseToTray)));
            menu.Items.Add(CheckItem("Windows bilan birga ishga tushish", nameof(SettingsViewModel.StartWithWindows)));
            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem { Header = "Chiqish", Command = exit });
            menu.Opened += (_, _) => _settings.Refresh();
            return menu;
        }

        private MenuItem CheckItem(string header, string property)
        {
            var item = new MenuItem { Header = header, IsCheckable = true };
            item.SetBinding(MenuItem.IsCheckedProperty, new Binding(property) { Source = _settings, Mode = BindingMode.TwoWay });
            return item;
        }

        // TDLib thread.
        private void OnUnreadChanged(int count) =>
            Application.Current?.Dispatcher.InvokeAsync(() =>
            {
                if (_icon != null)
                    _icon.ToolTipText = UnreadBadge.ToolTip(count);
            });

        public void Dispose()
        {
            _unread.Changed -= OnUnreadChanged;
            _icon?.Dispose(); // otherwise a dead icon stays in the tray until the mouse passes over it
            _icon = null;
        }
    }
}
