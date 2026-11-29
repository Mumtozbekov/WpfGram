using WpfGram.Emoji;
using WpfGram.Media;

namespace WpfGram.Tests;

public class EmojiTextTests
{
    [Theory]
    [InlineData("😂", "😂")]
    [InlineData("  😂 ", "😂")]
    [InlineData("👍🏽", "👍🏽")]                 // with a skin tone: one grapheme
    [InlineData("👨‍👩‍👧", "👨‍👩‍👧")]             // ZWJ family
    [InlineData("❤️", "❤️")]                   // U+2764 + U+FE0F
    [InlineData("❤", "❤")]                     // without U+FE0F
    [InlineData("☕", "☕")]
    [InlineData("1️⃣", "1️⃣")]                  // keycap
    [InlineData("🇺🇿", "🇺🇿")]                  // flag
    public void Single_emoji_is_recognised(string text, string expected) => Assert.Equal(expected, EmojiText.SingleEmoji(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("😂😂")]          // two emoji
    [InlineData("😂 ok")]
    [InlineData("a")]
    [InlineData("1")]
    [InlineData("?")]
    [InlineData("©")]            // text presentation without U+FE0F
    public void Anything_else_is_not(string? text) => Assert.Null(EmojiText.SingleEmoji(text));
}

public class LruCacheTests
{
    [Fact]
    public void Drops_the_least_recently_used()
    {
        var cache = new LruCache<int, string>(2);
        var evicted = new List<int>();
        cache.Evicted += (k, _) => evicted.Add(k);

        cache.Set(1, "a");
        cache.Set(2, "b");
        Assert.True(cache.TryGet(1, out _)); // 1 is now the most recent
        cache.Set(3, "c");                   // drops 2

        Assert.Equal(new[] { 2 }, evicted);
        Assert.False(cache.TryGet(2, out _));
        Assert.True(cache.TryGet(1, out var one));
        Assert.Equal("a", one);
        Assert.Equal(2, cache.Count);
    }

    [Fact]
    public void Setting_an_existing_key_replaces_it_without_eviction()
    {
        var cache = new LruCache<int, string>(2);
        int evictions = 0;
        cache.Evicted += (_, _) => evictions++;
        cache.Set(1, "a");
        cache.Set(2, "b");
        cache.Set(1, "A");

        Assert.Equal(0, evictions);
        Assert.True(cache.TryGet(1, out var value));
        Assert.Equal("A", value);
        cache.Set(3, "c"); // 2 is the oldest now
        Assert.False(cache.TryGet(2, out _));
    }

    [Fact]
    public void Clear_and_capacity()
    {
        var cache = new LruCache<string, int>(1);
        cache.Set("x", 1);
        cache.Clear();
        Assert.Equal(0, cache.Count);
        Assert.Throws<ArgumentOutOfRangeException>(() => new LruCache<int, int>(0));
    }
}

public class StickerVisualTests
{
    [Theory]
    [InlineData(StickerKind.Webp, ThumbnailKind.Webp, StillSource.Thumbnail)]
    [InlineData(StickerKind.Webp, ThumbnailKind.None, StillSource.StickerFile)]
    [InlineData(StickerKind.Webp, ThumbnailKind.Tgs, StillSource.StickerFile)]
    [InlineData(StickerKind.Tgs, ThumbnailKind.Webp, StillSource.Thumbnail)]
    [InlineData(StickerKind.Tgs, ThumbnailKind.Tgs, StillSource.None)]      // Lottie only: the emoji is shown
    [InlineData(StickerKind.Tgs, ThumbnailKind.None, StillSource.None)]
    [InlineData(StickerKind.Webm, ThumbnailKind.Jpeg, StillSource.Thumbnail)]
    [InlineData(StickerKind.Webm, ThumbnailKind.Webm, StillSource.None)]    // VP9: nothing WPF can draw
    [InlineData(StickerKind.Webm, ThumbnailKind.Png, StillSource.Thumbnail)]
    public void Still_picture_source(StickerKind sticker, ThumbnailKind thumbnail, StillSource expected) =>
        Assert.Equal(expected, StickerVisual.StillFor(sticker, thumbnail));

    [Fact]
    public void Only_tgs_animates_on_hover()
    {
        Assert.True(StickerVisual.AnimatesOnHover(StickerKind.Tgs));
        Assert.False(StickerVisual.AnimatesOnHover(StickerKind.Webp));
        Assert.False(StickerVisual.AnimatesOnHover(StickerKind.Webm)); // thumbnail only for now
    }
}
