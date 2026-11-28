using System;

using WpfGram.Shell;

namespace WpfGram
{
    /// <summary>
    /// Entry point. Checks for a running instance before <see cref="App"/> is created, because the
    /// App constructor already starts TDLib.
    /// </summary>
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            var options = LaunchOptions.Parse(args);

            using var instance = SingleInstance.TryAcquire();
            if (instance == null)
            {
                // A "start with Windows" launch while the app already runs has nothing to show.
                if (!options.StartMinimized)
                    SingleInstance.SignalRunningInstance(SingleInstance.ShowCommand, TimeSpan.FromSeconds(3));
                return 0;
            }

            App.Launch = options;
            App.Instance = instance;
            var app = new App();
            app.InitializeComponent();
            return app.Run();
        }
    }
}
