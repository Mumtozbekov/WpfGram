using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace WpfGram.Emoji
{
    /// <summary>One emoji of the panel: the base form, its English name and the five skin tone variants (if any).</summary>
    public sealed record EmojiEntry(string Emoji, string Name, IReadOnlyList<string> Variants)
    {
        public bool HasSkinTones => Variants.Count == SkinTones.Count;

        /// <summary>The variant for <paramref name="tone"/>, or the base form for None / no variants.</summary>
        public string WithTone(SkinTone tone) =>
            tone == SkinTone.None || !HasSkinTones ? Emoji : Variants[(int)tone - 1];
    }

    public sealed record EmojiCategory(string Id, IReadOnlyList<EmojiEntry> Emoji);

    /// <summary>
    /// The panel's emoji (Assets/Emoji/emoji.json, generated from Unicode's emoji-test.txt by
    /// tools/emoji/generate_emoji_json.py). Pure: no WPF, so it is unit tested.
    /// </summary>
    public sealed class EmojiCatalog
    {
        private readonly Dictionary<string, EmojiEntry> _byEmoji;

        private EmojiCatalog(string source, IReadOnlyList<EmojiCategory> categories)
        {
            Source = source;
            Categories = categories;
            // Base forms, variants and the forms without U+FE0F all lead to the entry.
            _byEmoji = new Dictionary<string, EmojiEntry>(StringComparer.Ordinal);
            foreach (var entry in categories.SelectMany(c => c.Emoji))
            {
                foreach (var form in entry.Variants.Prepend(entry.Emoji))
                {
                    _byEmoji.TryAdd(form, entry);
                    _byEmoji.TryAdd(SkinTones.WithoutVariationSelector(form), entry);
                }
            }
        }

        /// <summary>"emoji-test.txt 15.1".</summary>
        public string Source { get; }

        public IReadOnlyList<EmojiCategory> Categories { get; }

        public int Count => Categories.Sum(c => c.Emoji.Count);

        /// <summary>The entry of an emoji in any of its forms (base, toned, without U+FE0F); null if unknown.</summary>
        public EmojiEntry? Find(string emoji)
        {
            if (string.IsNullOrEmpty(emoji))
                return null;
            return _byEmoji.TryGetValue(emoji, out var entry)
                || _byEmoji.TryGetValue(SkinTones.WithoutVariationSelector(emoji), out entry)
                    ? entry
                    : null;
        }

        /// <summary>True if the panel's font can draw it (it is in the catalog).</summary>
        public bool Contains(string emoji) => Find(emoji) != null;

        /// <summary>Emoji whose English name contains every word of <paramref name="query"/> (offline search).</summary>
        public IReadOnlyList<EmojiEntry> SearchNames(string query, int limit = 200)
        {
            var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (words.Length == 0)
                return Array.Empty<EmojiEntry>();
            return Categories.SelectMany(c => c.Emoji)
                .Where(e => words.All(w => e.Name.Contains(w, StringComparison.OrdinalIgnoreCase)))
                .Take(limit)
                .ToArray();
        }

        /// <exception cref="JsonException">Not the generator's format.</exception>
        public static EmojiCatalog Parse(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string source = root.TryGetProperty("source", out var s) ? s.GetString() ?? string.Empty : string.Empty;
            if (!root.TryGetProperty("categories", out var cats) || cats.ValueKind != JsonValueKind.Array)
                throw new JsonException("emoji.json: no \"categories\" array");

            var categories = new List<EmojiCategory>();
            foreach (var cat in cats.EnumerateArray())
            {
                string id = cat.GetProperty("id").GetString() ?? throw new JsonException("emoji.json: category without id");
                var list = new List<EmojiEntry>();
                foreach (var e in cat.GetProperty("emoji").EnumerateArray())
                {
                    string emoji = e.GetProperty("e").GetString() ?? string.Empty;
                    if (emoji.Length == 0)
                        continue;
                    string name = e.TryGetProperty("n", out var n) ? n.GetString() ?? string.Empty : string.Empty;
                    IReadOnlyList<string> variants = Array.Empty<string>();
                    if (e.TryGetProperty("v", out var v) && v.ValueKind == JsonValueKind.Array)
                    {
                        var forms = v.EnumerateArray().Select(x => x.GetString() ?? string.Empty).ToArray();
                        // Five tones or none: a partial list could not be mapped to tones.
                        if (forms.Length == SkinTones.Count && forms.All(f => f.Length > 0))
                            variants = forms;
                    }
                    list.Add(new EmojiEntry(emoji, name, variants));
                }
                categories.Add(new EmojiCategory(id, list));
            }
            return new EmojiCatalog(source, categories);
        }
    }

    /// <summary>Fitzpatrick skin tone modifiers U+1F3FB..U+1F3FF.</summary>
    public enum SkinTone
    {
        None = 0,
        Light = 1,
        MediumLight = 2,
        Medium = 3,
        MediumDark = 4,
        Dark = 5,
    }

    public static class SkinTones
    {
        public const int Count = 5;
        private const int First = 0x1F3FB;
        private const int Last = 0x1F3FF;
        private const char VariationSelector16 = '️';

        public static bool IsModifier(int codePoint) => codePoint is >= First and <= Last;

        public static string Modifier(SkinTone tone) =>
            tone == SkinTone.None ? string.Empty : char.ConvertFromUtf32(First + (int)tone - 1);

        /// <summary>The tone of the emoji: the one modifier it uses everywhere; None if it has none or mixes tones.</summary>
        public static SkinTone ToneOf(string emoji)
        {
            SkinTone found = SkinTone.None;
            foreach (int cp in CodePoints(emoji))
            {
                if (!IsModifier(cp))
                    continue;
                var tone = (SkinTone)(cp - First + 1);
                if (found != SkinTone.None && found != tone)
                    return SkinTone.None;
                found = tone;
            }
            return found;
        }

        /// <summary>The emoji without its skin tone modifiers ("👋🏽" → "👋").</summary>
        public static string Strip(string emoji)
        {
            if (string.IsNullOrEmpty(emoji))
                return emoji;
            var sb = new StringBuilder(emoji.Length);
            foreach (int cp in CodePoints(emoji))
            {
                if (!IsModifier(cp))
                    sb.Append(char.ConvertFromUtf32(cp));
            }
            return sb.ToString();
        }

        public static string WithoutVariationSelector(string emoji) =>
            emoji.IndexOf(VariationSelector16) < 0 ? emoji : emoji.Replace(VariationSelector16.ToString(), string.Empty);

        private static IEnumerable<int> CodePoints(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                {
                    yield return char.ConvertToUtf32(s[i], s[i + 1]);
                    i++;
                }
                else
                {
                    yield return s[i];
                }
            }
        }
    }

    /// <summary>The "recent" row of the panel, kept in settings.json.</summary>
    public static class RecentEmoji
    {
        public const int Max = 30;

        /// <summary>
        /// <paramref name="emoji"/> first, then the others; a recent use of the same emoji in another skin
        /// tone is replaced. At most <paramref name="max"/>.
        /// </summary>
        public static IReadOnlyList<string> Push(IEnumerable<string>? recent, string emoji, int max = Max)
        {
            ArgumentNullException.ThrowIfNull(emoji);
            string key = Key(emoji);
            return new[] { emoji }
                .Concat((recent ?? Enumerable.Empty<string>()).Where(e => !string.IsNullOrEmpty(e) && Key(e) != key))
                .Take(Math.Max(1, max))
                .ToArray();
        }

        private static string Key(string emoji) => SkinTones.WithoutVariationSelector(SkinTones.Strip(emoji));
    }

    /// <summary>A row of the virtualized emoji list: a section header, or up to <c>perRow</c> cells.</summary>
    public sealed record EmojiGridRow<T>(int Section, string? Header, IReadOnlyList<T> Cells)
    {
        public bool IsHeader => Header != null;
    }

    /// <summary>
    /// Lays the sections out as rows for a VirtualizingStackPanel (a virtualizing wrap panel in effect):
    /// only the rows on screen get UI elements, so thousands of emoji scroll smoothly.
    /// </summary>
    public static class EmojiGridLayout
    {
        /// <param name="sections">(header text or null for none, cells) in display order; empty sections are skipped.</param>
        public static IReadOnlyList<EmojiGridRow<T>> BuildRows<T>(IEnumerable<(string? Header, IReadOnlyList<T> Cells)> sections, int perRow)
        {
            if (perRow <= 0)
                throw new ArgumentOutOfRangeException(nameof(perRow));
            var rows = new List<EmojiGridRow<T>>();
            int section = -1;
            foreach (var (header, cells) in sections)
            {
                section++;
                if (cells == null || cells.Count == 0)
                    continue;
                if (header != null)
                    rows.Add(new EmojiGridRow<T>(section, header, Array.Empty<T>()));
                for (int i = 0; i < cells.Count; i += perRow)
                    rows.Add(new EmojiGridRow<T>(section, null, cells.Skip(i).Take(perRow).ToArray()));
            }
            return rows;
        }

        /// <summary>Vertical offset of the first row of <paramref name="section"/> (rows have fixed heights).</summary>
        public static double OffsetOf<T>(IReadOnlyList<EmojiGridRow<T>> rows, int section, double headerHeight, double rowHeight)
        {
            double offset = 0;
            foreach (var row in rows)
            {
                if (row.Section == section)
                    return offset;
                offset += row.IsHeader ? headerHeight : rowHeight;
            }
            return offset;
        }

        /// <summary>The section shown at the top of the viewport at <paramref name="offset"/>; -1 for no rows.</summary>
        public static int SectionAt<T>(IReadOnlyList<EmojiGridRow<T>> rows, double offset, double headerHeight, double rowHeight)
        {
            double y = 0;
            int section = -1;
            foreach (var row in rows)
            {
                section = row.Section;
                y += row.IsHeader ? headerHeight : rowHeight;
                if (y > offset + 0.5)
                    return section;
            }
            return section;
        }
    }
}
