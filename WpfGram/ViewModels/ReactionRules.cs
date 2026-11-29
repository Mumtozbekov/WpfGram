using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace WpfGram.ViewModels
{
    /// <summary>
    /// One reaction under a message as shown: its key (see <see cref="ReactionRules.EmojiKey"/>), how many
    /// people chose it, whether I did, and the ids of the last senders (TDLib fills them in small chats only).
    /// </summary>
    public sealed record ReactionState(string Key, int Count, bool IsChosen, IReadOnlyList<long> RecentSenders)
    {
        public ReactionState(string key, int count, bool isChosen) : this(key, count, isChosen, Array.Empty<long>()) { }
    }

    /// <summary>
    /// Pure rules for message reactions (no TDLib or WPF types, so they are unit tested): the optimistic
    /// toggle, when avatars replace the count, the quick-reaction row and the compact count.
    /// </summary>
    /// <remarks>
    /// A reaction is identified by a string key: "e:" + the emoji for ReactionTypeEmoji, "c:" + the id for
    /// ReactionTypeCustomEmoji. ReactionService converts between keys and TDLib's ReactionType.
    /// </remarks>
    public static class ReactionRules
    {
        /// <summary>Reactions in the quick row (hover and the context menu); the rest are behind "more".</summary>
        public const int QuickCount = 7;

        /// <summary>At most this many mini avatars replace the count of a reaction.</summary>
        public const int MaxAvatars = 3;

        /// <summary>How many reactions a user may choose on one message: Telegram allows 1, Premium 3.</summary>
        public static int MaxChosen(bool isPremium) => isPremium ? 3 : 1;

        private const string EmojiPrefix = "e:";
        private const string CustomPrefix = "c:";

        public static string EmojiKey(string emoji) => EmojiPrefix + emoji;

        public static string CustomEmojiKey(long customEmojiId) => CustomPrefix + customEmojiId.ToString(CultureInfo.InvariantCulture);

        /// <summary>The emoji of an "e:" key, otherwise null.</summary>
        public static string? EmojiOf(string key) =>
            key.StartsWith(EmojiPrefix, StringComparison.Ordinal) && key.Length > EmojiPrefix.Length ? key[EmojiPrefix.Length..] : null;

        /// <summary>The custom emoji id of a "c:" key, otherwise null.</summary>
        public static long? CustomEmojiIdOf(string key) =>
            key.StartsWith(CustomPrefix, StringComparison.Ordinal)
            && long.TryParse(key.AsSpan(CustomPrefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out long id)
                ? id
                : null;

        /// <summary>
        /// The reactions right after I clicked <paramref name="key"/>, before TDLib answers: a chosen
        /// reaction is taken back (count − 1, gone at 0); otherwise it is added (count + 1, or a new reaction
        /// at the end). With more than <paramref name="maxChosen"/> chosen, the earliest other chosen ones are
        /// taken back, as Telegram does. <paramref name="myId"/> is added to / removed from the recent senders.
        /// </summary>
        public static IReadOnlyList<ReactionState> Toggle(IReadOnlyList<ReactionState> current, string key, long myId, int maxChosen)
        {
            ArgumentNullException.ThrowIfNull(current);
            ArgumentNullException.ThrowIfNull(key);
            maxChosen = Math.Max(1, maxChosen);

            var result = current.ToList();
            int index = result.FindIndex(r => r.Key == key);

            if (index >= 0 && result[index].IsChosen)
            {
                Unchoose(result, index, myId);
                return result;
            }

            if (index >= 0)
            {
                var r = result[index];
                result[index] = r with { Count = r.Count + 1, IsChosen = true, RecentSenders = WithSender(r.RecentSenders, myId) };
            }
            else
            {
                result.Add(new ReactionState(key, 1, true, myId != 0 ? new[] { myId } : Array.Empty<long>()));
            }

            // Too many chosen: take back the earliest others (list order) until the limit holds.
            while (result.Count(r => r.IsChosen) > maxChosen)
            {
                int other = result.FindIndex(r => r.IsChosen && r.Key != key);
                if (other < 0)
                    break;
                Unchoose(result, other, myId);
            }
            return result;
        }

        private static void Unchoose(List<ReactionState> list, int index, long myId)
        {
            var r = list[index];
            if (r.Count <= 1)
            {
                list.RemoveAt(index);
                return;
            }
            list[index] = r with { Count = r.Count - 1, IsChosen = false, RecentSenders = r.RecentSenders.Where(id => id != myId).ToArray() };
        }

        private static IReadOnlyList<long> WithSender(IReadOnlyList<long> senders, long myId)
        {
            if (myId == 0)
                return senders;
            return new[] { myId }.Concat(senders.Where(id => id != myId)).ToArray();
        }

        /// <summary>
        /// Mini avatars instead of the count: when every sender is known (TDLib lists them only in small
        /// chats), there are at most <see cref="MaxAvatars"/>, and the chat is not a channel (anonymous).
        /// </summary>
        public static bool ShowAvatars(ReactionState reaction, bool isChannel) =>
            !isChannel
            && reaction.Count > 0
            && reaction.Count <= MaxAvatars
            && reaction.RecentSenders.Count >= reaction.Count;

        /// <summary>The senders whose avatars are drawn (at most <see cref="MaxAvatars"/>).</summary>
        public static IReadOnlyList<long> AvatarSenders(ReactionState reaction) =>
            reaction.RecentSenders.Take(MaxAvatars).ToArray();

        /// <summary>
        /// Every available reaction in display order (top, then recent, then popular, no repeats); the first
        /// <see cref="QuickCount"/> make the quick row.
        /// </summary>
        public static IReadOnlyList<string> Available(IEnumerable<string>? top, IEnumerable<string>? recent, IEnumerable<string>? popular)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var result = new List<string>();
            foreach (var key in (top ?? Enumerable.Empty<string>())
                         .Concat(recent ?? Enumerable.Empty<string>())
                         .Concat(popular ?? Enumerable.Empty<string>()))
            {
                if (!string.IsNullOrEmpty(key) && seen.Add(key))
                    result.Add(key);
            }
            return result;
        }

        public static IReadOnlyList<string> Quick(IReadOnlyList<string> available) => available.Take(QuickCount).ToArray();

        /// <summary>
        /// The reaction a double click toggles: the account's default reaction (UpdateDefaultReactionType)
        /// if the message accepts it, otherwise none.
        /// </summary>
        public static string? DoubleClickReaction(string? defaultKey, IReadOnlyCollection<string> available) =>
            defaultKey != null && available.Contains(defaultKey) ? defaultKey : null;

        /// <summary>999 → "999", 1 234 → "1.2K", 12 345 → "12K", 1 500 000 → "1.5M" (invariant digits).</summary>
        public static string FormatCount(int count)
        {
            if (count < 1000)
                return Math.Max(0, count).ToString(CultureInfo.InvariantCulture);
            if (count < 1_000_000)
                return Compact(count / 1000.0) + "K";
            return Compact(count / 1_000_000.0) + "M";
        }

        // One decimal below 10 ("1.2"), none above ("12"); never rounds up past the real value.
        private static string Compact(double value)
        {
            double truncated = value < 10 ? Math.Floor(value * 10) / 10 : Math.Floor(value);
            return truncated.ToString(value < 10 ? "0.#" : "0", CultureInfo.InvariantCulture);
        }
    }
}
