using WpfGram.ViewModels;

namespace WpfGram.Tests;

public class BubbleFooterRulesTests
{
    [Theory]
    [InlineData(BubbleKind.Text, false, false, FooterPlacement.AfterText)]
    [InlineData(BubbleKind.Text, false, true, FooterPlacement.AfterReactions)]
    [InlineData(BubbleKind.Media, false, false, FooterPlacement.OnMedia)]      // bare photo: time on the picture
    [InlineData(BubbleKind.Media, true, false, FooterPlacement.AfterText)]     // after the caption
    [InlineData(BubbleKind.Media, false, true, FooterPlacement.AfterReactions)]
    [InlineData(BubbleKind.Sticker, false, false, FooterPlacement.OnMedia)]
    [InlineData(BubbleKind.Sticker, false, true, FooterPlacement.AfterReactions)]
    [InlineData(BubbleKind.File, false, false, FooterPlacement.AfterText)]     // the file's last row keeps room
    [InlineData(BubbleKind.File, true, true, FooterPlacement.AfterReactions)]
    [InlineData(BubbleKind.Service, false, true, FooterPlacement.Hidden)]
    public void Footer_placement(BubbleKind kind, bool caption, bool reactions, FooterPlacement expected) =>
        Assert.Equal(expected, BubbleFooterRules.Place(kind, caption, reactions));

    [Fact]
    public void Only_photos_and_videos_in_a_bubble_are_edge_to_edge()
    {
        Assert.True(BubbleFooterRules.IsEdgeToEdge(BubbleKind.Media, hasBackground: true));
        Assert.False(BubbleFooterRules.IsEdgeToEdge(BubbleKind.Media, hasBackground: false));
        Assert.False(BubbleFooterRules.IsEdgeToEdge(BubbleKind.Text, hasBackground: true));
        Assert.False(BubbleFooterRules.IsEdgeToEdge(BubbleKind.File, hasBackground: true));
    }

    [Fact]
    public void Pill_over_pictures_and_without_a_bubble()
    {
        Assert.True(BubbleFooterRules.UsesPill(FooterPlacement.OnMedia, hasBackground: true));
        Assert.True(BubbleFooterRules.UsesPill(FooterPlacement.AfterReactions, hasBackground: false)); // sticker with reactions
        Assert.False(BubbleFooterRules.UsesPill(FooterPlacement.AfterText, hasBackground: true));
        Assert.False(BubbleFooterRules.UsesPill(FooterPlacement.AfterReactions, hasBackground: true));
    }
}
