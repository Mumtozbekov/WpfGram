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
        public static string DatabaseKeyFile { get; } = Path.Combine(Root, "key.bin");

        /// <summary>Where older builds kept an unencrypted database (relative "tdlib" path).</summary>
        public static string LegacyDatabaseDirectory { get; } = Path.Combine(Environment.CurrentDirectory, "tdlib");

        /// <summary>Creates all data directories if they are missing.</summary>
        public static void EnsureCreated()
        {
            Directory.CreateDirectory(DatabaseDirectory);
            Directory.CreateDirectory(FilesDirectory);
            Directory.CreateDirectory(LogsDirectory);
        }

        public static bool HasDatabase() => ContainsFiles(DatabaseDirectory);

        public static bool HasLegacyDatabase() =>
            !string.Equals(Path.GetFullPath(LegacyDatabaseDirectory), Path.GetFullPath(DatabaseDirectory), StringComparison.OrdinalIgnoreCase)
            && ContainsFiles(LegacyDatabaseDirectory);

        /// <summary>Deletes the database and downloaded files so TDLib starts from scratch.</summary>
        public static void ResetDatabase()
        {
            if (Directory.Exists(DatabaseDirectory))
                Directory.Delete(DatabaseDirectory, recursive: true);
            if (Directory.Exists(FilesDirectory))
                Directory.Delete(FilesDirectory, recursive: true);
            EnsureCreated();
        }

        private static bool ContainsFiles(string directory) =>
            Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).GetEnumerator().MoveNext();
    }
}
