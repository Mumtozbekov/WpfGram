using WpfGram.Services.Telegram;

namespace WpfGram.Tests;

public class MessageListTests
{
    // Stands in for MessageViewModel: the id is mutable, like vm.Message being replaced.
    private sealed class Item
    {
        public Item(long id, string text = "") { Id = id; Text = text; }
        public long Id { get; set; }
        public string Text { get; set; }
        public override string ToString() => $"{Id}:{Text}";
    }

    private static MessageList<Item> NewList() => new(i => i.Id);

    private static long[] Ids(MessageList<Item> list) => list.Items.Select(i => i.Id).ToArray();

    [Fact]
    public void AddNewest_puts_newest_first_and_AddOldest_appends()
    {
        var list = NewList();
        list.AddOldest(new Item(10));
        list.AddOldest(new Item(9));
        list.AddNewest(new Item(11));

        Assert.Equal(new long[] { 11, 10, 9 }, Ids(list));
    }

    [Fact]
    public void Same_id_is_added_once()
    {
        // The pending message arrives both as the SendMessage result and as UpdateNewMessage.
        var list = NewList();
        Assert.True(list.AddNewest(new Item(100, "pending")));
        Assert.False(list.AddNewest(new Item(100, "pending again")));
        Assert.False(list.AddOldest(new Item(100)));

        Assert.Single(list.Items);
        Assert.Equal("pending", list.Items[0].Text);
    }

    [Fact]
    public void ChangeId_keeps_position_and_rekeys()
    {
        var list = NewList();
        list.AddOldest(new Item(5));
        var pending = new Item(100, "hi");
        list.AddNewest(pending);
        list.AddNewest(new Item(101));

        var moved = list.ChangeId(100, 7);
        Assert.Same(pending, moved);
        pending.Id = 7; // the caller replaces the message

        Assert.Equal(new long[] { 101, 7, 5 }, Ids(list));
        Assert.False(list.Contains(100));
        Assert.True(list.TryGet(7, out var found));
        Assert.Same(pending, found);
    }

    [Fact]
    public void Old_temporary_id_is_never_added_again()
    {
        // UpdateMessageSendSucceeded handled before the late SendMessage result is processed.
        var list = NewList();
        list.AddNewest(new Item(100));
        list.ChangeId(100, 7)!.Id = 7;

        Assert.True(list.IsRetired(100));
        Assert.False(list.CanAdd(100));
        Assert.False(list.AddNewest(new Item(100, "late")));
        Assert.Equal(new long[] { 7 }, Ids(list));
    }

    [Fact]
    public void ChangeId_of_unknown_id_returns_null_but_retires_it()
    {
        var list = NewList();
        Assert.Null(list.ChangeId(100, 7));
        Assert.False(list.AddNewest(new Item(100)));
        Assert.True(list.AddNewest(new Item(7)));
    }

    [Fact]
    public void ChangeId_to_an_id_already_shown_drops_the_duplicate()
    {
        var list = NewList();
        var final = new Item(7, "final");
        list.AddNewest(final);
        list.AddNewest(new Item(100, "pending"));

        var result = list.ChangeId(100, 7);

        Assert.Same(final, result);
        Assert.Equal(new long[] { 7 }, Ids(list));
    }

    [Fact]
    public void ChangeId_to_same_id_is_a_lookup()
    {
        var list = NewList();
        var item = new Item(3);
        list.AddNewest(item);

        Assert.Same(item, list.ChangeId(3, 3));
        Assert.False(list.IsRetired(3));
        Assert.Null(list.ChangeId(4, 4));
    }

    [Fact]
    public void Remove_deletes_shown_messages_and_counts_them()
    {
        var list = NewList();
        foreach (long id in new long[] { 1, 2, 3, 4 })
            list.AddNewest(new Item(id));

        int removed = list.Remove(new long[] { 2, 4, 99 });

        Assert.Equal(2, removed);
        Assert.Equal(new long[] { 3, 1 }, Ids(list));
        Assert.False(list.Contains(2));
    }

    [Fact]
    public void Deleted_message_does_not_come_back_from_a_late_add()
    {
        var list = NewList();
        list.AddNewest(new Item(1));
        list.Remove(new long[] { 1 });

        Assert.False(list.AddNewest(new Item(1)));
        Assert.False(list.AddOldest(new Item(1)));
        Assert.Empty(list.Items);
    }

    [Fact]
    public void Failed_then_resent_flow()
    {
        // SendMessage -> temp 100; UpdateMessageSendFailed -> id 8 (failed); ResendMessages ->
        // UpdateDeleteMessages(8) and UpdateNewMessage(temp 101); UpdateMessageSendSucceeded 101 -> 9.
        var list = NewList();
        list.AddOldest(new Item(5));
        list.AddNewest(new Item(100));
        list.ChangeId(100, 8)!.Id = 8;
        list.Remove(new long[] { 8 });
        list.AddNewest(new Item(101));
        list.ChangeId(101, 9)!.Id = 9;

        Assert.Equal(new long[] { 9, 5 }, Ids(list));
    }
}
