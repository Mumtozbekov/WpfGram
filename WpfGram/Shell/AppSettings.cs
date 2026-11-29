using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WpfGram.Shell
{
    public enum AppTheme
    {
        System,
        Light,
        Dark,
    }

    /// <summary>Size of message text (three steps).</summary>
    public enum MessageTextSize
    {
        Small,
        Normal,
        Large,
    }

    /// <summary>
    /// User preferences kept in %LocalAppData%\WpfGram\settings.json. "Start with Windows" is not stored
    /// here: the Run registry entry itself is the source of truth. Telegram's own settings (notification
    /// sound and preview) live in Telegram, not here.
    /// </summary>
    public sealed class AppSettings
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() },
        };

        /// <summary>✕ hides the window to the tray instead of quitting.</summary>
        public bool CloseToTray { get; set; } = true;

        /// <summary>Dark is what the app always looked like before the setting existed.</summary>
        public AppTheme Theme { get; set; } = AppTheme.Dark;

        public MessageTextSize MessageTextSize { get; set; } = MessageTextSize.Normal;

        /// <summary>"en", "uz" or "ru"; null until the first start picked one from the Windows language.</summary>
        public string? Language { get; set; }

        /// <summary>Windows toasts for new messages (this computer only).</summary>
        public bool NotificationsEnabled { get; set; } = true;

        /// <summary>
        /// The emoji panel's "recent" row, newest first (at most <see cref="WpfGram.Emoji.RecentEmoji.Max"/>).
        /// An array, not a list: <see cref="Clone"/> is shallow, so a change must assign a new one.
        /// </summary>
        public string[] RecentEmoji { get; set; } = Array.Empty<string>();

        /// <summary>Width of the chat list (GridSplitter), kept between starts.</summary>
        public double ChatListWidth { get; set; } = DefaultChatListWidth;

        public const double DefaultChatListWidth = 340;
        public const double MinChatListWidth = 320;
        public const double MaxChatListWidth = 420;

        /// <summary>A stored width within the allowed range (a hand-edited file may hold anything).</summary>
        public static double ClampChatListWidth(double width) =>
            double.IsFinite(width) ? Math.Clamp(width, MinChatListWidth, MaxChatListWidth) : DefaultChatListWidth;

        /// <summary>Factor for every WgFontSize* of Themes/Typography.xaml: 13/15/17 relative to Normal.</summary>
        public static double FontScaleFor(MessageTextSize size) => FontSizeFor(size) / FontSizeFor(MessageTextSize.Normal);

        /// <summary>Font size of message text for <paramref name="size"/>.</summary>
        public static double FontSizeFor(MessageTextSize size) => size switch
        {
            MessageTextSize.Small => 13,
            MessageTextSize.Large => 17,
            _ => 15,
        };

        public AppSettings Clone() => (AppSettings)MemberwiseClone();

        /// <summary>Reads the file; a missing or unreadable file gives the defaults.</summary>
        public static AppSettings Load(string path)
        {
            try
            {
                if (File.Exists(path))
                    return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), JsonOptions) ?? new AppSettings();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is NotSupportedException)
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
