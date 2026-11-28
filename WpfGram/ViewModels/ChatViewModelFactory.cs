using Telegram.Td.Api;

using WpfGram.Services.Telegram;

namespace WpfGram.ViewModels
{
    /// <summary>Creates <see cref="ChatViewModel"/>s with their dependencies (registered in DI).</summary>
    public sealed class ChatViewModelFactory
    {
        private readonly ITelegramClient _client;
        private readonly UserStore _users;
        private readonly FileStore _files;
        private readonly MessageViewModelFactory _messages;

        public ChatViewModelFactory(ITelegramClient client, UserStore users, FileStore files, MessageViewModelFactory messages)
        {
            _client = client;
            _users = users;
            _files = files;
            _messages = messages;
        }

        public ChatViewModel Create(Chat chat) => new(chat, _client, _users, _files, _messages);
    }
}
