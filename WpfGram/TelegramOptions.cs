namespace WpfGram
{
    /// <summary>
    /// Telegram API credentials. Loaded from appsettings.json, appsettings.local.json
    /// and WPFGRAM_-prefixed environment variables (later sources override earlier ones).
    /// </summary>
    public class TelegramOptions
    {
        public const string SectionName = "Telegram";

        public int ApiId { get; set; }
        public string ApiHash { get; set; } = "";

        public bool IsValid => ApiId != 0 && !string.IsNullOrWhiteSpace(ApiHash);
    }
}
