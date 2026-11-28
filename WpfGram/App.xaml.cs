using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Windows;

using Microsoft.Extensions.DependencyInjection;

using Wpf.Ui;

using WpfGram.Helpers;
using WpfGram.Pages;
using WpfGram.Services;
using WpfGram.Services.Telegram;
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
            if (!serviceProvider.GetRequiredService<TelegramOptions>().IsValid)
            {
                MessageBox.Show(
                    "Telegram API kalitlari topilmadi. appsettings.local.json yarating (README'ga qarang)",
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

            var mainWindow = serviceProvider.GetService<MainWindow>();
            mainWindow.Show();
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
                    $"Ma'lumotlar bazasi kalitini yaratib bo'lmadi:\n{ex.Message}",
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
                        $"Eski ma'lumotlar bazasini o'chirib bo'lmadi (WpfGram boshqa oynada ochiq emasmi?):\n{ex.Message}",
                        "WpfGram", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }
            }

            string message = "Ma'lumotlar bazasi endi shifrlanadi. Eski ma'lumotlar bazasini yangi kalit bilan ochib bo'lmaydi, " +
                             "shuning uchun Telegram akkauntingizga qayta kirishingiz kerak.";
            if (hasLegacyDatabase)
                message += $"\n\nEski shifrlanmagan ma'lumotlar shu papkada qoldi, uni o'chirib tashlashingiz mumkin:\n{AppPaths.LegacyDatabaseDirectory}";

            MessageBox.Show(message, "WpfGram", MessageBoxButton.OK, MessageBoxImage.Information);
            return true;
        }

        private void ConfigureServices(ServiceCollection services)
        {
            services.AddSingleton(TelegramOptions.Load(AppContext.BaseDirectory));
            services.AddSingleton(_ => DatabaseKey.LoadOrCreate(AppPaths.DatabaseKeyFile));

            services.AddSingleton<ITelegramClient, TelegramClient>();
            services.AddSingleton<UpdateRouter>();
            services.AddSingleton<UserStore>();
            services.AddSingleton<ChatStore>();
            services.AddSingleton<FileStore>();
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
