using System.Globalization;

using WpfGram.ViewModels;

namespace WpfGram.Tests;

public class ChatInfoRulesTests
{
    [Fact]
    public void Owner_then_admins_then_members_online_first_within_each()
    {
        var members = new[]
        {
            (Name: "a", Role: MemberRole.Member, Online: false),
            (Name: "b", Role: MemberRole.Admin, Online: false),
            (Name: "c", Role: MemberRole.Member, Online: true),
            (Name: "d", Role: MemberRole.Owner, Online: false),
            (Name: "e", Role: MemberRole.Admin, Online: true),
            (Name: "f", Role: MemberRole.Member, Online: false),
        };

        var order = ChatInfoRules.OrderMembers(members, m => m.Role, m => m.Online).Select(m => m.Name);

        // Stable: "a" stays before "f".
        Assert.Equal(new[] { "d", "e", "b", "c", "a", "f" }, order);
    }

    [Fact]
    public void Role_labels_only_for_owner_and_admins()
    {
        Assert.Equal("Info_Owner", ChatInfoRules.RoleKey(MemberRole.Owner));
        Assert.Equal("Info_Admin", ChatInfoRules.RoleKey(MemberRole.Admin));
        Assert.Null(ChatInfoRules.RoleKey(MemberRole.Member));
    }

    [Theory]
    [InlineData(ChatInfoKind.Group, true, ChatInfoTab.Members)]
    [InlineData(ChatInfoKind.Group, false, ChatInfoTab.Media)]
    [InlineData(ChatInfoKind.Channel, true, ChatInfoTab.Media)]
    [InlineData(ChatInfoKind.User, false, ChatInfoTab.Media)]
    public void Default_tab(ChatInfoKind kind, bool canShowMembers, ChatInfoTab expected) =>
        Assert.Equal(expected, ChatInfoRules.DefaultTab(kind, canShowMembers));

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(42, "0:42")]
    [InlineData(725, "12:05")]
    [InlineData(3723, "1:02:03")]
    [InlineData(-5, "0:00")]
    public void Duration(int seconds, string expected) => Assert.Equal(expected, ChatInfoRules.FormatDuration(seconds));

    [Theory]
    [InlineData("998901234567", "+998901234567")]
    [InlineData("+998901234567", "+998901234567")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Phone(string? phone, string? expected) => Assert.Equal(expected, ChatInfoRules.FormatPhone(phone));

    [Fact]
    public void Usernames_and_links()
    {
        Assert.Equal("@wpfgram", ChatInfoRules.Mention(new[] { "wpfgram", "old" }));
        Assert.Equal("t.me/wpfgram", ChatInfoRules.PublicLink(new[] { "wpfgram" }));
        Assert.Null(ChatInfoRules.Mention(Array.Empty<string>()));
        Assert.Null(ChatInfoRules.PublicLink(null));
        Assert.Equal("https://t.me/wpfgram", ChatInfoRules.ToAbsoluteUrl("t.me/wpfgram"));
        Assert.Equal("http://example.com", ChatInfoRules.ToAbsoluteUrl("http://example.com"));
    }

    [Fact]
    public void First_url_prefers_the_earliest_link_and_text_link_targets()
    {
        const string text = "see example.com and docs";
        var plain = new UrlSpan(4, 11, null);
        var textLink = new UrlSpan(20, 4, "https://docs.example.com");

        Assert.Equal("example.com", ChatInfoRules.FirstUrl(text, new[] { textLink, plain }));
        Assert.Equal("https://docs.example.com", ChatInfoRules.FirstUrl(text, new[] { textLink }));
        Assert.Null(ChatInfoRules.FirstUrl(text, Array.Empty<UrlSpan>()));
        Assert.Null(ChatInfoRules.FirstUrl("short", new[] { new UrlSpan(3, 10, null) })); // out of range
    }

    [Fact]
    public void One_line_joins_lines_and_cuts()
    {
        Assert.Equal("a b c", ChatInfoRules.OneLine("a\r\nb\n\nc"));
        Assert.Equal("abc…", ChatInfoRules.OneLine("abcdef", 3));
        Assert.Equal(string.Empty, ChatInfoRules.OneLine("  "));
    }

    [Theory]
    [InlineData(512, "512 B")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(3_670_016, "3.5 MB")]
    [InlineData(157_286_400, "150 MB")]
    public void Size(long bytes, string expected) =>
        Assert.Equal(expected, ChatInfoRules.FormatSize(bytes, CultureInfo.InvariantCulture));
}
