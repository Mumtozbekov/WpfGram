using System.Threading;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;

using Telegram.Td.Api;

using WpfGram.Extensions;
using WpfGram.Helpers;
using WpfGram.Services.Telegram;
using WpfGram.TgHandlers;

namespace WpfGram.ViewModels
{
    public partial class MessageViewModel : ObservableObject
    {
        [ObservableProperty]
        private Message _message;
        [ObservableProperty]
        private Chat _chat;
        [ObservableProperty]
        private Message replyToMessage;
        [ObservableProperty]
        private string replyToUserName;
        [ObservableProperty]
        private MessageContent content;
        [ObservableProperty]
        private string senderPhoto;
        [ObservableProperty]
        private long senderId;
        [ObservableProperty]
        private string senderName;
        [ObservableProperty]
        private bool animationClicked;
        [ObservableProperty]
        private bool isRead;

        private readonly UserStore? _users;
        private readonly ChatStore? _chats;
        private readonly FileStore? _files;

        // Updates for a single message (read state, animated emoji clicks) are routed
        // MainViewModel -> ChatViewModel -> MessageViewModel, so no static event subscription here.
        public MessageViewModel()
        {
        }
        /// <summary>Use <see cref="MessageViewModelFactory"/> instead of calling this directly.</summary>
        public MessageViewModel(Message message, Chat chat, UserStore users, ChatStore chats, FileStore files) : this()
        {
            _users = users;
            _chats = chats;
            _files = files;
            this.Message = message;
            this.Content = message.Content;
            if (!message.IsOutgoing)
                GetSender(_message).Forget();

            if (Message.ReplyTo is MessageReplyToMessage replyToMessage)
                GetMessageReplyTo(replyToMessage).Forget();

            IsRead = chat.LastReadOutboxMessageId >= _message.Id;
        }

        private async Task GetMessageReplyTo(MessageReplyToMessage replyToMessage)
        {
            ReplyToMessage = await TgClientHelper.GetMessage(replyToMessage.ChatId, replyToMessage.MessageId);
            if (ReplyToMessage == null || _users == null || _chats == null)
                return;
            ReplyToUserName = await TgClientHelper.GetSenderName(ReplyToMessage.SenderId, _users, _chats);
        }
        private async Task GetSender(Message message)
        {
            if (_users == null || _chats == null || _files == null)
                return;

            File? photo = null;
            if (message.SenderId is MessageSenderUser senderUser)
            {
                SenderId = senderUser.UserId;
                var user = await _users.GetAsync(senderUser.UserId);
                SenderName = $"{user.FirstName} {user.LastName}";
                photo = user.ProfilePhoto?.Small;
            }
            else if (message.SenderId is MessageSenderChat senderChat)
            {
                SenderId = senderChat.ChatId;
                var chat = await _chats.GetAsync(senderChat.ChatId);
                SenderName = chat.Title;
                photo = chat.Photo?.Small;
            }

            if (photo != null)
            {
                SenderPhoto = photo.Local.IsDownloadingCompleted
                    ? photo.Local.Path
                    : await _files.DownloadAsync(photo.Id);
            }
        }
    }
}
