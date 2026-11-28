using WpfGram.Services.Telegram;

namespace WpfGram.Tests;

public class ChatListOrderTests
{
    private const string Main = "main";
    private const string Archive = "archive";

    private static ChatListOrder NewMainList() => new(Main);

    [Fact]
    public void Adding_chats_sorts_them_by_order_descending()
    {
        var list = NewMainList();

        var first = list.ApplyPosition(Main, chatId: 1, order: 100, isPinned: false);
        var second = list.ApplyPosition(Main, chatId: 2, order: 300, isPinned: false);
        var third = list.ApplyPosition(Main, chatId: 3, order: 200, isPinned: false);

        Assert.Equal(new ChatListChange(ChatListChangeKind.Added, 1, -1, 0), first);
        Assert.Equal(new ChatListChange(ChatListChangeKind.Added, 2, -1, 0), second);
        Assert.Equal(new ChatListChange(ChatListChangeKind.Added, 3, -1, 1), third);
        Assert.Equal(new long[] { 2, 3, 1 }, list.Snapshot());
        Assert.Equal(3, list.Count);
    }

    [Fact]
    public void Changing_order_moves_the_chat_and_reports_old_and_new_index()
    {
        var list = NewMainList();
        list.ApplyPosition(Main, 1, 300, false);
        list.ApplyPosition(Main, 2, 200, false);
        list.ApplyPosition(Main, 3, 100, false);

        // Chat 3 gets a new message and jumps to the top.
        var change = list.ApplyPosition(Main, 3, 400, false);

        Assert.Equal(new ChatListChange(ChatListChangeKind.Moved, 3, 2, 0), change);
        Assert.Equal(new long[] { 3, 1, 2 }, list.Snapshot());
    }

    [Fact]
    public void Same_order_and_pin_state_is_not_a_change()
    {
        var list = NewMainList();
        list.ApplyPosition(Main, 1, 100, false);

        var change = list.ApplyPosition(Main, 1, 100, false);

        Assert.Equal(ChatListChangeKind.None, change.Kind);
    }

    [Fact]
    public void Pin_change_with_same_order_is_reported_as_move_in_place()
    {
        var list = NewMainList();
        list.ApplyPosition(Main, 1, 200, false);
        list.ApplyPosition(Main, 2, 100, false);

        var change = list.ApplyPosition(Main, 2, 100, true);

        Assert.Equal(new ChatListChange(ChatListChangeKind.Moved, 2, 1, 1), change);
        Assert.True(list.IsPinned(2));
    }

    [Fact]
    public void Order_zero_removes_the_chat()
    {
        var list = NewMainList();
        list.ApplyPosition(Main, 1, 200, true);
        list.ApplyPosition(Main, 2, 100, false);

        var change = list.ApplyPosition(Main, 1, 0, false);

        Assert.Equal(new ChatListChange(ChatListChangeKind.Removed, 1, 0, -1), change);
        Assert.Equal(new long[] { 2 }, list.Snapshot());
        Assert.False(list.Contains(1));
        Assert.False(list.IsPinned(1));
    }

    [Fact]
    public void Order_zero_for_unknown_chat_is_ignored()
    {
        var list = NewMainList();

        var change = list.ApplyPosition(Main, 42, 0, false);

        Assert.Equal(ChatListChangeKind.None, change.Kind);
        Assert.Equal(0, list.Count);
    }

    [Fact]
    public void Equal_order_is_broken_by_chat_id_descending()
    {
        var list = NewMainList();
        list.ApplyPosition(Main, 10, 500, false);
        list.ApplyPosition(Main, 30, 500, false);
        var change = list.ApplyPosition(Main, 20, 500, false);

        Assert.Equal(new ChatListChange(ChatListChangeKind.Added, 20, -1, 1), change);
        Assert.Equal(new long[] { 30, 20, 10 }, list.Snapshot());
    }

    [Fact]
    public void Position_of_another_list_is_ignored()
    {
        var list = NewMainList();
        list.ApplyPosition(Main, 1, 100, false);

        var addOther = list.ApplyPosition(Archive, 2, 999, false);
        var removeOther = list.ApplyPosition(Archive, 1, 0, false);
        var folder = list.ApplyPosition("folder:7", 1, 999, true);

        Assert.Equal(ChatListChangeKind.None, addOther.Kind);
        Assert.Equal(ChatListChangeKind.None, removeOther.Kind);
        Assert.Equal(ChatListChangeKind.None, folder.Kind);
        Assert.Equal(new long[] { 1 }, list.Snapshot());
        Assert.False(list.IsPinned(1));
    }

    [Fact]
    public void Full_positions_without_this_list_remove_the_chat()
    {
        // UpdateChatLastMessage / UpdateChatDraftMessage carry all of a chat's positions.
        var list = NewMainList();
        list.ApplyPosition(Main, 1, 100, false);

        var change = list.ApplyPositions(1, new[] { new ChatListPosition(Archive, 100, false) });

        Assert.Equal(ChatListChangeKind.Removed, change.Kind);
        Assert.Equal(0, list.Count);
    }

    [Fact]
    public void Full_positions_pick_this_lists_entry()
    {
        var list = NewMainList();

        var change = list.ApplyPositions(5, new[]
        {
            new ChatListPosition(Archive, 900, false),
            new ChatListPosition(Main, 300, true),
        });

        Assert.Equal(new ChatListChange(ChatListChangeKind.Added, 5, -1, 0), change);
        Assert.True(list.IsPinned(5));
        Assert.Equal(0, list.IndexOf(5));
    }

    [Fact]
    public void Replaying_a_sequence_matches_index_based_collection_updates()
    {
        // Mirrors what MainViewModel does with ObservableCollection: apply each change by index
        // and check the result always equals the list's own order.
        var list = NewMainList();
        var ui = new List<long>();
        var random = new Random(1234);

        for (int step = 0; step < 2000; step++)
        {
            long chatId = random.Next(1, 40);
            long order = random.Next(0, 5) == 0 ? 0 : random.Next(1, 60);
            var change = list.ApplyPosition(Main, chatId, order, random.Next(0, 4) == 0);

            switch (change.Kind)
            {
                case ChatListChangeKind.Added:
                    ui.Insert(change.NewIndex, chatId);
                    break;
                case ChatListChangeKind.Moved:
                    Assert.Equal(chatId, ui[change.OldIndex]);
                    ui.RemoveAt(change.OldIndex);
                    ui.Insert(change.NewIndex, chatId);
                    break;
                case ChatListChangeKind.Removed:
                    Assert.Equal(chatId, ui[change.OldIndex]);
                    ui.Remove(chatId);
                    break;
            }

            Assert.Equal(list.Snapshot(), ui);
        }
    }
}
