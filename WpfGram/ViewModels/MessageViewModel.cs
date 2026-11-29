using System.Collections.Generic;
using System.Collections.ObjectModel;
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
        [NotifyPropertyChangedFor(nameof(IsEdited))]
        private Message _message;
        [ObservableProperty]
        private Chat _chat;
        [ObservableProperty]
        private Message replyToMessage;
        [ObservableProperty]
        private string replyToUserName;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Text))]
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
        [ObservableProperty]
        private MessageSendState _sendState;
        /// <summary>0..1 while the file of an outgoing message uploads; null otherwise.</summary>
        [ObservableProperty]
        private double? _uploadProgress;
        private int _uploadFileId;

        /// <summary>Briefly true after jumping to this message from a search result.</summary>
        [ObservableProperty]
        private bool _isHighlighted;
        /// <summary>Why sending failed (TDLib error message), for the tooltip of the red "!".</summary>
        [ObservableProperty]
        private string? _sendError;

        private readonly UserStore? _users;
        private readonly ChatStore? _chats;
        private readonly FileStore? _files;
        private readonly ReactionService? _reactions;

        /// <summary>Reaction chips under the message (MessageInteractionInfo.Reactions, or my optimistic change).</summary>
        public ObservableCollection<ReactionChipViewModel> Reactions { get; } = new();

        /// <summary>What <see cref="Reactions"/> shows now, for the next optimistic toggle.</summary>
        public IReadOnlyList<ReactionState> ReactionStates { get; private set; } = System.Array.Empty<ReactionState>();

        [ObservableProperty]
        private bool _hasReactions;

        /// <summary>Only sent, ordinary messages take reactions.</summary>
        public bool CanReact => !IsServiceMessage && SendState == MessageSendState.Sent && Message?.Id > 0;

        // Updates for a single message (read state, animated emoji clicks) are routed
        // MainViewModel -> ChatViewModel -> MessageViewModel, so no static event subscription here.
        public MessageViewModel()
        {
        }
        /// <summary>Use <see cref="MessageViewModelFactory"/> instead of calling this directly.</summary>
        public MessageViewModel(Message message, Chat chat, UserStore users, ChatStore chats, FileStore files, ReactionService? reactions = null) : this()
        {
            _users = users;
            _chats = chats;
            _files = files;
            _reactions = reactions;
            _chat = chat;
            this.Message = message;
            this.Content = message.Content;
            UpdateSendState(message);
            TrackUpload();
            if (!message.IsOutgoing)
                GetSender(_message).Forget();

            if (Message.ReplyTo is MessageReplyToMessage replyToMessage)
                GetMessageReplyTo(replyToMessage).Forget();

            IsRead = SendState == MessageSendState.Sent && chat.LastReadOutboxMessageId >= _message.Id;
            ResetReactions();
        }

        /// <summary>UpdateMessageInteractionInfo: TDLib's reactions replace whatever was shown. UI thread only.</summary>
        public void SetInteractionInfo(MessageInteractionInfo? info)
        {
            Message.InteractionInfo = info;
            ResetReactions();
        }

        /// <summary>Shows the reactions TDLib last reported (also undoes an optimistic change that failed).</summary>
        public void ResetReactions() => ShowReactions(ReactionService.ToStates(Message?.InteractionInfo));

        /// <summary>
        /// Makes the chips match <paramref name="states"/>, reusing the chip of a reaction that stays (no
        /// flicker, avatars kept). UI thread only.
        /// </summary>
        public void ShowReactions(IReadOnlyList<ReactionState> states)
        {
            ReactionStates = states;
            bool isChannel = Chat?.Type is ChatTypeSupergroup { IsChannel: true };
            for (int i = 0; i < states.Count; i++)
            {
                var state = states[i];
                int existing = -1;
                for (int j = i; j < Reactions.Count; j++)
                {
                    if (Reactions[j].Key == state.Key)
                    {
                        existing = j;
                        break;
                    }
                }
                ReactionChipViewModel chip;
                if (existing >= 0)
                {
                    chip = Reactions[existing];
                    if (existing != i)
                        Reactions.Move(existing, i);
                }
                else
                {
                    chip = new ReactionChipViewModel(state.Key, _reactions);
                    Reactions.Insert(i, chip);
                }
                chip.Update(state, isChannel);
            }
            while (Reactions.Count > states.Count)
                Reactions.RemoveAt(Reactions.Count - 1);
            HasReactions = states.Count > 0;
        }

        /// <summary>TDLib sets EditDate when the message was edited (UpdateMessageEdited).</summary>
        public bool IsEdited => Message?.EditDate > 0;

        /// <summary>The text of a text message, or the caption of a media message; null if there is none.</summary>
        public FormattedText? Text => GetText(Content);

        public static FormattedText? GetText(MessageContent? content) => content switch
        {
            MessageText t => t.Text,
            MessagePhoto p => p.Caption,
            MessageVideo v => v.Caption,
            MessageAnimation a => a.Caption,
            MessageDocument d => d.Caption,
            MessageAudio a => a.Caption,
            MessageVoiceNote v => v.Caption,
            _ => null,
        };

        /// <summary>Messages drawn as a centred notice (members joined, title changed, ...), not as a bubble.</summary>
        public bool IsServiceMessage => Content is not null && IsService(Content);

        private static bool IsService(MessageContent content) =>
            content.GetType().Name.StartsWith("MessageChat", System.StringComparison.Ordinal)
            || content is MessagePinMessage
            || content is MessageBasicGroupChatCreate
            || content is MessageSupergroupChatCreate
            || content is MessageContactRegistered
            || content is MessageScreenshotTaken;

        /// <summary>What can be done with this message right now (context menu).</summary>
        public MessageActions Actions => MessageActionRules.For(Facts);

        public MessageFacts Facts
        {
            get
            {
                var message = Message;
                return new MessageFacts(
                    SendState: SendState,
                    CanRetry: message.SendingState is MessageSendingStateFailed { CanRetry: true },
                    IsTextMessage: Content is MessageText,
                    HasText: !string.IsNullOrEmpty(Text?.Text),
                    IsServiceMessage: IsServiceMessage,
                    CanBeEdited: message.CanBeEdited,
                    CanBeForwarded: message.CanBeForwarded,
                    CanBeDeletedOnlyForSelf: message.CanBeDeletedOnlyForSelf,
                    CanBeDeletedForAllUsers: message.CanBeDeletedForAllUsers,
                    IsSupergroupOrChannel: Chat?.Type is ChatTypeSupergroup,
                    CanWriteToChat: CanWriteToChat(Chat, message));
            }
        }

        // A heuristic (the exact answer needs the member status): in a channel only admins post, and
        // an outgoing post there means we are one; in groups the default permissions apply.
        private static bool CanWriteToChat(Chat? chat, Message message) => chat?.Type switch
        {
            ChatTypeSupergroup { IsChannel: true } => message.IsOutgoing,
            ChatTypeSupergroup or ChatTypeBasicGroup => chat.Permissions?.CanSendBasicMessages ?? true,
            _ => true,
        };

        /// <summary>
        /// The message was sent (UpdateMessageSendSucceeded) or failed (UpdateMessageSendFailed) and
        /// TDLib gave it a new id and state. UI thread only.
        /// </summary>
        public void ReplaceMessage(Message message, string? error = null)
        {
            Message = message;
            Content = message.Content;
            UpdateSendState(message);
            if (SendState != MessageSendState.Pending)
                StopTrackingUpload();
            if (SendState != MessageSendState.Failed)
                SendError = null;
            else if (!string.IsNullOrEmpty(error))
                SendError = error;
            IsRead = SendState == MessageSendState.Sent && Chat != null && Chat.LastReadOutboxMessageId >= message.Id;
            ResetReactions();
            OnPropertyChanged(nameof(CanReact));
        }

        /// <summary>UpdateMessageContent: new text, caption or media. UI thread only.</summary>
        public void SetContent(MessageContent content)
        {
            Message.Content = content;
            Content = content;
        }

        /// <summary>UpdateMessageEdited. UI thread only.</summary>
        public void SetEdited(int editDate)
        {
            Message.EditDate = editDate;
            OnPropertyChanged(nameof(IsEdited));
        }

        /// <summary>The main file of a media message (the largest photo size, the video, the document...).</summary>
        public static File? GetContentFile(MessageContent? content) => content switch
        {
            MessagePhoto p when p.Photo?.Sizes?.Length > 0 => p.Photo.Sizes[^1].Photo,
            MessageVideo v => v.Video?.VideoValue,
            MessageAnimation a => a.Animation?.AnimationValue,
            MessageDocument d => d.Document?.DocumentValue,
            MessageAudio a => a.Audio?.AudioValue,
            MessageVoiceNote v => v.VoiceNote?.Voice,
            MessageVideoNote n => n.VideoNote?.Video,
            _ => null,
        };

        // A message being sent with a file: follow its upload (UpdateFile → Remote.UploadedSize).
        private void TrackUpload()
        {
            if (_files == null || SendState != MessageSendState.Pending || _uploadFileId != 0)
                return;
            var file = GetContentFile(Content);
            if (file == null || file.Remote?.IsUploadingCompleted == true)
                return;

            _uploadFileId = file.Id;
            _files.FileUpdated += OnUploadFileUpdated;
            UploadProgress = 0;
        }

        private void StopTrackingUpload()
        {
            if (_uploadFileId == 0 || _files == null)
                return;
            _files.FileUpdated -= OnUploadFileUpdated;
            _uploadFileId = 0;
            UploadProgress = null;
        }

        // TDLib thread.
        private void OnUploadFileUpdated(File file)
        {
            if (file.Id != _uploadFileId)
                return;
            long total = file.Size > 0 ? file.Size : file.ExpectedSize;
            double progress = file.Remote.IsUploadingCompleted ? 1 : total > 0 ? (double)file.Remote.UploadedSize / total : 0;
            System.Windows.Application.Current?.Dispatcher.InvokeAsync(() =>
            {
                if (_uploadFileId == file.Id)
                    UploadProgress = System.Math.Clamp(progress, 0, 1);
            });
        }

        private void UpdateSendState(Message message)
        {
            SendState = message.SendingState switch
            {
                MessageSendingStatePending => MessageSendState.Pending,
                MessageSendingStateFailed => MessageSendState.Failed,
                _ => MessageSendState.Sent,
            };
            if (message.SendingState is MessageSendingStateFailed failed)
                SendError = string.IsNullOrEmpty(failed.Error?.Message) ? WpfGram.Localization.L.Tr("Message_SendFailed") : failed.Error.Message;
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
