using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

using Microsoft.Extensions.DependencyInjection;

using Wpf.Ui;

using WpfGram.Extensions;
using WpfGram.Helpers;
using WpfGram.Localization;
using WpfGram.Notifications;
using WpfGram.Pages;
using WpfGram.Services;
using WpfGram.Services.Telegram;
using WpfGram.Shell;
using WpfGram.ViewModels;

using Td = Telegram.Td;
using TdApi = Telegram.Td.Api;

namespace WpfGram
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        private static ServiceProvider serviceProvider;
        private bool _exiting;

        /// <summary>Command-line options, set by <see cref="Program"/> before the app is created.</summary>
        public static LaunchOptions Launch { get; set; } = LaunchOptions.Default;

        /// <summary>The single-instance lock of this process (null only in designers/tests).</summary>
        public static SingleInstance? Instance { get; set; }

        /// <summary>True once the user chose to quit: windows must close instead of hiding to the tray.</summary>
        public static bool IsExiting => (Current as App)?._exiting ?? false;

        public App()
        {
            ServiceCollection services = new ServiceCollection();
            ConfigureServices(services);
            serviceProvider = services.BuildServiceProvider();

            // Stores must exist before the TDLib client starts, so they see UpdateNewChat/UpdateUser/UpdateFile
            // from the very first update. The legacy UpdateReceived event is fed from the router.
            var router = serviceProvider.GetRequiredService<UpdateRouter>();
            serviceProvider.GetRequiredService<UserStore>();
            serviceProvider.GetRequiredService<ChatStore>();
            serviceProvider.GetRequiredService<FileStore>();
            serviceProvider.GetRequiredService<ChatFolderStore>();
            router.Subscribe<TdApi.BaseObject>(TgClientHelper.OnUpdateReceived);

            AppPaths.EnsureCreated();

            Td.Client.Execute(new TdApi.SetLogVerbosityLevel(0));
            if (Td.Client.Execute(new TdApi.SetLogStream(new TdApi.LogStreamFile(AppPaths.TdlibLogFile, 1 << 27, false))) is TdApi.Error)
            {
                throw new System.IO.IOException($"Write access to {AppPaths.LogsDirectory} is required");
            }
            new Thread(() =>
            {
                Thread.CurrentThread.IsBackground = true;
                Td.Client.Run();
            }).Start();

            // create Td.Client
            TgClientHelper.TgClient = TgClientHelper.CreateTdClient(router);
        }

        private void OnStartup(object sender, StartupEventArgs e)
        {
            // Before anything is shown: the start-up message boxes are already in the user's language.
            var appearance = serviceProvider.GetRequiredService<AppearanceService>();
            appearance.ApplyLanguage();
            // Theme before any window exists, so the main window never shows the default theme first.
            appearance.ApplyBeforeWindow();

            if (!serviceProvider.GetRequiredService<TelegramOptions>().IsValid)
            {
                MessageBox.Show(
                    L.Tr("App_ApiKeysMissing"),
                    "WpfGram",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                Shutdown(1);
                return;
            }

            if (!PrepareDatabase())
            {
                Shutdown(1);
                return;
            }

            // Windows are hidden to the tray, not closed; the app ends only through ExitAsync.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            SessionEnding += OnSessionEnding;

            var lifecycle = serviceProvider.GetRequiredService<TdLifecycle>();
            lifecycle.ClosedUnexpectedly += () => Dispatcher.InvokeAsync(ResetAccount);
            lifecycle.Start(
                serviceProvider.GetRequiredService<TelegramOptions>(),
                serviceProvider.GetRequiredService<DatabaseKey>());

            AutoStart.RepairPath();
            serviceProvider.GetRequiredService<TrayService>().Show(() => ShowMainWindow(), () => ExitAsync().Forget());
            serviceProvider.GetRequiredService<NotificationService>().Start(ShowMainWindow);
            Instance?.StartListening(command =>
            {
                if (command == SingleInstance.ShowCommand)
                    Dispatcher.InvokeAsync(() => ShowMainWindow());
            });

            // Created even when starting hidden: it hosts the navigation and dialogs.
            var mainWindow = serviceProvider.GetRequiredService<MainWindow>();
            appearance.Attach(mainWindow);
            if (!Launch.StartHidden)
                mainWindow.Show();
        }

        /// <summary>
        /// TDLib closed the client after a log-out (from Settings, or the session was terminated on another
        /// device): drop everything of that account, then start a new client, which leads to the login page.
        /// UI thread.
        /// </summary>
        private void ResetAccount()
        {
            if (_exiting)
                return;
            serviceProvider.GetRequiredService<MainViewModel>().ResetSession();
            serviceProvider.GetRequiredService<ChatListRegistry>().Reset();
            serviceProvider.GetRequiredService<ChatFolderStore>().Reset();
            serviceProvider.GetRequiredService<ChatStore>().Reset();
            serviceProvider.GetRequiredService<UserStore>().Reset();
            serviceProvider.GetRequiredService<FileStore>().Reset();
            serviceProvider.GetRequiredService<ReactionService>().Reset();
            serviceProvider.GetRequiredService<StickerService>().Reset();
            serviceProvider.GetRequiredService<WpfGram.Media.StickerImageLoader>().Clear();
            serviceProvider.GetRequiredService<UnreadCounter>().Reset();
            serviceProvider.GetRequiredService<NotificationService>().Reset();
            serviceProvider.GetRequiredService<WpfGram.Media.AudioPlayerService>().Stop();
            Global.Data.User = null!;

            serviceProvider.GetRequiredService<TdLifecycle>().Restart();
        }

        /// <summary>
        /// Shows and activates the main window (from the tray, a second instance or a toast) and, when
        /// <paramref name="chatId"/> is not 0, opens that chat once TDLib is authorized. UI thread.
        /// </summary>
        public void ShowMainWindow(long chatId = 0)
        {
            if (_exiting)
                return;
            serviceProvider.GetRequiredService<MainWindow>().ShowFromTray();
            if (chatId != 0)
                OpenChatWhenReadyAsync(chatId).Forget();
        }

        private static async Task OpenChatWhenReadyAsync(long chatId)
        {
            try
            {
                // A toast clicked while the app was not running starts it; TDLib needs a moment to authorize.
                await serviceProvider.GetRequiredService<TdLifecycle>().WaitForReadyAsync(TimeSpan.FromSeconds(30));
            }
            catch (TimeoutException)
            {
                return;
            }
            await serviceProvider.GetRequiredService<MainViewModel>().OpenChatAsync(chatId);
        }

        /// <summary>
        /// Quits: hides the windows at once, closes TDLib (Close → AuthorizationStateClosed, at most 5 s)
        /// and then shuts down. The UI thread keeps running while it waits.
        /// </summary>
        public async Task ExitAsync()
        {
            if (_exiting)
                return;
            _exiting = true;

            foreach (Window window in Windows)
                window.Hide();
            serviceProvider.GetRequiredService<TrayService>().Dispose();
            serviceProvider.GetRequiredService<WpfGram.Media.AudioPlayerService>().Stop();

            await serviceProvider.GetRequiredService<TdLifecycle>().CloseAsync(TimeSpan.FromSeconds(5));
            Shutdown(0);
        }

        // Windows logs off or shuts down: there is no time for async work, wait here (at most 5 s).
        // CloseAsync never needs the UI thread, so blocking it cannot deadlock.
        private void OnSessionEnding(object sender, SessionEndingCancelEventArgs e)
        {
            _exiting = true;
            serviceProvider.GetRequiredService<TrayService>().Dispose();
            serviceProvider.GetRequiredService<TdLifecycle>().CloseAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            serviceProvider.GetRequiredService<TrayService>().Dispose();
            base.OnExit(e);
        }

        /// <summary>
        /// Loads (or creates) the database encryption key. A database that exists without a usable key
        /// was written unencrypted or with a lost key and cannot be opened, so it is reset and the user
        /// is told to log in again. Returns false when startup cannot continue.
        /// </summary>
        private static bool PrepareDatabase()
        {
            DatabaseKey key;
            try
            {
                key = serviceProvider.GetRequiredService<DatabaseKey>();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is CryptographicException)
            {
                Debug.WriteLine($"[App.PrepareDatabase] {ex}");
                MessageBox.Show(
                    L.Format("App_DbKeyFailed", ex.Message),
                    "WpfGram", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            if (!key.IsNew)
                return true;

            bool hasDatabase = AppPaths.HasDatabase();
            bool hasLegacyDatabase = AppPaths.HasLegacyDatabase();
            if (!hasDatabase && !hasLegacyDatabase)
                return true; // first run

            if (hasDatabase)
            {
                try
                {
                    AppPaths.ResetDatabase();
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    Debug.WriteLine($"[App.PrepareDatabase] {ex}");
                    MessageBox.Show(
                        L.Format("App_DbResetFailed", ex.Message),
                        "WpfGram", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }
            }

            string message = L.Tr("App_DbNowEncrypted");
            if (hasLegacyDatabase)
                message += "\n\n" + L.Format("App_DbLegacyLeft", AppPaths.LegacyDatabaseDirectory);

            MessageBox.Show(message, "WpfGram", MessageBoxButton.OK, MessageBoxImage.Information);
            return true;
        }

        private void ConfigureServices(ServiceCollection services)
        {
            services.AddSingleton(TelegramOptions.Load(AppContext.BaseDirectory));
            services.AddSingleton(_ => DatabaseKey.LoadOrCreate(AppPaths.DatabaseKeyFile));

            services.AddSingleton<ITelegramClient, TelegramClient>();
            services.AddSingleton<TdLifecycle>();
            services.AddSingleton<ForegroundState>();
            services.AddSingleton<ISettingsService>(_ => new SettingsService(Path.Combine(AppPaths.Root, "settings.json")));
            services.AddSingleton<WpfGram.Shell.ThemeService>();
            services.AddSingleton<AppearanceService>();
            services.AddSingleton<SettingsViewModel>();
            services.AddSingleton<SettingsPageViewModel>();
            services.AddSingleton<SettingsPage>();
            services.AddSingleton<UnreadCounter>();
            services.AddSingleton<TrayService>();
            services.AddSingleton<NotificationService>();
            services.AddSingleton<UpdateRouter>();
            services.AddSingleton<UserStore>();
            services.AddSingleton<ChatStore>();
            services.AddSingleton<FileStore>();
            services.AddSingleton<ReactionService>();
            services.AddSingleton<StickerService>();
            services.AddSingleton<WpfGram.Media.StickerImageLoader>();
            services.AddSingleton<ChatFolderStore>();
            services.AddSingleton<WpfGram.Media.AudioPlayerService>();
            services.AddSingleton<WpfGram.Media.VoiceRecorderService>();
            services.AddSingleton<ChatListRegistry>();
            services.AddSingleton<MessageViewModelFactory>();
            services.AddSingleton<ChatViewModelFactory>();

            services.AddSingleton<INavigationService, NavigationService>();
            services.AddSingleton<IPageService, PageService>();
            services.AddSingleton<IContentDialogService, ContentDialogService>();
            services.AddSingleton<MessageDialogs>();

            services.AddSingleton<MainWindow>();
            services.AddSingleton<MainPage>();
            services.AddSingleton<MainViewModel>();
            services.AddSingleton<InfoPanelViewModel>();
            services.AddSingleton<EmojiPanelViewModel>();
            services.AddSingleton<StickerPanelViewModel>();

            services.AddSingleton<AuthorizationPage>();
            services.AddSingleton<AuthorizationCodePage>();
            services.AddSingleton<AuthorizationPasswordPage>();

            services.AddSingleton<AuthorizationViewModel>();
            services.AddSingleton<AuthorizationCodeViewModel>();
            services.AddSingleton<AuthorizationPasswordViewModel>();
        }


        public static T GetRequiredService<T>()
     where T : class
        {
            return serviceProvider.GetRequiredService<T>();
        }
    }

}
