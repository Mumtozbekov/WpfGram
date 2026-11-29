using Telegram.Td.Api;

using WpfGram.Services.Telegram;

namespace WpfGram.ViewModels
{
    /// <summary>Creates <see cref="MessageViewModel"/>s with their store dependencies (registered in DI).</summary>
    public sealed class MessageViewModelFactory
    {
        private readonly UserStore _users;
        private readonly ChatStore _chats;
        private readonly FileStore _files;
        private readonly ReactionService _reactions;

        public MessageViewModelFactory(UserStore users, ChatStore chats, FileStore files, ReactionService reactions)
        {
            _users = users;
            _chats = chats;
            _files = files;
            _reactions = reactions;
        }

        public MessageViewModel Create(Message message, Chat chat) => new(message, chat, _users, _chats, _files, _reactions);
    }
}
