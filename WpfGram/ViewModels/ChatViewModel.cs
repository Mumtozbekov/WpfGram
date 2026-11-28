using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

using CommunityToolkit.Mvvm.ComponentModel;

using Telegram.Td.Api;

using WpfGram.Extensions;
using WpfGram.Helpers;
using WpfGram.Services.Telegram;
using WpfGram.TgHandlers;

namespace WpfGram.ViewModels
{
    public partial class ChatViewModel : ObservableObject
    {
        private static readonly TimeSpan TypingTimeout = TimeSpan.FromSeconds(6);

        // Loaded messages (newest first) with O(1) lookup by id; handles temporary ids of sent messages.
        private readonly MessageList<MessageViewModel> _messages = new(vm => vm.Message.Id);
        private CancellationTokenSource? _typingCts;
        [ObservableProperty]
        private Chat _chat;
        [ObservableProperty]
        private string photo;
        [ObservableProperty]
        private Message _lastMessage;
        [ObservableProperty]
        private UserStatus _status;
        [ObservableProperty]
        private ChatAction _action;
        [ObservableProperty]
        private bool _isTyping;
        [ObservableProperty]
        private double _scrollPosition;
        [ObservableProperty]
        private User _user;
        /// <summary>Pinned in the chat list currently shown (set by MainViewModel).</summary>
        [ObservableProperty]
        private bool _isPinned;

        /// <summary>Loaded messages, newest first.</summary>
        public ObservableCollection<MessageViewModel> Messages => _messages.Items;

        public int UnreadCount => Chat?.UnreadCount ?? 0;

        /// <summary>The draft text (Chat.DraftMessage), shown in the chat list as "Qoralama: ...".</summary>
        public string? DraftText =>
            (Chat?.DraftMessage?.InputMessageText as InputMessageText)?.Text?.Text is { Length: > 0 } text
                ? text.Replace("\r", "").Replace('\n', ' ')
                : null;

        public bool HasDraft => DraftText != null;

        /// <summary>Muted chats show a grey unread badge.</summary>
        public bool IsMuted => (Chat?.NotificationSettings?.MuteFor ?? 0) > 0;

        private readonly ITelegramClient? _client;
        private readonly UserStore? _users;
        private readonly FileStore? _files;
        private readonly MessageViewModelFactory? _messageFactory;

        public ChatViewModel()
        {
        }
        /// <summary>Use <see cref="ChatViewModelFactory"/> instead of calling this directly.</summary>
        public ChatViewModel(Chat chat, ITelegramClient client, UserStore users, FileStore files, MessageViewModelFactory messageFactory) : this()
        {
            _client = client;
            _users = users;
            _files = files;
            _messageFactory = messageFactory;
            _chat = chat;
            LastMessage = _chat?.LastMessage;
            LoadPhoto().Forget();
        }

        private async Task LoadPhoto()
        {
            var small = Chat?.Photo?.Small;
            if (small == null || _files == null)
            {
                Photo = null;
                return;
            }

            Photo = small.Local.IsDownloadingCompleted
                ? small.Local.Path
                : await _files.DownloadAsync(small.Id);
        }

        /// <summary>
        /// Reacts to a <see cref="ChatStore.ChatChanged"/> notification. The Chat object itself was already
        /// updated in place by the store. UI thread only.
        /// </summary>
        public void OnChatChanged(ChatChangeKind kind)
        {
            switch (kind)
            {
                case ChatChangeKind.Photo:
                    LoadPhoto().Forget();
                    break;
                case ChatChangeKind.LastMessage:
                    LastMessage = Chat.LastMessage;
                    break;
                case ChatChangeKind.ReadOutbox:
                    MarkOutboxRead(Chat.LastReadOutboxMessageId);
                    break;
                case ChatChangeKind.Unread:
                    OnPropertyChanged(nameof(UnreadCount));
                    break;
                case ChatChangeKind.NotificationSettings:
                    OnPropertyChanged(nameof(IsMuted));
                    break;
                case ChatChangeKind.Draft:
                    OnPropertyChanged(nameof(DraftText));
                    OnPropertyChanged(nameof(HasDraft));
                    break;
                case ChatChangeKind.Title:
                    // Re-evaluate bindings that read these fields through Chat.
                    OnPropertyChanged(nameof(Chat));
                    break;
                default:
                    // Added / Position: nothing shown depends on them yet (chat list sorting comes later).
                    break;
            }
        }

