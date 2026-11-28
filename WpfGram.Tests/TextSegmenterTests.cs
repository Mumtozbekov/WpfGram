using WpfGram.Rendering;

namespace WpfGram.Tests;

public class TextSegmenterTests
{
    private static List<TextSegment<string>> Split(string text, params (int Offset, int Length, string Tag)[] spans) =>
        TextSegmenter.Split(text, spans.Select(s => new TextSpan<string>(s.Offset, s.Length, s.Tag)));

    private static void AssertSegment(TextSegment<string> segment, string text, params string[] tags)
    {
        Assert.Equal(text, segment.Text);
        Assert.Equal(tags, segment.Tags);
    }

    [Fact]
    public void Text_without_entities_is_one_untagged_segment()
    {
        var segments = Split("hello");

        Assert.Single(segments);
        AssertSegment(segments[0], "hello");
    }

    [Fact]
    public void Empty_text_gives_no_segments()
    {
        Assert.Empty(Split(""));
    }

    [Fact]
    public void Nested_entities_are_split_and_ordered_outermost_first()
    {
        //            0123456789
        const string text = "bold link!";
        var segments = Split(text, (0, 10, "bold"), (5, 4, "link"));

        Assert.Equal(3, segments.Count);
        AssertSegment(segments[0], "bold ", "bold");
        AssertSegment(segments[1], "link", "bold", "link");
        AssertSegment(segments[2], "!", "bold");
    }

    [Fact]
    public void Order_of_tags_does_not_depend_on_input_order()
    {
        var segments = Split("bold link!", (5, 4, "link"), (0, 10, "bold"));

        AssertSegment(segments[1], "link", "bold", "link");
    }

    [Fact]
    public void Overlapping_entities_produce_three_regions()
    {
        // "abcdef": bold covers abcd, italic covers cdef
        var segments = Split("abcdef", (0, 4, "bold"), (2, 4, "italic"));

        Assert.Equal(3, segments.Count);
        AssertSegment(segments[0], "ab", "bold");
        AssertSegment(segments[1], "cd", "bold", "italic");
        AssertSegment(segments[2], "ef", "italic");
    }

    [Fact]
    public void Offsets_after_an_emoji_count_utf16_code_units()
    {
        // "😀" is a surrogate pair (2 code units), so "bold" starts at offset 3.
        const string text = "😀 bold text";
        Assert.Equal(2, "😀".Length);

        var segments = Split(text, (3, 4, "bold"));

        Assert.Equal(3, segments.Count);
        AssertSegment(segments[0], "😀 ");
        AssertSegment(segments[1], "bold", "bold");
        AssertSegment(segments[2], " text");
    }

    [Fact]
    public void Entity_covering_only_an_emoji_keeps_the_surrogate_pair()
    {
        var segments = Split("a😀b", (1, 2, "spoiler"));

        AssertSegment(segments[1], "😀", "spoiler");
    }

    [Fact]
    public void Boundary_inside_a_surrogate_pair_is_moved_to_keep_the_emoji_whole()
    {
        // Malformed offsets that would cut "😀" (index 1..2) in half.
        var startsInside = Split("a😀b", (2, 2, "bold"));
        var endsInside = Split("a😀b", (0, 2, "bold"));

        Assert.All(startsInside.Concat(endsInside), s => Assert.False(s.Text.Length > 0 && char.IsLowSurrogate(s.Text[0])));
        AssertSegment(startsInside[1], "😀b", "bold");
        AssertSegment(endsInside[0], "a😀", "bold");
    }

    [Fact]
    public void Empty_and_negative_length_entities_are_ignored()
    {
        var segments = Split("hello", (2, 0, "empty"), (1, -3, "negative"));

        Assert.Single(segments);
        AssertSegment(segments[0], "hello");
    }

    [Fact]
    public void Entity_at_the_end_of_the_text()
    {
        var segments = Split("see example.com", (4, 11, "url"));

        Assert.Equal(2, segments.Count);
        AssertSegment(segments[0], "see ");
        AssertSegment(segments[1], "example.com", "url");
    }

    [Fact]
    public void Entity_past_the_end_is_clamped()
    {
        var segments = Split("abc", (1, 100, "bold"));

        AssertSegment(segments[1], "bc", "bold");
    }

    [Fact]
    public void Segments_cover_the_whole_text_in_order()
    {
        const string text = "x 😀 *bold* _it_ https://a.b end";
        var segments = Split(text, (5, 6, "bold"), (12, 4, "italic"), (17, 11, "url"), (0, 1, "first"));

        Assert.Equal(text, string.Concat(segments.Select(s => s.Text)));
        for (int i = 1; i < segments.Count; i++)
            Assert.Equal(segments[i - 1].Start + segments[i - 1].Length, segments[i].Start);
    }
}

public class LinkPolicyTests
{
    [Theory]
    [InlineData("https://telegram.org/faq")]
    [InlineData("http://example.com")]
    [InlineData("tg://resolve?domain=telegram")]
    [InlineData("mailto:someone@example.com")]
    [InlineData("tel:+998901234567")]
    public void Allowed_schemes_are_accepted(string link)
    {
        Assert.True(LinkPolicy.TryGetSafeUri(link, addHttpsIfMissing: false, out var uri));
        Assert.NotNull(uri);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData(@"C:\Windows\System32\calc.exe")]
    [InlineData(@"\\server\share\file.exe")]
    [InlineData("ftp://example.com/file")]
    [InlineData("ms-settings:privacy")]
    [InlineData("")]
    [InlineData("   ")]
    public void Other_schemes_and_paths_are_rejected(string link)
    {
        Assert.False(LinkPolicy.TryGetSafeUri(link, addHttpsIfMissing: true, out _));
    }

    [Fact]
    public void Bare_domain_gets_https_only_when_asked()
    {
        Assert.True(LinkPolicy.TryGetSafeUri("example.com/page", addHttpsIfMissing: true, out var uri));
        Assert.Equal("https://example.com/page", uri!.AbsoluteUri);

        Assert.False(LinkPolicy.TryGetSafeUri("example.com/page", addHttpsIfMissing: false, out _));
    }

    [Fact]
    public void Email_and_phone_helpers_build_safe_links()
    {
        Assert.Equal("mailto:a@b.uz", LinkPolicy.ForEmail(" a@b.uz "));
        Assert.Equal("tel:+998901234567", LinkPolicy.ForPhone("+998 (90) 123-45-67"));
        Assert.True(LinkPolicy.TryGetSafeUri(LinkPolicy.ForPhone("+998 90 123 45 67"), false, out _));
    }
}
