using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shell;

using Telegram.Td.Api;

using Wpf.Ui;
using Wpf.Ui.Controls;

using WpfGram.Extensions;
using WpfGram.Helpers;
using WpfGram.Pages;
using WpfGram.Services.Telegram;
using WpfGram.Shell;
using WpfGram.TgHandlers;

using TdApi = Telegram.Td.Api;

namespace WpfGram
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : FluentWindow, INavigationWindow
    {
        private readonly SettingsViewModel? _settings;
        private readonly ForegroundState? _foreground;
        // Follows authorization states until the login page is shown; the login pages navigate from there.
        private bool _followAuthorization = true;
        private TdApi.AuthorizationState? _pendingState;

        public MainWindow()
        {
            InitializeComponent();
        }

        public MainWindow(
            INavigationService navigationService,
            IPageService pageService,
            IServiceProvider serviceProvider,
            IContentDialogService dialogService,
            TdLifecycle lifecycle,
            SettingsViewModel settings,
            ForegroundState foreground,
            UnreadCounter unread,
            Shell.ThemeService theme) : this()
        {
            _settings = settings;
            _foreground = foreground;
            dialogService.SetContentPresenter(RootContentDialog);
            navigationService.SetNavigationControl(RootNavigation);

            SetPageService(pageService);
            SetServiceProvider(serviceProvider);

            // The window may stay hidden (started in the tray); TDLib states are applied once it is loaded.
            lifecycle.StateChanged += state => Dispatcher.InvokeAsync(() => OnAuthorizationState(state));
            _pendingState = lifecycle.State;
            Loaded += (_, _) =>
            {
                if (_pendingState != null)
                    OnAuthorizationState(_pendingState);
            };

            Activated += (_, _) => UpdateForeground();
            Deactivated += (_, _) => UpdateForeground();
            IsVisibleChanged += (_, _) => UpdateForeground();
            StateChanged += (_, _) => UpdateForeground();

            TaskbarItemInfo = new TaskbarItemInfo();
            unread.Changed += count => Dispatcher.InvokeAsync(() => TaskbarItemInfo.Overlay = BadgeRenderer.Create(count));
            TaskbarItemInfo.Overlay = BadgeRenderer.Create(unread.Count);
            theme.Changed += _ => TaskbarItemInfo.Overlay = BadgeRenderer.Create(unread.Count); // badge colours
        }

        /// <summary>Shows the window from the tray (or brings it to the front) and gives it focus.</summary>
        public void ShowFromTray()
        {
            Show();
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
            Activate();
            // Activate alone may only flash the taskbar button when another app has the foreground.
            Topmost = true;
            Topmost = false;
            Focus();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            if (e.Cancel || App.IsExiting)
                return;

            e.Cancel = true;
            if (_settings?.CloseToTray ?? true)
                Hide();
            else
                ((App)Application.Current).ExitAsync().Forget();
        }

        private void UpdateForeground() =>
            _foreground?.SetWindowActive(IsVisible && IsActive && WindowState != WindowState.Minimized);

        private void OnAuthorizationState(TdApi.AuthorizationState state)
        {
            if (!IsLoaded)
            {
                _pendingState = state; // navigation needs the template; done on Loaded
                return;
            }
            _pendingState = null;
            // Logged out: the next client starts with the phone number page again.
            if (state is AuthorizationStateLoggingOut or AuthorizationStateClosed)
                _followAuthorization = true;
            if (!_followAuthorization)
                return;

            switch (state)
            {
                case AuthorizationStateWaitPhoneNumber:
                    Navigate(typeof(AuthorizationPage));
                    TgClientHelper.TgClient?.Send(new GetMe(), new CurrentUserUpdateHandler());
                    _followAuthorization = false;
                    break;
                case AuthorizationStateWaitCode:
                    Navigate(typeof(AuthorizationCodePage));
                    break;
                case AuthorizationStateWaitPassword:
                    Navigate(typeof(AuthorizationPasswordPage));
                    break;
                case AuthorizationStateReady:
                    TgClientHelper.TgClient?.Send(new GetMe(), new CurrentUserUpdateHandler());
                    Navigate(typeof(MainPage));
                    break;
            }
        }

        #region NavigationWindowMethods
        public void CloseWindow() => Close();

        public Frame GetFrame() => RootFrame;


        public bool Navigate(Type pageType) => RootNavigation.Navigate(pageType);



        public void SetPageService(IPageService pageService)
        {
            RootNavigation.SetPageService(pageService);
        }

        public void ShowWindow() => Show();

        INavigationView INavigationWindow.GetNavigation() => RootNavigation;

        public void SetServiceProvider(IServiceProvider serviceProvider)
        {

        }
        #endregion
    }
}
