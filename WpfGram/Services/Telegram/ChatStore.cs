using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;

using TdApi = Telegram.Td.Api;

namespace WpfGram.Services.Telegram
{
    public enum ChatChangeKind
    {
        Added,
        Title,
        Photo,
        LastMessage,
        Position,
        Unread,
        ReadOutbox,
        NotificationSettings,
        Draft,
    }

    /// <summary>
    /// Cache of TDLib chats. Chat objects are updated in place from chat updates, so every
    /// view model holding a chat sees current data; <see cref="ChatChanged"/> says what changed.
    /// </summary>
    /// <remarks>
    /// Updates are applied on the TDLib thread inside <c>lock (chat)</c>. TDLib sends the updates
    /// of one chat in order; readers on the UI thread see either the old or the new value of each field.
    /// </remarks>
    public sealed class ChatStore : IDisposable
    {
        private readonly ITelegramClient _client;
        private readonly ConcurrentDictionary<long, TdApi.Chat> _chats = new();
        private readonly ConcurrentDictionary<long, Task<TdApi.Chat>> _inFlight = new();
        private readonly List<IDisposable> _subscriptions;

        /// <summary>Raised on the TDLib thread after a cached chat changed.</summary>
        public event Action<long, ChatChangeKind>? ChatChanged;

        public ChatStore(ITelegramClient client, UpdateRouter router)
        {
            _client = client;
            _subscriptions = new List<IDisposable>
            {
                router.Subscribe<TdApi.UpdateNewChat>(u => OnNewChat(u.Chat)),
                router.Subscribe<TdApi.UpdateChatTitle>(u =>
                    Update(u.ChatId, ChatChangeKind.Title, c => c.Title = u.Title)),
                router.Subscribe<TdApi.UpdateChatPhoto>(u =>
                    Update(u.ChatId, ChatChangeKind.Photo, c => c.Photo = u.Photo)),
                router.Subscribe<TdApi.UpdateChatLastMessage>(u =>
                    Update(u.ChatId, ChatChangeKind.LastMessage, c =>
                    {
                        c.LastMessage = u.LastMessage;
                        c.Positions = u.Positions;
                    })),
                router.Subscribe<TdApi.UpdateChatPosition>(u =>
                    Update(u.ChatId, ChatChangeKind.Position, c => SetPosition(c, u.Position))),
                router.Subscribe<TdApi.UpdateChatReadInbox>(u =>
                    Update(u.ChatId, ChatChangeKind.Unread, c =>
                    {
                        c.LastReadInboxMessageId = u.LastReadInboxMessageId;
                        c.UnreadCount = u.UnreadCount;
                    })),
                router.Subscribe<TdApi.UpdateChatReadOutbox>(u =>
                    Update(u.ChatId, ChatChangeKind.ReadOutbox, c => c.LastReadOutboxMessageId = u.LastReadOutboxMessageId)),
                router.Subscribe<TdApi.UpdateChatUnreadMentionCount>(u =>
                    Update(u.ChatId, ChatChangeKind.Unread, c => c.UnreadMentionCount = u.UnreadMentionCount)),
                router.Subscribe<TdApi.UpdateChatUnreadReactionCount>(u =>
                    Update(u.ChatId, ChatChangeKind.Unread, c => c.UnreadReactionCount = u.UnreadReactionCount)),
                router.Subscribe<TdApi.UpdateMessageUnreadReactions>(u =>
                    Update(u.ChatId, ChatChangeKind.Unread, c => c.UnreadReactionCount = u.UnreadReactionCount)),
                router.Subscribe<TdApi.UpdateChatNotificationSettings>(u =>
                    Update(u.ChatId, ChatChangeKind.NotificationSettings, c => c.NotificationSettings = u.NotificationSettings)),
                router.Subscribe<TdApi.UpdateChatDraftMessage>(u =>
                    Update(u.ChatId, ChatChangeKind.Draft, c =>
                    {
                        c.DraftMessage = u.DraftMessage;
                        c.Positions = u.Positions;
                    })),
            };
        }

        public void Dispose() => _subscriptions.ForEach(s => s.Dispose());

        /// <summary>Forgets every chat (after a log-out; the next account starts empty).</summary>
        public void Reset()
        {
            _chats.Clear();
            _inFlight.Clear();
        }

        public bool TryGet(long chatId, [NotNullWhen(true)] out TdApi.Chat? chat) => _chats.TryGetValue(chatId, out chat);

        /// <summary>Returns the cached chat, or fetches it once.</summary>
        /// <exception cref="WpfGram.Extensions.TdException">TDLib does not know the chat.</exception>
        public Task<TdApi.Chat> GetAsync(long chatId)
        {
            if (_chats.TryGetValue(chatId, out var cached))
                return Task.FromResult(cached);

            var tcs = new TaskCompletionSource<TdApi.Chat>(TaskCreationOptions.RunContinuationsAsynchronously);
            var task = _inFlight.GetOrAdd(chatId, tcs.Task);
            if (task == tcs.Task)
                _ = FetchAsync(chatId, tcs);
            return task;
        }

        /// <summary>All chats known so far (a point-in-time copy).</summary>
        public TdApi.Chat[] Snapshot() => _chats.Values.ToArray();

        private async Task FetchAsync(long chatId, TaskCompletionSource<TdApi.Chat> tcs)
        {
            try
            {
                var chat = await _client.SendAsync<TdApi.Chat>(new TdApi.GetChat(chatId)).ConfigureAwait(false);
                // UpdateNewChat may have arrived meanwhile; keep the object that is already shared.
                tcs.TrySetResult(_chats.GetOrAdd(chatId, chat));
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
            finally
            {
                _inFlight.TryRemove(new KeyValuePair<long, Task<TdApi.Chat>>(chatId, tcs.Task));
            }
        }

        private void OnNewChat(TdApi.Chat chat)
        {
            _chats[chat.Id] = chat;
            ChatChanged?.Invoke(chat.Id, ChatChangeKind.Added);
        }

        private void Update(long chatId, ChatChangeKind kind, Action<TdApi.Chat> apply)
        {
            if (!_chats.TryGetValue(chatId, out var chat))
            {
                // TDLib always sends UpdateNewChat first, so this should not happen.
                Debug.WriteLine($"[ChatStore] {kind} update for unknown chat {chatId}");
                return;
            }

            lock (chat)
            {
                apply(chat);
            }

            ChatChanged?.Invoke(chatId, kind);
        }

        /// <summary>Replaces the chat's position in <paramref name="position"/>'s list (order 0 = removed).</summary>
        private static void SetPosition(TdApi.Chat chat, TdApi.ChatPosition position)
        {
            var positions = (chat.Positions ?? Array.Empty<TdApi.ChatPosition>())
                .Where(p => !IsSameList(p.List, position.List))
                .ToList();
            if (position.Order != 0)
                positions.Add(position);
            chat.Positions = positions.ToArray();
        }

        private static bool IsSameList(TdApi.ChatList a, TdApi.ChatList b) => (a, b) switch
        {
            (TdApi.ChatListMain, TdApi.ChatListMain) => true,
            (TdApi.ChatListArchive, TdApi.ChatListArchive) => true,
            (TdApi.ChatListFolder fa, TdApi.ChatListFolder fb) => fa.ChatFolderId == fb.ChatFolderId,
            _ => false,
        };
    }
}
