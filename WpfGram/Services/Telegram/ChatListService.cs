using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using WpfGram.Extensions;

using TdApi = Telegram.Td.Api;

namespace WpfGram.Services.Telegram
{
    public static class ChatListKey
    {
        /// <summary>"main", "archive" or "folder:{id}".</summary>
        public static string From(TdApi.ChatList list) => list switch
        {
            TdApi.ChatListMain => "main",
            TdApi.ChatListArchive => "archive",
            TdApi.ChatListFolder folder => $"folder:{folder.ChatFolderId}",
            null => "main",
            _ => list.GetType().Name,
        };

        public static IEnumerable<ChatListPosition> Convert(IEnumerable<TdApi.ChatPosition>? positions) =>
            (positions ?? Enumerable.Empty<TdApi.ChatPosition>())
                .Select(p => new ChatListPosition(From(p.List), p.Order, p.IsPinned));
    }

    /// <summary>
    /// One TDLib chat list (main, archive or a folder), kept in TDLib's order from position updates.
    /// </summary>
    /// <remarks>
    /// Updates are applied on the TDLib thread under a lock, and <see cref="ChatAdded"/>,
    /// <see cref="ChatMoved"/> and <see cref="ChatRemoved"/> are raised inside that lock, in order.
    /// Handlers must be quick and must marshal to the UI thread themselves.
    /// </remarks>
    public sealed class ChatListService : IDisposable
    {
        private readonly object _gate = new();
        private readonly ChatListOrder _order;
        private readonly ITelegramClient _client;
        private readonly List<IDisposable> _subscriptions;
        private volatile bool _hasMore = true;

        /// <summary>(chatId, index)</summary>
        public event Action<long, int>? ChatAdded;
        /// <summary>(chatId, oldIndex, newIndex); oldIndex == newIndex when only the pin flag changed.</summary>
        public event Action<long, int, int>? ChatMoved;
        /// <summary>(chatId)</summary>
        public event Action<long>? ChatRemoved;

        public ChatListService(TdApi.ChatList list, ITelegramClient client, UpdateRouter router, ChatStore chats)
        {
            List = list;
            Key = ChatListKey.From(list);
            _order = new ChatListOrder(Key);
            _client = client;

            // Subscribe first, then seed from chats the store already knows (so a service created
            // after startup is complete). Both paths go through the lock and are idempotent.
            _subscriptions = new List<IDisposable>
            {
                router.Subscribe<TdApi.UpdateNewChat>(u =>
                    Apply(() => _order.ApplyPositions(u.Chat.Id, ChatListKey.Convert(u.Chat.Positions)))),
                router.Subscribe<TdApi.UpdateChatPosition>(u =>
                    Apply(() => _order.ApplyPosition(ChatListKey.From(u.Position.List), u.ChatId, u.Position.Order, u.Position.IsPinned))),
                router.Subscribe<TdApi.UpdateChatLastMessage>(u =>
                    Apply(() => _order.ApplyPositions(u.ChatId, ChatListKey.Convert(u.Positions)))),
                router.Subscribe<TdApi.UpdateChatDraftMessage>(u =>
                    Apply(() => _order.ApplyPositions(u.ChatId, ChatListKey.Convert(u.Positions)))),
            };

            lock (_gate)
            {
                foreach (var chat in chats.Snapshot())
                {
                    TdApi.ChatPosition[] positions;
                    lock (chat)
                    {
                        positions = chat.Positions;
                    }
                    _order.ApplyPositions(chat.Id, ChatListKey.Convert(positions));
                }
            }
        }

        public TdApi.ChatList List { get; }

        public string Key { get; }

        /// <summary>False once TDLib reported (404) that the whole list is loaded.</summary>
        public bool HasMore => _hasMore;

        /// <summary>Number of chats currently in the list.</summary>
        public int Count
        {
            get
            {
                lock (_gate)
                {
                    return _order.Count;
                }
            }
        }

        /// <summary>The chat ids of the list in display order, at this moment.</summary>
        public List<long> Snapshot()
        {
            lock (_gate)
            {
                return _order.Snapshot();
            }
        }

        public bool IsPinned(long chatId)
        {
            lock (_gate)
            {
                return _order.IsPinned(chatId);
            }
        }

        /// <summary>
        /// Returns the current order and subscribes the handlers atomically, so no change is lost or
        /// applied twice between the snapshot and the first event. Dispose the result to unsubscribe.
        /// </summary>
        public IDisposable Attach(
            Action<long, int> added,
            Action<long, int, int> moved,
            Action<long> removed,
            out List<long> snapshot)
        {
            lock (_gate)
            {
                snapshot = _order.Snapshot();
                ChatAdded += added;
                ChatMoved += moved;
                ChatRemoved += removed;
            }
            return new Detach(this, added, moved, removed);
        }

        /// <summary>
        /// Asks TDLib for up to <paramref name="limit"/> more chats of this list. They arrive as
        /// UpdateNewChat / UpdateChatPosition. Returns false when the list is fully loaded.
        /// </summary>
        public async Task<bool> LoadMoreAsync(int limit = 20)
        {
            if (!_hasMore)
                return false;

            try
            {
                System.Diagnostics.Debug.WriteLine($"[ChatListService] LoadChats({Key}, {limit}); known so far: {Count}");
                await _client.SendAsync<TdApi.Ok>(new TdApi.LoadChats(List, limit)).ConfigureAwait(false);
                return true;
            }
            catch (TdException ex) when (ex.Code == 404)
            {
                _hasMore = false;
                return false;
            }
        }

        public void Dispose() => _subscriptions.ForEach(s => s.Dispose());

        private void Apply(Func<ChatListChange> change)
        {
            lock (_gate)
            {
                var result = change();
                switch (result.Kind)
                {
                    case ChatListChangeKind.Added:
                        ChatAdded?.Invoke(result.ChatId, result.NewIndex);
                        break;
                    case ChatListChangeKind.Moved:
                        ChatMoved?.Invoke(result.ChatId, result.OldIndex, result.NewIndex);
                        break;
                    case ChatListChangeKind.Removed:
                        ChatRemoved?.Invoke(result.ChatId);
                        break;
                }
            }
        }

        private sealed class Detach : IDisposable
        {
            private ChatListService? _service;
            private readonly Action<long, int> _added;
            private readonly Action<long, int, int> _moved;
            private readonly Action<long> _removed;

            public Detach(ChatListService service, Action<long, int> added, Action<long, int, int> moved, Action<long> removed)
            {
                _service = service;
                _added = added;
                _moved = moved;
                _removed = removed;
            }

            public void Dispose()
            {
                var service = System.Threading.Interlocked.Exchange(ref _service, null);
                if (service == null)
                    return;
                lock (service._gate)
                {
                    service.ChatAdded -= _added;
                    service.ChatMoved -= _moved;
                    service.ChatRemoved -= _removed;
                }
            }
        }
    }
}
