using WpfGram.ViewModels;

namespace WpfGram.Tests;

public class ReactionRulesTests
{
    private const long Me = 42;
    private static readonly string Like = ReactionRules.EmojiKey("👍");
    private static readonly string Heart = ReactionRules.EmojiKey("❤");
    private static readonly string Fire = ReactionRules.EmojiKey("🔥");

    [Fact]
    public void Keys_round_trip()
    {
        Assert.Equal("👍", ReactionRules.EmojiOf(Like));
        Assert.Null(ReactionRules.CustomEmojiIdOf(Like));

        string custom = ReactionRules.CustomEmojiKey(5368324170671202286);
        Assert.Equal(5368324170671202286, ReactionRules.CustomEmojiIdOf(custom));
        Assert.Null(ReactionRules.EmojiOf(custom));

        Assert.Null(ReactionRules.EmojiOf("e:"));
        Assert.Null(ReactionRules.CustomEmojiIdOf("c:abc"));
    }

    [Fact]
    public void Adding_a_new_reaction_appends_it_chosen_with_me_as_sender()
    {
        var before = new[] { new ReactionState(Heart, 3, false) };
        var after = ReactionRules.Toggle(before, Like, Me, maxChosen: 1);

        Assert.Equal(2, after.Count);
        Assert.Equal(before[0], after[0]);
        Assert.Equal(Like, after[1].Key);
        Assert.Equal(1, after[1].Count);
        Assert.True(after[1].IsChosen);
        Assert.Equal(new[] { Me }, after[1].RecentSenders);
    }

    [Fact]
    public void Adding_to_an_existing_reaction_increments_it_and_puts_me_first()
    {
        var before = new[] { new ReactionState(Like, 2, false, new long[] { 7, 8 }) };
        var after = ReactionRules.Toggle(before, Like, Me, 1);

        Assert.Single(after);
        Assert.Equal(3, after[0].Count);
        Assert.True(after[0].IsChosen);
        Assert.Equal(new long[] { Me, 7, 8 }, after[0].RecentSenders);
    }

    [Fact]
    public void Removing_my_reaction_decrements_it_or_drops_it_at_zero()
    {
        var shared = new[] { new ReactionState(Like, 3, true, new long[] { Me, 7, 8 }) };
        var after = ReactionRules.Toggle(shared, Like, Me, 1);
        Assert.Single(after);
        Assert.Equal(2, after[0].Count);
        Assert.False(after[0].IsChosen);
        Assert.Equal(new long[] { 7, 8 }, after[0].RecentSenders);

        var onlyMine = new[] { new ReactionState(Like, 1, true, new long[] { Me }), new ReactionState(Heart, 1, false) };
        after = ReactionRules.Toggle(onlyMine, Like, Me, 1);
        Assert.Equal(new[] { Heart }, after.Select(r => r.Key));
    }

    [Fact]
    public void Without_premium_a_new_reaction_replaces_my_previous_one()
    {
        var before = new[] { new ReactionState(Heart, 2, true, new long[] { Me, 9 }), new ReactionState(Like, 1, false) };
        var after = ReactionRules.Toggle(before, Like, Me, maxChosen: 1);

        Assert.Equal(2, after.Count);
        Assert.Equal(new ReactionState(Heart, 1, false), after[0] with { RecentSenders = Array.Empty<long>() });
        Assert.Equal(new long[] { 9 }, after[0].RecentSenders);
        Assert.Equal(2, after[1].Count);
        Assert.True(after[1].IsChosen);
        Assert.Single(after, r => r.IsChosen);
    }

    [Fact]
    public void Premium_keeps_up_to_three_and_drops_the_earliest()
    {
        var before = new[]
        {
            new ReactionState(Heart, 1, true),
            new ReactionState(Like, 1, true),
            new ReactionState(Fire, 1, true),
        };
        string party = ReactionRules.EmojiKey("🎉");
        var after = ReactionRules.Toggle(before, party, Me, ReactionRules.MaxChosen(isPremium: true));

        Assert.Equal(new[] { Like, Fire, party }, after.Select(r => r.Key)); // ❤ (count 1) is gone
        Assert.Equal(3, after.Count(r => r.IsChosen));
    }

    [Fact]
    public void Toggle_does_not_change_the_input()
    {
        var before = new List<ReactionState> { new(Like, 1, true) };
        ReactionRules.Toggle(before, Like, Me, 1);
        Assert.Equal(new ReactionState(Like, 1, true), before.Single());
    }

    [Theory]
    [InlineData(1, 1, false, true)]
    [InlineData(3, 3, false, true)]
    [InlineData(4, 4, false, false)] // more than three: the count
    [InlineData(3, 2, false, false)] // not every sender known (a big chat): the count
    [InlineData(2, 2, true, false)]  // channel: anonymous
    [InlineData(0, 0, false, false)]
    public void Avatars_replace_the_count_only_in_small_chats(int count, int senders, bool channel, bool expected)
    {
        var state = new ReactionState(Like, count, false, Enumerable.Range(1, senders).Select(i => (long)i).ToArray());
        Assert.Equal(expected, ReactionRules.ShowAvatars(state, channel));
    }

    [Fact]
    public void At_most_three_avatars()
    {
        var state = new ReactionState(Like, 5, false, new long[] { 1, 2, 3, 4, 5 });
        Assert.Equal(new long[] { 1, 2, 3 }, ReactionRules.AvatarSenders(state));
    }

    [Fact]
    public void Available_merges_top_recent_popular_without_repeats_and_quick_takes_seven()
    {
        var top = new[] { "e:1", "e:2", "e:3" };
        var recent = new[] { "e:2", "e:4" };
        var popular = new[] { "e:1", "e:5", "e:6", "e:7", "e:8", "", "e:9" };

        var all = ReactionRules.Available(top, recent, popular);
        Assert.Equal(new[] { "e:1", "e:2", "e:3", "e:4", "e:5", "e:6", "e:7", "e:8", "e:9" }, all);
        Assert.Equal(all.Take(7), ReactionRules.Quick(all));
        Assert.Empty(ReactionRules.Available(null, null, null));
    }

    [Fact]
    public void Double_click_uses_the_default_only_when_the_message_takes_it()
    {
        var available = new[] { Like, Heart };
        Assert.Equal(Heart, ReactionRules.DoubleClickReaction(Heart, available));
        Assert.Null(ReactionRules.DoubleClickReaction(Fire, available));
        Assert.Null(ReactionRules.DoubleClickReaction(null, available));
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(999, "999")]
    [InlineData(1000, "1K")]
    [InlineData(1234, "1.2K")]
    [InlineData(1999, "1.9K")] // truncated, never rounded up
    [InlineData(12345, "12K")]
    [InlineData(999_999, "999K")]
    [InlineData(1_500_000, "1.5M")]
    [InlineData(25_000_000, "25M")]
    public void Counts_are_compact(int count, string expected) => Assert.Equal(expected, ReactionRules.FormatCount(count));
}
