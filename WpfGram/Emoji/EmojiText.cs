using System.Globalization;

namespace WpfGram.Emoji
{
    /// <summary>Is the composer text a single emoji (then stickers for it are suggested)?</summary>
    public static class EmojiText
    {
        /// <summary>
        /// The emoji if <paramref name="text"/> is exactly one emoji grapheme (spaces around it allowed),
        /// otherwise null. Pictographs from U+1F000 up, the U+2600–U+27BF symbols, keycaps and anything
        /// with U+FE0F count; letters, digits and punctuation alone do not.
        /// </summary>
        public static string? SingleEmoji(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;
            string trimmed = text.Trim();
            var elements = StringInfo.GetTextElementEnumerator(trimmed);
            if (!elements.MoveNext())
                return null;
            string first = elements.GetTextElement();
            if (elements.MoveNext())
                return null; // more than one grapheme
            return LooksLikeEmoji(first) ? first : null;
        }

        private static bool LooksLikeEmoji(string grapheme)
        {
            if (grapheme.Contains('️') || grapheme.Contains('⃣'))
                return true; // emoji presentation selector, keycap
            for (int i = 0; i < grapheme.Length; i++)
            {
                int cp = char.IsHighSurrogate(grapheme[i]) && i + 1 < grapheme.Length
                    ? char.ConvertToUtf32(grapheme[i], grapheme[++i])
                    : grapheme[i];
                if (cp >= 0x1F000 && cp <= 0x1FAFF)
                    return true;
                if (cp >= 0x2600 && cp <= 0x27BF)
                    return true;
            }
            return false;
        }
    }
}
