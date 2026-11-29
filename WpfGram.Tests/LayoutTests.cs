using WpfGram.Shell;
using WpfGram.Utils;

namespace WpfGram.Tests;

public class MessageGroupingTests
{
    private static readonly DateTime Noon = new(2026, 11, 28, 12, 0, 0);

    private static GroupFacts In(long sender, DateTime date) => new(sender, false, false, date);

    [Fact]
    public void Single_message_is_first_and_last_and_starts_the_day()
    {
        var position = MessageGrouping.Compute(null, In(1, Noon), null);
        Assert.Equal(new GroupPosition(true, true, true), position);
    }

    [Fact]
    public void Three_messages_of_one_sender_form_one_group()
    {
        var a = In(1, Noon);
        var b = In(1, Noon.AddMinutes(1));
        var c = In(1, Noon.AddMinutes(2));
        Assert.Equal(new GroupPosition(true, false, true), MessageGrouping.Compute(null, a, b));
        Assert.Equal(new GroupPosition(false, false, false), MessageGrouping.Compute(a, b, c));
        Assert.Equal(new GroupPosition(false, true, false), MessageGrouping.Compute(b, c, null));
    }

    [Fact]
    public void Another_sender_starts_a_new_group()
    {
        var a = In(1, Noon);
        var b = In(2, Noon.AddMinutes(1));
        Assert.True(MessageGrouping.Compute(null, a, b).IsLast);
        Assert.True(MessageGrouping.Compute(a, b, null).IsFirst);
    }

    [Fact]
    public void More_than_15_minutes_apart_is_a_new_group()
    {
        var a = In(1, Noon);
        Assert.True(MessageGrouping.SameGroup(a, In(1, Noon.AddMinutes(15))));
        Assert.False(MessageGrouping.SameGroup(a, In(1, Noon.AddMinutes(16))));
    }

    [Fact]
    public void Outgoing_and_incoming_are_never_grouped()
    {
        var incoming = In(1, Noon);
        var outgoing = new GroupFacts(1, true, false, Noon.AddMinutes(1));
        Assert.False(MessageGrouping.SameGroup(incoming, outgoing));
    }

    [Fact]
    public void Service_messages_are_never_grouped()
    {
        var service = new GroupFacts(1, false, true, Noon);
        Assert.False(MessageGrouping.SameGroup(service, In(1, Noon.AddMinutes(1))));
        Assert.False(MessageGrouping.SameGroup(In(1, Noon), service with { Date = Noon.AddMinutes(1) }));
    }

    [Fact]
    public void A_new_day_starts_a_group_and_gets_a_date_separator()
    {
        var evening = In(1, new DateTime(2026, 11, 27, 23, 55, 0));
        var morning = In(1, new DateTime(2026, 11, 28, 0, 5, 0)); // 10 minutes later, but the next day
        var position = MessageGrouping.Compute(evening, morning, null);
        Assert.True(position.StartsDay);
        Assert.True(position.IsFirst);
        Assert.False(MessageGrouping.Compute(null, evening, morning).StartsDay is false);
    }
}

public class LayoutSettingsTests
{
    [Theory]
    [InlineData(340, 340)]
    [InlineData(100, 320)]
    [InlineData(9999, 420)]
    [InlineData(double.NaN, 340)]
    [InlineData(double.PositiveInfinity, 340)]
    public void Chat_list_width_stays_in_range(double stored, double expected) =>
        Assert.Equal(expected, AppSettings.ClampChatListWidth(stored));

    [Fact]
    public void Chat_list_width_defaults_to_340_and_round_trips()
    {
        string path = Path.Combine(Path.GetTempPath(), $"wpfgram-layout-{Guid.NewGuid():N}.json");
        try
        {
            Assert.Equal(340, new AppSettings().ChatListWidth);
            new AppSettings { ChatListWidth = 377 }.Save(path);
            Assert.Equal(377, AppSettings.Load(path).ChatListWidth);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(MessageTextSize.Small, 13.0 / 15)]
    [InlineData(MessageTextSize.Normal, 1.0)]
    [InlineData(MessageTextSize.Large, 17.0 / 15)]
    public void Text_size_scales_the_typography(MessageTextSize size, double expected) =>
        Assert.Equal(expected, AppSettings.FontScaleFor(size), 6);
}
