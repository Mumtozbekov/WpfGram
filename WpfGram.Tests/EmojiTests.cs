using System.Text.Json;

using WpfGram.Emoji;

namespace WpfGram.Tests;

public class EmojiCatalogTests
{
    private const string Sample = """
        {"source":"emoji-test.txt 15.1","categories":[
          {"id":"smileys","emoji":[{"e":"😀","n":"grinning face"},{"e":"☺️","n":"smiling face"}]},
          {"id":"people","emoji":[
            {"e":"👋","n":"waving hand","v":["👋🏻","👋🏼","👋🏽","👋🏾","👋🏿"]},
            {"e":"🙂","n":"partial tones","v":["a","b"]}]},
          {"id":"flags","emoji":[]}]}
        """;

    [Fact]
    public void Parses_categories_entries_and_variants()
    {
        var catalog = EmojiCatalog.Parse(Sample);

        Assert.Equal("emoji-test.txt 15.1", catalog.Source);
        Assert.Equal(new[] { "smileys", "people", "flags" }, catalog.Categories.Select(c => c.Id));
        Assert.Equal(4, catalog.Count);

        var wave = catalog.Categories[1].Emoji[0];
        Assert.Equal("waving hand", wave.Name);
        Assert.True(wave.HasSkinTones);
        Assert.Equal("👋🏽", wave.WithTone(SkinTone.Medium));
        Assert.Equal("👋", wave.WithTone(SkinTone.None));

        // A list that is not exactly five tones is ignored.
        Assert.False(catalog.Categories[1].Emoji[1].HasSkinTones);
    }

    [Fact]
    public void Find_works_for_every_form()
    {
        var catalog = EmojiCatalog.Parse(Sample);
        var wave = catalog.Find("👋");
        Assert.NotNull(wave);
        Assert.Same(wave, catalog.Find("👋🏿"));
        Assert.Same(catalog.Find("☺️"), catalog.Find("☺")); // without U+FE0F
        Assert.Null(catalog.Find("🫩"));
        Assert.Null(catalog.Find(""));
    }

    [Fact]
    public void Search_by_english_name_needs_every_word()
    {
        var catalog = EmojiCatalog.Parse(Sample);
        Assert.Equal(new[] { "😀", "☺️" }, catalog.SearchNames("face").Select(e => e.Emoji));
        Assert.Equal(new[] { "😀" }, catalog.SearchNames("GRINNING face").Select(e => e.Emoji));
        Assert.Empty(catalog.SearchNames("   "));
    }

    [Theory]
    [InlineData("""{"emoji":[]}""")]
    [InlineData("""{"categories":[{"emoji":[]}]}""")]
    [InlineData("not json")]
    public void Malformed_json_throws(string json) =>
        Assert.ThrowsAny<Exception>(() => EmojiCatalog.Parse(json));

    /// <summary>The generated Assets/Emoji/emoji.json: the panel's 10 sections and 3000+ emoji with tones.</summary>
    [Fact]
    public void Generated_resource_is_complete()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "WpfGram.sln")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var catalog = EmojiCatalog.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "WpfGram", "Assets", "Emoji", "emoji.json")));

        Assert.Equal(new[] { "smileys", "people", "nature", "food", "activity", "travel", "objects", "symbols", "flags" },
            catalog.Categories.Select(c => c.Id));
        Assert.All(catalog.Categories, c => Assert.NotEmpty(c.Emoji));

        int withTones = catalog.Categories.SelectMany(c => c.Emoji).Count(e => e.HasSkinTones);
        int total = catalog.Count + withTones * SkinTones.Count;
        Assert.True(total > 3000, $"{total} emoji");

        // Tone variants are nested, never listed on their own.
        Assert.DoesNotContain(catalog.Categories.SelectMany(c => c.Emoji), e => SkinTones.ToneOf(e.Emoji) != SkinTone.None);
        Assert.True(catalog.Find("👍")!.HasSkinTones);
        Assert.Equal("😀", catalog.Categories[0].Emoji[0].Emoji);
    }
}

public class SkinToneTests
{
    [Theory]
    [InlineData("👋", SkinTone.None)]
    [InlineData("👋🏻", SkinTone.Light)]
    [InlineData("👋🏿", SkinTone.Dark)]
    [InlineData("🧑🏽‍🤝‍🧑🏽", SkinTone.Medium)]   // same tone twice
    [InlineData("🧑🏻‍🤝‍🧑🏿", SkinTone.None)]     // mixed tones
    [InlineData("🏽", SkinTone.Medium)]           // the modifier alone
    [InlineData("", SkinTone.None)]
    public void Tone_of(string emoji, SkinTone expected) => Assert.Equal(expected, SkinTones.ToneOf(emoji));

    [Theory]
    [InlineData("👋🏽", "👋")]
    [InlineData("🧑🏽‍🤝‍🧑🏽", "🧑‍🤝‍🧑")]
    [InlineData("👨🏾‍🦰", "👨‍🦰")]
    [InlineData("😀", "😀")]
    [InlineData("", "")]
    public void Strip_removes_every_modifier(string emoji, string expected) => Assert.Equal(expected, SkinTones.Strip(emoji));

