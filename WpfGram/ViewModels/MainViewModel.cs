using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Telegram.Td.Api;

using WpfGram.Extensions;
using WpfGram.Helpers;
using WpfGram.Rendering;
using WpfGram.Services.Telegram;
using WpfGram.TgHandlers;

namespace WpfGram.ViewModels
{
    public partial class MainViewModel : ObservableObject
    {
        private const int InitialLoad = 30;
        private const int PageSize = 20;
        // Start loading the next page this many pixels before the end of the list.
        private const double LoadMoreThreshold = 100;

        // Every ChatViewModel ever created, by chat id. Kept across list switches so loaded
        // messages survive toggling between "All" and "Archive". UI thread only.
        private readonly Dictionary<long, ChatViewModel> _chatVms = new();

        [ObservableProperty]
        private ObservableCollection<ChatViewModel> _chats = new();
        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(SendMessageCommand))]
        private ChatViewModel _selectedChat;
        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(SendMessageCommand))]
        private string _messageText = string.Empty;
        [ObservableProperty]
        private bool _isArchiveSelected;

        private readonly ChatStore _chatStore;
        private readonly ChatListRegistry _chatLists;
        private readonly ChatViewModelFactory _chatFactory;
        private readonly ITelegramClient _client;
        // Kept for the lifetime of this (singleton) view model.
        private readonly List<IDisposable> _subscriptions;

        private ChatListService _currentList;
        private IDisposable? _currentListAttachment;
        // Identifies the current attachment; events queued for an older one are dropped.
        private object _attachment = new();
        private bool _isLoading;

        public MainViewModel(UpdateRouter router, ChatStore chatStore, UserStore userStore, ChatListRegistry chatLists, ChatViewModelFactory chatFactory, ITelegramClient client)
        {
            _client = client;
            _chatStore = chatStore;
            _chatLists = chatLists;
            _chatFactory = chatFactory;

            // All of these are raised on the TDLib thread; OnUi marshals to the dispatcher.
            _subscriptions = new List<IDisposable>
            {
                router.Subscribe<UpdateNewMessage>(u => OnUi(() => FindChat(u.Message.ChatId)?.AddNewMessage(u.Message))),
                router.Subscribe<UpdateChatAction>(u => OnUi(() => FindChat(u.ChatId)?.SetChatAction(u.Action))),
                router.Subscribe<UpdateAnimatedEmojiMessageClicked>(u => OnUi(() => FindChat(u.ChatId)?.OnAnimatedEmojiClicked(u.MessageId))),
            };
            _chatStore.ChatChanged += (chatId, kind) => OnUi(() => FindChat(chatId)?.OnChatChanged(kind));
            userStore.UserUpdated += user => OnUi(() => OnUserUpdated(user));

            _currentList = _chatLists.Main;
            AttachToCurrentList();
        }

        private static void OnUi(Action action) => Application.Current?.Dispatcher.InvokeAsync(action);

        // UI thread only.
        private ChatViewModel? FindChat(long chatId) => _chatVms.TryGetValue(chatId, out var vm) ? vm : null;

        private ChatViewModel? GetOrCreateChat(long chatId)
        {
            if (_chatVms.TryGetValue(chatId, out var vm))
                return vm;
            if (!_chatStore.TryGet(chatId, out var chat))
                return null; // cannot happen: ChatStore handles UpdateNewChat before any list does

            vm = _chatFactory.Create(chat);
            _chatVms.Add(chatId, vm);
            return vm;
        }

        #region Chat list

        // The chat list is windowed. _order mirrors the service's full order (just ids, cheap), but only
        // the first _visibleLimit chats get a ChatViewModel, an avatar download and a UI element. TDLib may
        // report positions for many more chats than were requested (e.g. a large local database), and
        // materialising all of them is what froze the UI.

        // Chat ids of the current list in display order (mirror of ChatListService). UI thread only.
        private readonly List<long> _order = new();
        private int _visibleLimit = InitialLoad;

        [RelayCommand]
        private void SelectChatList(string key)
        {
            bool archive = key == "archive";
            if (archive == IsArchiveSelected && _currentListAttachment != null)
                return;

            IsArchiveSelected = archive;
            _currentList = archive ? _chatLists.Archive : _chatLists.Main;
            AttachToCurrentList(resetWindow: true);
        }

        /// <summary>
        /// Takes the current list's snapshot and subscribes atomically, then keeps <see cref="_order"/>
        /// in sync from Added/Moved/Removed events. UI thread only.
        /// </summary>
        private void AttachToCurrentList(bool resetWindow = true)
        {
            _currentListAttachment?.Dispose();

            var list = _currentList;
            var attachment = _attachment = new object();
            // Events are raised on the TDLib thread and queued to the dispatcher in order. Events still
            // queued for a previous attachment (other list, or before a resync) are dropped.
            _currentListAttachment = list.Attach(
                (chatId, index) => OnUi(() => { if (attachment == _attachment) OnChatAdded(chatId, index); }),
                (chatId, oldIndex, newIndex) => OnUi(() => { if (attachment == _attachment) OnChatMoved(chatId, oldIndex, newIndex); }),
                chatId => OnUi(() => { if (attachment == _attachment) OnChatRemoved(chatId); }),
                out var snapshot);

            _order.Clear();
            _order.AddRange(snapshot);
            if (resetWindow)
                _visibleLimit = InitialLoad;

            Chats.Clear();
            SyncVisible();
            EnsureLoaded().Forget();
        }

        private void OnChatAdded(long chatId, int index)
        {
            if (index < 0 || index > _order.Count)
            {
                Resync($"add {chatId} at {index}");
                return;
            }

            _order.Insert(index, chatId);
            if (index < _visibleLimit)
                SyncVisible();
        }

        private void OnChatMoved(long chatId, int oldIndex, int newIndex)
        {
            if (oldIndex < 0 || oldIndex >= _order.Count || newIndex < 0 || newIndex >= _order.Count
                || _order[oldIndex] != chatId)
            {
                Resync($"move {chatId} {oldIndex}->{newIndex}");
                return;
            }

            _order.RemoveAt(oldIndex);
            _order.Insert(newIndex, chatId);

            if (_chatVms.TryGetValue(chatId, out var vm))
                vm.IsPinned = _currentList.IsPinned(chatId);

            if (oldIndex >= _visibleLimit && newIndex >= _visibleLimit)
                return; // happened entirely outside the window

            // Common case (new message in a visible chat): one Move, no re-sorting.
            if (oldIndex != newIndex && oldIndex < Chats.Count && newIndex < Chats.Count
                && Chats[oldIndex].Chat.Id == chatId)
            {
                Chats.Move(oldIndex, newIndex);
            }
            SyncVisible(); // handles chats entering/leaving the window
        }

        private void OnChatRemoved(long chatId)
        {
            int index = _order.IndexOf(chatId);
            if (index < 0)
                return;

            _order.RemoveAt(index);
            if (index < _visibleLimit)
                SyncVisible();
        }

        /// <summary>
        /// Makes <see cref="Chats"/> equal to the first <see cref="_visibleLimit"/> ids of <see cref="_order"/>
        /// with as few collection changes as possible (no-op when already in sync). UI thread only.
        /// </summary>
        private void SyncVisible()
        {
            int count = Math.Min(_visibleLimit, _order.Count);
            int target = 0;
            for (int i = 0; i < count; i++)
            {
                var vm = GetOrCreateChat(_order[i]);
                if (vm == null)
                    continue;

                if (target < Chats.Count && ReferenceEquals(Chats[target], vm))
                {
                    target++;
                    continue;
                }

                vm.IsPinned = _currentList.IsPinned(vm.Chat.Id);
                int existing = IndexOf(vm, target + 1);
                if (existing >= 0)
                    Chats.Move(existing, target);
                else
                    Chats.Insert(target, vm);
                target++;
            }

            while (Chats.Count > target)
                Chats.RemoveAt(Chats.Count - 1);
        }

        private int IndexOf(ChatViewModel vm, int start)
        {
            for (int i = start; i < Chats.Count; i++)
            {
                if (ReferenceEquals(Chats[i], vm))
                    return i;
            }
            return -1;
        }

        /// <summary>Safety net: if the mirror ever disagrees with the service, rebuild from a fresh snapshot.</summary>
        private void Resync(string reason)
        {
            Debug.WriteLine($"[MainViewModel] Chat list out of sync ({reason}); rebuilding.");
            AttachToCurrentList(resetWindow: false);
        }

        /// <summary>Scrolled near the end: show the next page, asking TDLib only if we do not have it yet.</summary>
        private async Task ShowMoreChats()
        {
            if (_isLoading)
                return;
            if (_order.Count <= _visibleLimit && !_currentList.HasMore)
                return; // everything is already shown

            _visibleLimit += PageSize;
            SyncVisible();
            await EnsureLoaded();
        }

        /// <summary>Asks TDLib for more chats only when the window is larger than what is known.</summary>
        private async Task EnsureLoaded()
        {
            if (_isLoading || _order.Count >= _visibleLimit || !_currentList.HasMore)
                return;

            var list = _currentList;
            _isLoading = true;
            try
            {
                await list.LoadMoreAsync(Math.Max(PageSize, _visibleLimit - _order.Count));

                // TDLib answers Ok (often instantly, from the local database) while the chats it loaded
                // are still queued on the dispatcher as Added events. Stay "loading" until the UI has
                // processed them, so ScrollChanged does not see a short list and ask again.
                await Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            }
            finally
            {
                _isLoading = false;
            }

            // The user switched lists while this was loading: give the new list its first page.
            if (list != _currentList)
                await EnsureLoaded();
        }

        #endregion

        /// <summary>
        /// Opens the chat behind a clicked mention: @username via SearchPublicChat, a user id
        /// (TextEntityTypeMentionName) via CreatePrivateChat. Used by FormattedTextRenderer.
        /// </summary>
        [RelayCommand]
        private async Task OpenMentionAsync(MentionTarget? target)
        {
            if (target == null)
                return;
            try
            {
                Chat chat = target.UserId is long userId
                    ? await _client.SendAsync<Chat>(new CreatePrivateChat(userId, false))
                    : await _client.SendAsync<Chat>(new SearchPublicChat(target.Username ?? string.Empty));
                OpenChat(chat.Id);
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                Debug.WriteLine($"[MainViewModel.OpenMention] {target}: {ex}");
                MessageBox.Show($"Chatni ochib bo'lmadi:\n{ex.Message}", "WpfGram", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        /// <summary>Selects a chat even if it is not in the visible part of the list. UI thread only.</summary>
        private void OpenChat(long chatId)
        {
            var vm = GetOrCreateChat(chatId);
            if (vm == null)
                return;

            SelectedChat = vm;
            if (vm.Messages.Count == 0)
                vm.GetMessages(100, true).Forget();
            vm.GetUser().Forget();
        }

        private void OnUserUpdated(User user)
        {
            // A user id matches a chat id only for private chats; for everyone else there is no chat.
            var chatVm = FindChat(user.Id);
            if (chatVm != null)
                chatVm.Status = user.Status;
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
                // Only when the list already overflows the viewport and the user scrolled near its end.
                // ScrollChanged also fires on every layout change (each added chat), and a list that does
                // not fill the viewport yet has ScrollableHeight == 0, which must not trigger a load;
                // the first page is loaded once in AttachToCurrentList.
                if (parameter is ScrollViewer scv
                    && scv.ScrollableHeight > 0
                    && scv.VerticalOffset >= scv.ScrollableHeight - LoadMoreThreshold)
                    await ShowMoreChats();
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
