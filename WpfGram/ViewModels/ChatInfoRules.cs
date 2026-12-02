using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace WpfGram.ViewModels
{
    /// <summary>What the info panel shows: a person (or bot), a group or a channel.</summary>
    public enum ChatInfoKind
    {
        User,
        Group,
        Channel,
    }

    /// <summary>Tabs at the bottom of the info panel. Members exist only for groups.</summary>
    public enum ChatInfoTab
    {
        Members,
        Media,
        Files,
        Links,
        Voice,
    }

    /// <summary>A group member's role, as shown next to the name.</summary>
    public enum MemberRole
    {
        Member,
        Admin,
        Owner,
    }

    /// <summary>A link inside a text: a plain URL entity (<see cref="Url"/> null) or a text link with its target.</summary>
    public readonly record struct UrlSpan(int Offset, int Length, string? Url);

    /// <summary>
    /// Pure rules of the chat info panel (no WPF or TDLib types, so the test project can compile it).
    /// </summary>
    public static class ChatInfoRules
    {
        /// <summary>Resource key of the role label, or null for ordinary members.</summary>
        public static string? RoleKey(MemberRole role) => role switch
        {
            MemberRole.Owner => "Info_Owner",
            MemberRole.Admin => "Info_Admin",
            _ => null,
        };

        /// <summary>
        /// Owner first, then admins, then the rest; within each, online members first. Otherwise the
        /// order TDLib returned is kept (the sort is stable).
        /// </summary>
        public static IEnumerable<T> OrderMembers<T>(IEnumerable<T> members, Func<T, MemberRole> role, Func<T, bool> isOnline) =>
            members.OrderByDescending(role).ThenByDescending(isOnline);

        /// <summary>The tab opened first: members in groups, shared media elsewhere.</summary>
        public static ChatInfoTab DefaultTab(ChatInfoKind kind, bool canShowMembers) =>
            kind == ChatInfoKind.Group && canShowMembers ? ChatInfoTab.Members : ChatInfoTab.Media;

        /// <summary>"0:42", "12:05", "1:02:03".</summary>
        public static string FormatDuration(int seconds)
        {
            if (seconds < 0)
                seconds = 0;
            var t = TimeSpan.FromSeconds(seconds);
            return t.TotalHours >= 1
                ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds)
                : string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}", t.Minutes, t.Seconds);
        }

        /// <summary>TDLib gives the number without "+"; empty (hidden by privacy) stays null.</summary>
        public static string? FormatPhone(string? phone)
        {
            if (string.IsNullOrWhiteSpace(phone))
                return null;
            phone = phone.Trim();
            return phone.StartsWith('+') ? phone : "+" + phone;
        }

        /// <summary>"@name" for the first active username, or null.</summary>
        public static string? Mention(IReadOnlyList<string>? activeUsernames) =>
            activeUsernames is { Count: > 0 } && !string.IsNullOrEmpty(activeUsernames[0]) ? "@" + activeUsernames[0] : null;

        /// <summary>"t.me/name" for a public chat, or null.</summary>
        public static string? PublicLink(IReadOnlyList<string>? activeUsernames) =>
            activeUsernames is { Count: > 0 } && !string.IsNullOrEmpty(activeUsernames[0]) ? "t.me/" + activeUsernames[0] : null;

        /// <summary>The link to open or copy: adds https:// to "t.me/..." and other scheme-less links.</summary>
        public static string ToAbsoluteUrl(string link) =>
            link.Contains("://", StringComparison.Ordinal) ? link : "https://" + link;

        /// <summary>The first link in a text: a text link's target, or the URL text itself. Null if none.</summary>
        public static string? FirstUrl(string? text, IEnumerable<UrlSpan>? spans)
        {
            if (spans == null)
                return null;
            foreach (var span in spans.OrderBy(s => s.Offset))
            {
                if (!string.IsNullOrEmpty(span.Url))
                    return span.Url;
                if (text != null && span.Offset >= 0 && span.Length > 0 && span.Offset + span.Length <= text.Length)
                    return text.Substring(span.Offset, span.Length);
            }
            return null;
        }

        /// <summary>One line of a text for a list row: line breaks become spaces, cut at <paramref name="max"/> chars.</summary>
        public static string OneLine(string? text, int max = 120)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;
            string line = string.Join(' ', text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)).Trim();
            return line.Length <= max ? line : line[..max].TrimEnd() + "…";
        }

        /// <summary>"512 B", "14.2 KB", "3.5 MB", "1.2 GB".</summary>
        public static string FormatSize(long bytes, CultureInfo culture)
        {
            if (bytes < 1024)
                return bytes.ToString(culture) + " B";
            string[] units = { "KB", "MB", "GB", "TB" };
            double value = bytes;
            int unit = -1;
            do
            {
                value /= 1024;
                unit++;
            }
            while (value >= 1024 && unit < units.Length - 1);
            return value.ToString(value >= 100 ? "0" : "0.#", culture) + " " + units[unit];
        }
    }
}
