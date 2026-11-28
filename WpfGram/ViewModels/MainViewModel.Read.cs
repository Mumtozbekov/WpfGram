using System;
using System.Collections.Specialized;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;

using Telegram.Td.Api;

using WpfGram.Extensions;
using WpfGram.Shell;

namespace WpfGram.ViewModels
{
    /// <summary>
    /// Tells TDLib what the user sees: OpenChat/CloseChat for the chat in the conversation pane and
    /// ViewMessages for its messages while the window is in front. TDLib uses this to mark messages read,
    /// update the unread counters and remove the matching notifications.
    /// </summary>
    public partial class MainViewModel
    {
        // At most this many of the newest loaded messages are reported per ViewMessages.
        private const int MaxViewedMessages = 100;

        private ForegroundState _foreground = null!;
        private DispatcherTimer _viewTimer = null!;
        private ChatViewModel? _openedChat;

        private void InitializeRead(ForegroundState foreground)
        {
            _foreground = foreground;
            // Debounced: loading a page adds many messages one by one.
            _viewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _viewTimer.Tick += (_, _) =>
            {
                _viewTimer.Stop();
                ViewOpenChatMessages();
            };
            _foreground.Changed += ScheduleViewMessages;
        }

        /// <summary>Opens a chat by id (from a toast), loading it from TDLib if no list has shown it yet. UI thread.</summary>
        public async Task OpenChatAsync(long chatId)
        {
            try
            {
                await _chatStore.GetAsync(chatId);
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                System.Diagnostics.Debug.WriteLine($"[MainViewModel.OpenChatAsync] {chatId}: {ex.Message}");
                return;
            }
            SearchText = string.Empty;
            OpenChat(chatId);
        }

        // Called from OnSelectedChatChanged.
        private void OnOpenedChatChanged(ChatViewModel? newChat, bool notifyTdLib = true)
        {
            if (_openedChat != null)
            {
                _openedChat.Messages.CollectionChanged -= OnOpenChatMessagesChanged;
                if (notifyTdLib)
                    _client.SendAsync<Ok>(new CloseChat(_openedChat.Chat.Id)).Forget();
            }

            _openedChat = newChat;
            _foreground.SetOpenChat(newChat?.Chat.Id ?? 0);

            if (newChat != null)
            {
                _client.SendAsync<Ok>(new OpenChat(newChat.Chat.Id)).Forget();
                newChat.Messages.CollectionChanged += OnOpenChatMessagesChanged;
                ScheduleViewMessages();
            }
        }

        private void OnOpenChatMessagesChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action is NotifyCollectionChangedAction.Add or NotifyCollectionChangedAction.Reset)
                ScheduleViewMessages();
        }

        private void ScheduleViewMessages()
        {
            if (_viewTimer.Dispatcher.CheckAccess())
                _viewTimer.Start();
            else
                _viewTimer.Dispatcher.InvokeAsync(_viewTimer.Start);
        }

        // Only while the window is in front: messages that arrive while it is hidden stay unread (and notified).
        private void ViewOpenChatMessages()
        {
            var chat = _openedChat;
            if (chat == null || !_foreground.IsWindowActive)
                return;

            long[] ids = chat.Messages
                .Select(m => m.Message.Id)
                .Where(id => id > 0) // not the temporary ids of messages still being sent
                .OrderByDescending(id => id)
                .Take(MaxViewedMessages)
                .ToArray();
            if (ids.Length == 0)
                return;

            _client.SendAsync<Ok>(new ViewMessages(chat.Chat.Id, ids, new MessageSourceChatHistory(), false)).Forget();
        }
    }
}
