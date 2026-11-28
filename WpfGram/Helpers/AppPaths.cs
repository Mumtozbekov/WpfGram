using System;
using System.IO;

namespace WpfGram.Helpers
{
    /// <summary>
    /// Per-user data locations under %LocalAppData%\WpfGram.
    /// </summary>
    public static class AppPaths
    {
        public static string Root { get; } =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WpfGram");

        public static string DatabaseDirectory { get; } = Path.Combine(Root, "tdlib");
        public static string FilesDirectory { get; } = Path.Combine(Root, "files");
        public static string LogsDirectory { get; } = Path.Combine(Root, "logs");
        public static string TdlibLogFile { get; } = Path.Combine(LogsDirectory, "tdlib.log");

        /// <summary>Creates all data directories if they are missing.</summary>
        public static void EnsureCreated()
        {
            Directory.CreateDirectory(DatabaseDirectory);
            Directory.CreateDirectory(FilesDirectory);
            Directory.CreateDirectory(LogsDirectory);
        }
    }
}