    [Fact]
    public void Modifiers_are_U1F3FB_to_U1F3FF()
    {
        Assert.Equal("\U0001F3FB", SkinTones.Modifier(SkinTone.Light));
        Assert.Equal("\U0001F3FF", SkinTones.Modifier(SkinTone.Dark));
        Assert.Equal("", SkinTones.Modifier(SkinTone.None));
        Assert.True(SkinTones.IsModifier(0x1F3FD));
        Assert.False(SkinTones.IsModifier(0x1F3FA));
        Assert.False(SkinTones.IsModifier(0x1F400));
    }

    [Fact]
    public void Variation_selector_is_removed()
    {
        Assert.Equal("❤", SkinTones.WithoutVariationSelector("❤️"));
        Assert.Equal("👋", SkinTones.WithoutVariationSelector("👋"));
    }
}

public class RecentEmojiTests
{
    [Fact]
    public void New_emoji_goes_first_and_a_repeat_moves_up()
    {
        var recent = RecentEmoji.Push(new[] { "😀", "👍", "🔥" }, "👍");
        Assert.Equal(new[] { "👍", "😀", "🔥" }, recent);
        Assert.Equal(new[] { "❤️", "👍", "😀", "🔥" }, RecentEmoji.Push(recent, "❤️"));
    }

    [Fact]
    public void Another_skin_tone_replaces_the_old_one()
    {
        var recent = RecentEmoji.Push(new[] { "😀", "👋🏻" }, "👋🏿");
        Assert.Equal(new[] { "👋🏿", "😀" }, recent);
        Assert.Equal(new[] { "❤", "👋🏿" }, RecentEmoji.Push(new[] { "❤️", "👋🏿" }, "❤")); // FE0F or not: one emoji
    }

    [Fact]
    public void Keeps_at_most_thirty()
    {
        var many = Enumerable.Range(0, 40).Select(i => char.ConvertFromUtf32(0x1F600 + i)).ToArray();
        var recent = RecentEmoji.Push(many, "👍");
        Assert.Equal(RecentEmoji.Max, recent.Count);
        Assert.Equal("👍", recent[0]);
        Assert.Equal(many[28], recent[^1]);
    }

    [Fact]
    public void Null_and_empty_entries_are_dropped()
    {
        Assert.Equal(new[] { "👍" }, RecentEmoji.Push(null, "👍"));
        Assert.Equal(new[] { "👍", "😀" }, RecentEmoji.Push(new[] { "", "😀" }, "👍"));
    }

    [Fact]
    public void Survives_a_settings_round_trip()
    {
        var settings = new WpfGram.Shell.AppSettings { RecentEmoji = RecentEmoji.Push(null, "👋🏽").ToArray() };
        string path = Path.Combine(Path.GetTempPath(), $"wpfgram-emoji-{Guid.NewGuid():N}.json");
        try
        {
            settings.Save(path);
            Assert.Equal(new[] { "👋🏽" }, WpfGram.Shell.AppSettings.Load(path).RecentEmoji);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class EmojiGridLayoutTests
{
    private static readonly (string?, IReadOnlyList<int>)[] Sections =
    {
        ("Recent", Array.Empty<int>()),          // empty: no header, no rows
        ("Smileys", Enumerable.Range(0, 17).ToArray()),
        ("People", new[] { 100, 101 }),
    };

    [Fact]
    public void Rows_have_a_header_then_full_rows_and_a_short_last_one()
    {
        var rows = EmojiGridLayout.BuildRows(Sections, perRow: 8);

        Assert.Equal(6, rows.Count);
        Assert.True(rows[0].IsHeader);
        Assert.Equal("Smileys", rows[0].Header);
        Assert.Equal(8, rows[1].Cells.Count);
        Assert.Equal(8, rows[2].Cells.Count);
        Assert.Equal(new[] { 16 }, rows[3].Cells);
        Assert.Equal("People", rows[4].Header);
        Assert.Equal(new[] { 100, 101 }, rows[5].Cells);
        // Section numbers stay those of the input, even when a section is skipped.
        Assert.Equal(new[] { 1, 1, 1, 1, 2, 2 }, rows.Select(r => r.Section));
    }

    [Fact]
    public void Sections_without_a_header_have_only_cell_rows()
    {
        var rows = EmojiGridLayout.BuildRows(new (string?, IReadOnlyList<int>)[] { (null, new[] { 1, 2, 3 }) }, 2);
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.False(r.IsHeader));
    }

    [Fact]
    public void Offsets_and_section_at_offset_use_the_fixed_heights()
    {
        var rows = EmojiGridLayout.BuildRows(Sections, 8);
        // Smileys: header 30 + 3 rows of 42 = 156, then People.
        Assert.Equal(0, EmojiGridLayout.OffsetOf(rows, 1, 30, 42));
        Assert.Equal(156, EmojiGridLayout.OffsetOf(rows, 2, 30, 42));

        Assert.Equal(1, EmojiGridLayout.SectionAt(rows, 0, 30, 42));
        Assert.Equal(1, EmojiGridLayout.SectionAt(rows, 155, 30, 42));
        Assert.Equal(2, EmojiGridLayout.SectionAt(rows, 156, 30, 42));
        Assert.Equal(2, EmojiGridLayout.SectionAt(rows, 10_000, 30, 42));
        Assert.Equal(-1, EmojiGridLayout.SectionAt(Array.Empty<EmojiGridRow<int>>(), 0, 30, 42));
    }

    [Fact]
    public void Per_row_must_be_positive() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => EmojiGridLayout.BuildRows(Sections, 0));
}
