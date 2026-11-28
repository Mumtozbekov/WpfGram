using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Telegram.Td.Api;

using Typography.OpenFont.Tables;

using WpfGram.Extensions;
using WpfGram.Helpers;
using WpfGram.TgHandlers;

namespace WpfGram.ViewModels
{
    public partial class MainViewModel : ObservableObject
    {
        private HashSet<long> _chatsSet;

        [ObservableProperty]
        private ObservableCollection<ChatViewModel> _chats;
        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(SendMessageCommand))]
        private ChatViewModel _selectedChat;
        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(SendMessageCommand))]
        private string _messageText = string.Empty;
        private int _chatsPage = 1;
        private int _chatsLimit = 10;
        public MainViewModel()
        {
            Chats = new();
            _chatsSet = new();
            ICollectionView view = CollectionViewSource.GetDefaultView(Chats);

            view.SortDescriptions.Add(new SortDescription("LastMessage.Date", ListSortDirection.Descending));
            TgClientHelper.UpdatedRecieved += TgClientHelper_UpdatedRecieved;
            TgClientHelper.LoadChatsAsync(null).Forget();
            LoadChats().Forget();
        }

        private async Task LoadChats()
        {
            var chats = await TgClientHelper.GetChats(_chatsPage, _chatsLimit);
            foreach (var chat in chats)
            {
                await Application.Current.Dispatcher.InvokeAsync(() =>
                {

                    if (!_chatsSet.Contains(chat.Id))
                    {
                        _chatsSet.Add(chat.Id);
                        Chats.Add(new(chat));
                    }
                });
            }
        }
        /// <summary>
        /// Raised on the TDLib thread. Everything that touches Chats, _chatsSet or a view model
        /// is marshalled to the UI thread.
        /// </summary>
        private void TgClientHelper_UpdatedRecieved(BaseObject @obj)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null)
                return;

            switch (obj)
            {
                case File photo:
                    dispatcher.InvokeAsync(() => OnFileUpdated(photo));
                    break;
                case UpdateNewMessage msg:
                    dispatcher.InvokeAsync(() => OnNewMessage(msg).Forget());
                    break;
                case UpdateUserStatus updateStatus:
                    dispatcher.InvokeAsync(() => OnUserStatus(updateStatus));
                    break;
                case UpdateChatAction updateAction:
                    dispatcher.InvokeAsync(() => FindChat(updateAction.ChatId)?.SetChatAction(updateAction.Action));
                    break;
                case UpdateChatReadOutbox updateRead:
                    dispatcher.InvokeAsync(() => FindChat(updateRead.ChatId)?.MarkOutboxRead(updateRead.LastReadOutboxMessageId));
                    break;
                case UpdateAnimatedEmojiMessageClicked click:
                    dispatcher.InvokeAsync(() => FindChat(click.ChatId)?.OnAnimatedEmojiClicked(click.MessageId));
                    break;
                case UpdateChatPosition pos:
                    dispatcher.InvokeAsync(() => OnChatPosition(pos));
                    break;
            }
        }

        // UI thread only.
        private ChatViewModel? FindChat(long chatId)
        {
            if (!_chatsSet.Contains(chatId))
                return null;
            return Chats.FirstOrDefault(c => c.Chat.Id == chatId);
        }

        private void OnFileUpdated(File photo)
        {
            var chatVm = Chats.FirstOrDefault(x => x.Chat.Photo?.Small.Id == photo.Id);
            if (chatVm != null)
            {
                chatVm.Chat.Photo.Small.Local.Path = photo.Local.Path;
            }
        }

        private async Task OnNewMessage(UpdateNewMessage msg)
        {
            long chatId = msg.Message.ChatId;
            try
            {
                if (_chatsSet.Contains(chatId))
                {
                    // Null while the chat is still being fetched below for an earlier message.
                    FindChat(chatId)?.AddNewMessage(msg.Message);
                    // SortChats();
                    return;
                }

                _chatsSet.Add(chatId);
                var newChat = await TgClientHelper.GetChats([chatId]);
                if (newChat.Count == 0)
                {
                    Debug.WriteLine($"[MainViewModel.OnNewMessage] Could not load chat {chatId}");
                    _chatsSet.Remove(chatId);
                    return;
                }
                Chats.Add(new(newChat[0]));
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[MainViewModel.OnNewMessage] chat {chatId}: {ex}");
            }
        }

        private void OnUserStatus(UpdateUserStatus updateStatus)
        {
            // A user id matches a chat id only for private chats; for everyone else there is no chat.
            var chatVm = FindChat(updateStatus.UserId);
            if (chatVm != null)
                chatVm.Status = updateStatus.Status;
        }

        private void OnChatPosition(UpdateChatPosition pos)
        {
            if (_chatsSet.Contains(pos.ChatId))
            {

                var updatedchat = Chats.FirstOrDefault(c => c.Chat.Id == pos.ChatId);
                if (updatedchat != null && updatedchat.Chat.Positions.Length > 0)
                    updatedchat.Chat.Positions[0] = pos.Position;
                //  SortChats();
            }
            else
            {
                TgClientHelper.TgClient?.Send(new GetChat(pos.ChatId), new UpdateHandler());

            }
        }

        public async Task SortChats()
        {
            try
            {

                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    var sortedItemsList = Chats.OrderByDescending(c => c.Chat.Positions?[0]?.Order).ThenBy(c => c?.LastMessage?.Date).ToList();
                    //var sortedItemsList = Chats.OrderByDescending(c => c?.LastMessage?.Date).ThenBy(c => c.Chat.Positions?[0]?.Order).ToList();

                    foreach (var item in sortedItemsList)
                    {
                        Chats.Move(Chats.IndexOf(item), sortedItemsList.IndexOf(item));
                    }

                });
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[MainViewModel.SortChats] {ex}");
            }
        }

        // Bound to the ScrollChanged event via MethodBinding, so it stays async void.
        public async void MessagesScrollChanged(object parameter)
        {
            try
            {
                if (parameter is ScrollViewer scv)
                {
                    if (scv.ScrollableHeight < 0 || scv.ScrollableHeight <= scv.VerticalOffset + 20)
                    {
                        if (SelectedChat != null)
                            await SelectedChat.GetMessages(5);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[MainViewModel.MessagesScrollChanged] {ex}");
            }
        }
        // Bound to the ScrollChanged event via MethodBinding, so it stays async void.
        public async void ChatsScrollChanged(object parameter)
        {
            try
            {
                if (parameter is ScrollViewer scv)
                {

                    if (scv.ScrollableHeight < 0 || scv.ScrollableHeight <= scv.VerticalOffset + 20 && _chatsSet.Count > 0)
                    {
                        _chatsPage += 1;
                        await LoadChats();
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[MainViewModel.ChatsScrollChanged] {ex}");
            }
        }
        internal void ChatSelectionChanged(SelectionChangedEventArgs e)
        {
            if (e.RemovedItems.Count == 0 || (e.RemovedItems[0] is ChatViewModel cv && !cv.Equals(_selectedChat)))
            {

                if (_selectedChat != null && _selectedChat.Messages.Count == 0)
                {
                    _selectedChat.GetMessages(100, true).Forget();
                }
                //_selectedChat.LoadChatInfo();

                //ChatInfoFrame?.Navigate(new ChatInfoPage(_selectedChat));



            }
            _selectedChat?.GetUser().Forget();
        }
        private bool CanSendMessage() => SelectedChat != null && !string.IsNullOrWhiteSpace(MessageText);

        // AsyncRelayCommand also disables the command while a send is in flight (no double sends).
        [RelayCommand(CanExecute = nameof(CanSendMessage))]
        private async Task SendMessageAsync()
        {
            var chat = SelectedChat;
            var client = TgClientHelper.TgClient;
            string text = MessageText;
            if (chat == null || client == null || string.IsNullOrWhiteSpace(text))
                return;

            InputMessageContent content = new InputMessageText(new FormattedText(text, null), new LinkPreviewOptions(), true);
            try
            {
                await client.SendAsync<Message>(new SendMessage(chat.Chat.Id, 0, null, null, null, content));

                // Clear only if the user has not started typing something else meanwhile.
                if (MessageText == text)
                    MessageText = string.Empty;
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                Debug.WriteLine($"[MainViewModel.SendMessage] chat {chat.Chat.Id}: {ex}");
                MessageBox.Show($"Xabarni yuborib bo'lmadi:\n{ex.Message}", "WpfGram", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

    }
}
