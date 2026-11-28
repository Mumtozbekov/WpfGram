using System;

namespace WpfGram.Localization
{
    /// <summary>CLDR plural categories used by the app's languages.</summary>
    public enum PluralCategory
    {
        One,
        Few,
        Many,
        Other,
    }

    /// <summary>
    /// Chooses the plural form of a count. Resource keys carry the category as a suffix
    /// (<c>Key_one</c>, <c>Key_few</c>, <c>Key_many</c>, <c>Key_other</c>).
    /// </summary>
    public static class Plural
    {
        /// <summary>
        /// Russian: 1, 21, 101 → one ("файл"); 2–4, 22–24 → few ("файла");
        /// 0, 5–20, 11–14, 25–30 → many ("файлов"). 11–14 are "many" despite ending in 1–4.
        /// </summary>
        public static PluralCategory Russian(long n)
        {
            n = Math.Abs(n);
            long mod10 = n % 10, mod100 = n % 100;
            if (mod10 == 1 && mod100 != 11)
                return PluralCategory.One;
            if (mod10 is >= 2 and <= 4 && mod100 is not (>= 12 and <= 14))
                return PluralCategory.Few;
            return PluralCategory.Many;
        }

        /// <summary>English: 1 → one, everything else → other.</summary>
        public static PluralCategory English(long n) => n == 1 ? PluralCategory.One : PluralCategory.Other;

        /// <summary>
        /// The category for <paramref name="language"/> ("en", "ru", "uz"). Uzbek nouns do not change
        /// after a number ("1 ta xabar", "5 ta xabar"), so it always uses "other".
        /// </summary>
        public static PluralCategory For(string language, long n) => language switch
        {
            "ru" => Russian(n),
            "en" => English(n),
            _ => PluralCategory.Other,
        };

        public static string Suffix(PluralCategory category) => category switch
        {
            PluralCategory.One => "_one",
            PluralCategory.Few => "_few",
            PluralCategory.Many => "_many",
            _ => "_other",
        };
    }
}
