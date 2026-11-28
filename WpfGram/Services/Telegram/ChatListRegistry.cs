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

        public void Dispose()
        {
            foreach (var list in _lists.Values)
            {
                if (list.IsValueCreated)
                    list.Value.Dispose();
            }
        }
    }
}
