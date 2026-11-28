using System;
using System.Globalization;

namespace WpfGram.Localization
{
    /// <summary>"Today"/"Yesterday" in the current language (from the resources).</summary>
    public sealed record RelativeDateLabels(string Today, string Yesterday);

    /// <summary>
    /// Dates the way chat apps show them, in the conventions of <see cref="CultureInfo"/> (24 h clock in
    /// Russian and Uzbek, 12 h in English, local day and month names). Pure: "now" is a parameter.
    /// </summary>
    public static class RelativeDate
    {
        /// <summary>
        /// Short form for the chat list: the time today, "Yesterday", the short day name within the
        /// last week, otherwise the short date.
        /// </summary>
        public static string ForChatList(DateTime value, DateTime now, CultureInfo culture, RelativeDateLabels labels)
        {
            int daysAgo = DaysAgo(value, now);
            if (daysAgo == 0)
                return Time(value, culture);
            if (daysAgo == 1)
                return labels.Yesterday;
            if (daysAgo is > 1 and < 7)
                return Capitalize(culture.DateTimeFormat.GetAbbreviatedDayName(value.DayOfWeek), culture);
            return value.ToString(culture.DateTimeFormat.ShortDatePattern, culture);
        }

        /// <summary>
        /// The day: "Today", "Yesterday", the full day name within the last week, the day and month this
        /// year, the full date for older years.
        /// </summary>
        public static string Day(DateTime value, DateTime now, CultureInfo culture, RelativeDateLabels labels)
        {
            int daysAgo = DaysAgo(value, now);
            if (daysAgo == 0)
                return labels.Today;
            if (daysAgo == 1)
                return labels.Yesterday;
            if (daysAgo is > 1 and < 7)
                return Capitalize(culture.DateTimeFormat.GetDayName(value.DayOfWeek), culture);
            if (value.Year == now.Year)
                return value.ToString(culture.DateTimeFormat.MonthDayPattern, culture);
            return value.ToString(culture.DateTimeFormat.LongDatePattern, culture);
        }

        /// <summary>Day and time, e.g. "Yesterday, 14:05" (tooltips, last activity).</summary>
        public static string DayAndTime(DateTime value, DateTime now, CultureInfo culture, RelativeDateLabels labels) =>
            $"{Day(value, now, culture, labels)}, {Time(value, culture)}";

        public static string Time(DateTime value, CultureInfo culture) =>
            value.ToString(culture.DateTimeFormat.ShortTimePattern, culture);

        // Calendar days, not 24 h periods: 23:59 yesterday is "yesterday" at 00:01 today. Future dates
        // (clock skew between the device and Telegram) count as today.
        private static int DaysAgo(DateTime value, DateTime now) =>
            Math.Max(0, (int)(now.Date - value.Date).TotalDays);

        // Russian and Uzbek day names are lower case ("понедельник"); as a label they start with a capital.
        private static string Capitalize(string text, CultureInfo culture) =>
            string.IsNullOrEmpty(text) ? text : culture.TextInfo.ToUpper(text[0]) + text.Substring(1);
    }
}
