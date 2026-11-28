using System;
using System.Collections.Generic;
using System.Linq;

namespace WpfGram.Localization
{
    /// <summary>A language of the UI: its code, the culture used for dates and numbers, and its own name.</summary>
    public sealed record LanguageInfo(string Code, string CultureName, string NativeName)
    {
        /// <summary>The native name: what screen readers announce in the language picker.</summary>
        public override string ToString() => NativeName;
    }

    public static class Languages
    {
        public const string English = "en";
        public const string Uzbek = "uz";
        public const string Russian = "ru";

        /// <summary>In the order of the language picker.</summary>
        public static IReadOnlyList<LanguageInfo> All { get; } = new[]
        {
            new LanguageInfo(Uzbek, "uz-Latn-UZ", "O'zbekcha"),
            new LanguageInfo(Russian, "ru-RU", "Русский"),
            new LanguageInfo(English, "en-US", "English"),
        };

        public static bool IsSupported(string? code) => code != null && All.Any(l => l.Code == code);

        public static LanguageInfo Get(string code) => All.FirstOrDefault(l => l.Code == code) ?? All.First(l => l.Code == English);

        /// <summary>
        /// The language to use: the saved choice; on the first start (nothing saved) the Windows display
        /// language if the app has it; otherwise English.
        /// </summary>
        /// <param name="systemLanguage">Two-letter code of the Windows UI language (CultureInfo.CurrentUICulture).</param>
        public static string Resolve(string? saved, string? systemLanguage)
        {
            if (IsSupported(saved))
                return saved!;
            string? system = systemLanguage?.Trim().ToLowerInvariant();
            return IsSupported(system) ? system! : English;
        }
    }
}
