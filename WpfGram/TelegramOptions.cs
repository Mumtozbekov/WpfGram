using Microsoft.Extensions.Configuration;

namespace WpfGram
{
    /// <summary>
    /// Telegram API credentials. Loaded from appsettings.json, appsettings.local.json
    /// and WPFGRAM_-prefixed environment variables (later sources override earlier ones).
    /// </summary>
    public class TelegramOptions
    {
        public const string SectionName = "Telegram";
        public const string EnvironmentPrefix = "WPFGRAM_";

        public int ApiId { get; set; }
        public string ApiHash { get; set; } = "";

        public bool IsValid => ApiId != 0 && !string.IsNullOrWhiteSpace(ApiHash);

        public static TelegramOptions Load(string basePath)
        {
            IConfiguration configuration = new ConfigurationBuilder()
                .SetBasePath(basePath)
                .AddJsonFile("appsettings.json", optional: true)
                .AddJsonFile("appsettings.local.json", optional: true)
                .AddEnvironmentVariables(EnvironmentPrefix)
                .Build();

            IConfigurationSection section = configuration.GetSection(SectionName);
            int.TryParse(section["ApiId"], out int apiId);

            return new TelegramOptions
            {
                ApiId = apiId,
                ApiHash = section["ApiHash"] ?? ""
            };
        }
    }
}