        public async Task GetUser()
        {
            // Only private chats have a user; their chat id is the user id.
            if (User == null && _users != null && Chat.Type is ChatTypePrivate privateChat)
                User = await _users.GetAsync(privateChat.UserId);
        }
        /// <summary>
        /// Loads older history. Must be called on the UI thread.
        /// </summary>
        public async Task GetMessages(int limit = 10, bool local = false)
        {
            var client = _client;
            if (client == null || _messageFactory == null)
                return;

            long fromMessageId = Messages.Count > 0 ? Messages.Last().Message.Id : 0;

            Messages history;
            try
            {
                history = await client.SendAsync<Messages>(new GetChatHistory { ChatId = Chat.Id, FromMessageId = fromMessageId, Offset = 0, Limit = limit, OnlyLocal = local });
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                Debug.WriteLine($"[ChatViewModel.GetMessages] chat {Chat.Id}: {ex}");
                return;
            }

            // The await resumed on the UI thread, so the collection can be touched directly.
            foreach (var message in history.MessagesValue)
            {
                if (_messages.CanAdd(message.Id))
                    _messages.AddOldest(_messageFactory.Create(message, Chat));
            }
        }

        /// <summary>
        /// Adds a message that just arrived (newest first): UpdateNewMessage, or the temporary message
        /// returned by SendMessage. The same message comes both ways and is added once. UI thread only.
        /// </summary>
        public void AddNewMessage(Message message)
        {
            if (_messageFactory == null || !_messages.CanAdd(message.Id))
                return;

            _messages.AddNewest(_messageFactory.Create(message, Chat));
            LastMessage = message;
        }

        public bool TryGetMessage(long messageId, [NotNullWhen(true)] out MessageViewModel? vm) => _messages.TryGet(messageId, out vm);

        /// <summary>A loaded message, or one fetched from TDLib (not added to the list). UI thread only.</summary>
        public async Task<MessageViewModel?> FindOrLoadMessageAsync(long messageId)
        {
            if (_messages.TryGet(messageId, out var vm))
                return vm;
            if (_client == null || _messageFactory == null)
                return null;
            try
            {
                var message = await _client.SendAsync<Message>(new GetMessage(Chat.Id, messageId));
                return _messages.TryGet(messageId, out vm) ? vm : _messageFactory.Create(message, Chat);
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                Debug.WriteLine($"[ChatViewModel.FindOrLoadMessage] {Chat.Id}/{messageId}: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// UpdateMessageSendSucceeded / UpdateMessageSendFailed: the temporary message got its final id
        /// (and state). The same view model stays in place with the new message. UI thread only.
        /// </summary>
        public void OnMessageSent(Message message, long oldMessageId, string? error = null)
        {
            var vm = _messages.ChangeId(oldMessageId, message.Id);
            if (vm != null)
            {
                vm.ReplaceMessage(message, error);
            }
            else if (_messageFactory != null && Messages.Count > 0)
            {
                // Never saw the temporary message (the chat was opened meanwhile): show the result.
                _messages.AddNewest(_messageFactory.Create(message, Chat));
            }
        }

        /// <summary>UpdateMessageContent. UI thread only.</summary>
        public void OnMessageContentChanged(long messageId, MessageContent content)
        {
            if (_messages.TryGet(messageId, out var vm))
                vm.SetContent(content);
        }

        /// <summary>UpdateMessageEdited. UI thread only.</summary>
        public void OnMessageEdited(long messageId, int editDate)
        {
            if (_messages.TryGet(messageId, out var vm))
                vm.SetEdited(editDate);
        }

        /// <summary>UpdateDeleteMessages with IsPermanent (and not FromCache). UI thread only.</summary>
        public void OnMessagesDeleted(long[] messageIds) => _messages.Remove(messageIds);

        /// <summary>Handles UpdateChatReadOutbox (ChatStore already updated the Chat). UI thread only.</summary>
        public void MarkOutboxRead(long lastReadOutboxMessageId)
        {
            foreach (var vm in Messages)
            {
                if (!vm.IsRead && vm.SendState == MessageSendState.Sent && vm.Message.Id <= lastReadOutboxMessageId)
                    vm.IsRead = true;
            }
        }

        /// <summary>Handles UpdateAnimatedEmojiMessageClicked. UI thread only.</summary>
        public void OnAnimatedEmojiClicked(long messageId)
        {
            if (_messages.TryGet(messageId, out var vm))
                vm.AnimationClicked = true;
        }

        /// <summary>
        /// Handles UpdateChatAction. ChatActionCancel clears the indicator; any other action sets it
        /// and starts a safety timeout in case TDLib never sends the cancel. UI thread only.
        /// </summary>
        public void SetChatAction(ChatAction action)
        {
            _typingCts?.Cancel();
            _typingCts?.Dispose();
            _typingCts = null;

            if (action is ChatActionCancel)
            {
                Action = null;
                IsTyping = false;
                return;
            }

            Action = action;
            IsTyping = true;

            _typingCts = new CancellationTokenSource();
            ClearChatActionAfterTimeout(_typingCts.Token).Forget();
        }

        private async Task ClearChatActionAfterTimeout(CancellationToken token)
        {
            try
            {
                await Task.Delay(TypingTimeout, token);
            }
            catch (OperationCanceledException)
            {
                return; // a newer action (or cancel) replaced this one
            }

            Action = null;
            IsTyping = false;
        }
    }
}