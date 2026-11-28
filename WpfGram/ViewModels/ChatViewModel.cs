using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

using CommunityToolkit.Mvvm.ComponentModel;

using Telegram.Td.Api;

using WpfGram.Extensions;
using WpfGram.Helpers;
using WpfGram.TgHandlers;

namespace WpfGram.ViewModels
{
    public partial class ChatViewModel : ObservableObject
    {
        private static readonly TimeSpan TypingTimeout = TimeSpan.FromSeconds(6);

        // Message id -> view model, for O(1) lookups when TDLib updates a single message.
        private readonly Dictionary<long, MessageViewModel> _messagesById = new();
        private CancellationTokenSource? _typingCts;
        [ObservableProperty]
        private Chat _chat;
        [ObservableProperty]
        private string photo;
        [ObservableProperty]
        private Message _lastMessage;
        [ObservableProperty]
        private ObservableCollection<MessageViewModel> _messages = new();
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

        public ChatViewModel()
        {
        }
        public ChatViewModel(Chat chat) : this()
        {
            _chat = chat;
            LastMessage = _chat?.LastMessage;
            LoadPhoto();
        }

        private async void LoadPhoto()
        {
            if (_chat.Photo != null && string.IsNullOrEmpty(_chat.Photo.Small.Local.Path))
            {
                TgClientHelper.TgClient.Send(new DownloadFile(_chat.Photo.Small.Id, 1, 0, 1, true), new CustomUpdateHandler((o) =>
                {
                    Photo = _chat.Photo.Small.Local.Path;
                }));
            }
            else
                Photo = _chat.Photo?.Small?.Local?.Path;
        }
        public async void GetUser()
        {
            if (User == null)
                User = await TgClientHelper.GetUser(Chat.Id);
        }
        /// <summary>
        /// Loads older history. Must be called on the UI thread.
        /// </summary>
        public async Task GetMessages(int limit = 10, bool local = false)
        {
            var client = TgClientHelper.TgClient;
            if (client == null)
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
                if (!_messagesById.ContainsKey(message.Id))
                {
                    var vm = new MessageViewModel(message, Chat);
                    Messages.Add(vm);
                    _messagesById.Add(message.Id, vm);
                }
            }
        }

        /// <summary>Adds a message that just arrived (newest first). UI thread only.</summary>
        public void AddNewMessage(Message message)
        {
            LastMessage = message;
            if (_messagesById.ContainsKey(message.Id))
                return;

            var vm = new MessageViewModel(message, Chat);
            Messages.Insert(0, vm);
            _messagesById.Add(message.Id, vm);
        }

        /// <summary>Handles UpdateChatReadOutbox. UI thread only.</summary>
        public void MarkOutboxRead(long lastReadOutboxMessageId)
        {
            // Keep the chat in sync so messages loaded later get the right IsRead value.
            Chat.LastReadOutboxMessageId = lastReadOutboxMessageId;

            foreach (var vm in Messages)
            {
                if (!vm.IsRead && vm.Message.Id <= lastReadOutboxMessageId)
                    vm.IsRead = true;
            }
        }

        /// <summary>Handles UpdateAnimatedEmojiMessageClicked. UI thread only.</summary>
        public void OnAnimatedEmojiClicked(long messageId)
        {
            if (_messagesById.TryGetValue(messageId, out var vm))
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
            ClearChatActionAfterTimeout(_typingCts.Token);
        }

        private async void ClearChatActionAfterTimeout(CancellationToken token)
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