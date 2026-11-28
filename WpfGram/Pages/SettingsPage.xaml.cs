using System.Windows;
using System.Windows.Controls;

using Wpf.Ui;

using WpfGram.Extensions;
using WpfGram.ViewModels;

namespace WpfGram.Pages
{
    /// <summary>Settings: profile, appearance, notifications, storage, sessions, log out.</summary>
    public partial class SettingsPage : Page
    {
        private readonly INavigationService? _navigation;
        private readonly SettingsPageViewModel? _viewModel;

        public SettingsPage()
        {
            InitializeComponent();
        }

        public SettingsPage(SettingsPageViewModel viewModel, INavigationService navigation) : this()
        {
            _viewModel = viewModel;
            _navigation = navigation;
            DataContext = viewModel;
            // Telegram data (sessions, storage, ...) may have changed since the last visit.
            Loaded += (_, _) => viewModel.LoadAsync().Forget();
        }

        private void OnBack(object sender, RoutedEventArgs e) => _navigation?.Navigate(typeof(MainPage));
    }
}
