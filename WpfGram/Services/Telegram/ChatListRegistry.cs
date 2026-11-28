using System;
using System.Collections.Concurrent;

using TdApi = Telegram.Td.Api;

namespace WpfGram.Services.Telegram
{
    /// <summary>
    /// One <see cref="ChatListService"/> per chat list, keyed by <see cref="ChatListKey"/>.
    /// Services are created on first use and seed themselves from <see cref="ChatStore"/>.
    /// </summary>
    public sealed class ChatListRegistry : IDisposable
    {
        private readonly ITelegramClient _client;
        private readonly UpdateRouter _router;
        private readonly ChatStore _chats;
        private readonly ConcurrentDictionary<string, Lazy<ChatListService>> _lists = new();

        public ChatListRegistry(ITelegramClient client, UpdateRouter router, ChatStore chats)
        {
            _client = client;
            _router = router;
            _chats = chats;
        }

        public ChatListService Main => Get(new TdApi.ChatListMain());

        public ChatListService Archive => Get(new TdApi.ChatListArchive());

        public ChatListService Get(TdApi.ChatList list) =>
            _lists.GetOrAdd(
                ChatListKey.From(list),
                _ => new Lazy<ChatListService>(() => new ChatListService(list, _client, _router, _chats))).Value;

        /// <summary>The service for <paramref name="key"/> if it was already created (does not create one).</summary>
        public bool TryGet(string key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ChatListService? service)
        {
            if (_lists.TryGetValue(key, out var lazy) && lazy.IsValueCreated)
            {
                service = lazy.Value;
                return true;
            }
            service = null;
            return false;
        }

        public void Dispose()
        {
            foreach (var list in _lists.Values)
            {
                if (list.IsValueCreated)
                    list.Value.Dispose();
            }
        }

        /// <summary>Drops every list (after a log-out); the next use creates fresh, empty ones.</summary>
        public void Reset()
        {
            Dispose();
            _lists.Clear();
        }
    }
}
