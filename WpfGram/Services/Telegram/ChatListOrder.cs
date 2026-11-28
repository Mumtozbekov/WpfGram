using System;
using System.Collections.Generic;

// Pure ordering logic for one chat list. No TDLib or WPF types, so it is unit-tested
// directly (WpfGram.Tests links this file). Not thread-safe: ChatListService locks around it.
namespace WpfGram.Services.Telegram
{
    /// <summary>
    /// A chat's place in a list. Sorted like the official TDLib example:
    /// Order descending, then ChatId descending.
    /// </summary>
    public readonly record struct OrderedChat(long Order, long ChatId) : IComparable<OrderedChat>
    {
        public int CompareTo(OrderedChat other)
        {
            if (Order != other.Order)
                return other.Order.CompareTo(Order);
            return other.ChatId.CompareTo(ChatId);
        }
    }

    /// <summary>A position of a chat in the list identified by <see cref="ListKey"/>.</summary>
    public readonly record struct ChatListPosition(string ListKey, long Order, bool IsPinned);

    public enum ChatListChangeKind
    {
        None,
        Added,
        Moved,
        Removed,
    }

    /// <summary>
    /// Result of applying a position. Indices are positions in the sorted list:
    /// <see cref="OldIndex"/> before the change, <see cref="NewIndex"/> after it
    /// (the same semantics as <c>ObservableCollection.Move</c>).
    /// </summary>
    public readonly record struct ChatListChange(ChatListChangeKind Kind, long ChatId, int OldIndex, int NewIndex)
    {
        public static ChatListChange None(long chatId) => new(ChatListChangeKind.None, chatId, -1, -1);
    }

    public sealed class ChatListOrder
    {
        private readonly SortedSet<OrderedChat> _set = new();
        private readonly Dictionary<long, long> _orders = new();
        private readonly HashSet<long> _pinned = new();

        public ChatListOrder(string listKey)
        {
            ListKey = listKey;
        }

        /// <summary>"main", "archive" or "folder:{id}".</summary>
        public string ListKey { get; }

        public int Count => _set.Count;

        public bool Contains(long chatId) => _orders.ContainsKey(chatId);

        public bool IsPinned(long chatId) => _pinned.Contains(chatId);

        /// <summary>
        /// Applies a single position (UpdateChatPosition). Positions of other lists are ignored.
        /// Order 0 removes the chat from the list.
        /// </summary>
        public ChatListChange ApplyPosition(string listKey, long chatId, long order, bool isPinned)
        {
            if (!string.Equals(listKey, ListKey, StringComparison.Ordinal))
                return ChatListChange.None(chatId);
            return Set(chatId, order, isPinned);
        }

        /// <summary>
        /// Applies the full set of a chat's positions (UpdateNewChat, UpdateChatLastMessage,
        /// UpdateChatDraftMessage). If none of them belongs to this list the chat is not in it.
        /// </summary>
        public ChatListChange ApplyPositions(long chatId, IEnumerable<ChatListPosition> positions)
        {
            foreach (var position in positions)
            {
                if (string.Equals(position.ListKey, ListKey, StringComparison.Ordinal))
                    return Set(chatId, position.Order, position.IsPinned);
            }
            return Set(chatId, 0, false);
        }

        /// <summary>Chat ids in display order.</summary>
        public List<long> Snapshot()
        {
            var ids = new List<long>(_set.Count);
            foreach (var entry in _set)
                ids.Add(entry.ChatId);
            return ids;
        }

        /// <summary>Index of the chat in display order, or -1.</summary>
        public int IndexOf(long chatId) =>
            _orders.TryGetValue(chatId, out long order) ? IndexOf(new OrderedChat(order, chatId)) : -1;

        private ChatListChange Set(long chatId, long order, bool isPinned)
        {
            bool had = _orders.TryGetValue(chatId, out long oldOrder);

            if (order == 0)
            {
                if (!had)
                    return ChatListChange.None(chatId);

                var old = new OrderedChat(oldOrder, chatId);
                int removedIndex = IndexOf(old);
                _set.Remove(old);
                _orders.Remove(chatId);
                _pinned.Remove(chatId);
                return new ChatListChange(ChatListChangeKind.Removed, chatId, removedIndex, -1);
            }

            bool pinChanged = isPinned ? _pinned.Add(chatId) : _pinned.Remove(chatId);

            if (had && oldOrder == order)
            {
                if (!pinChanged)
                    return ChatListChange.None(chatId);
                int index = IndexOf(new OrderedChat(order, chatId));
                return new ChatListChange(ChatListChangeKind.Moved, chatId, index, index);
            }

            int oldIndex = -1;
            if (had)
            {
                var old = new OrderedChat(oldOrder, chatId);
                oldIndex = IndexOf(old);
                _set.Remove(old);
            }

            var entry = new OrderedChat(order, chatId);
            _set.Add(entry);
            _orders[chatId] = order;
            int newIndex = IndexOf(entry);

            return had
                ? new ChatListChange(ChatListChangeKind.Moved, chatId, oldIndex, newIndex)
                : new ChatListChange(ChatListChangeKind.Added, chatId, -1, newIndex);
        }

        // Number of entries sorted before 'entry' (it must be in the set). O(index).
        private int IndexOf(OrderedChat entry) => _set.GetViewBetween(_set.Min, entry).Count - 1;
    }
}
