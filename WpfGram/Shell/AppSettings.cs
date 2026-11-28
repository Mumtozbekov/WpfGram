using System;
using System.IO;
using System.Text.Json;

namespace WpfGram.Shell
{
    /// <summary>
    /// User preferences kept in %LocalAppData%\WpfGram\settings.json. "Start with Windows" is not stored
    /// here: the Run registry entry itself is the source of truth.
    /// </summary>
    public sealed class AppSettings
    {
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        /// <summary>✕ hides the window to the tray instead of quitting.</summary>
        public bool CloseToTray { get; set; } = true;

        /// <summary>Reads the file; a missing or unreadable file gives the defaults.</summary>
        public static AppSettings Load(string path)
        {
            try
            {
                if (File.Exists(path))
                    return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), JsonOptions) ?? new AppSettings();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException)
            {
                System.Diagnostics.Debug.WriteLine($"[AppSettings.Load] {ex.Message}");
            }
            return new AppSettings();
        }

        /// <summary>Writes a temp file and moves it over the old one, so a crash never leaves half a file.</summary>
        public void Save(string path)
        {
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, JsonOptions));
            File.Move(temp, path, overwrite: true);
        }
    }
}
