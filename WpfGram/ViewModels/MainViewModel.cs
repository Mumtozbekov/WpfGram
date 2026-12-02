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

using WpfGram.Controls;
using WpfGram.Extensions;
using WpfGram.Helpers;
using WpfGram.Rendering;
using WpfGram.Services;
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

        private readonly ChatStore _chatStore;

        /// <summary>The info panel on the right; shows <see cref="SelectedChat"/> while open.</summary>
        public InfoPanelViewModel Info { get; }
        private readonly ChatListRegistry _chatLists;
        private readonly ChatViewModelFactory _chatFactory;
        private readonly ITelegramClient _client;
        private readonly MessageDialogs _dialogs;
        // Kept for the lifetime of this (singleton) view model.
        private readonly List<IDisposable> _subscriptions;

        private ChatListService _currentList;
        private IDisposable? _currentListAttachment;
        // Identifies the current attachment; events queued for an older one are dropped.
        private object _attachment = new();
        private bool _isLoading;

        public MainViewModel(UpdateRouter router, ChatStore chatStore, UserStore userStore, ChatListRegistry chatLists, ChatViewModelFactory chatFactory, ITelegramClient client, MessageDialogs dialogs, ChatFolderStore folders,
            WpfGram.Media.AudioPlayerService player, WpfGram.Media.VoiceRecorderService recorder, FileStore files,
            WpfGram.Shell.ForegroundState foreground, TdLifecycle lifecycle, ReactionService reactions,
            StickerService stickers, WpfGram.Media.StickerImageLoader stickerImages, InfoPanelViewModel info)
        {
            _reactionService = reactions;
            InitializeStickers(stickers, stickerImages);
            InitializeMedia(player, recorder, files);
            InitializeRead(foreground);
            InitializeSession(lifecycle);
            _client = client;
            _folderStore = folders;
            _dialogs = dialogs;
            _chatStore = chatStore;
            _chatLists = chatLists;
            _chatFactory = chatFactory;

            // Info panel (PanelRight in the chat header): its buttons act on the open chat.
            Info = info;
            info.OpenChatRequested += OpenChat;
            info.OpenMessageRequested += messageId =>
            {
                if (SelectedChat != null)
                    OpenMessageAsync(SelectedChat, messageId).Forget();
            };
            info.SearchRequested += () => OpenChatSearch(null);
            info.ComposeRequested += () => ComposerFocusRequested?.Invoke();

            // All of these are raised on the TDLib thread; OnUi marshals to the dispatcher.
            _subscriptions = new List<IDisposable>
            {
                router.Subscribe<UpdateNewMessage>(u => OnUi(() => FindChat(u.Message.ChatId)?.AddNewMessage(u.Message))),
                router.Subscribe<UpdateChatAction>(u => OnUi(() => FindChat(u.ChatId)?.SetChatAction(u.Action))),
                router.Subscribe<UpdateAnimatedEmojiMessageClicked>(u => OnUi(() => FindChat(u.ChatId)?.OnAnimatedEmojiClicked(u.MessageId))),
                router.Subscribe<UpdateMessageSendSucceeded>(u => OnUi(() => FindChat(u.Message.ChatId)?.OnMessageSent(u.Message, u.OldMessageId))),
                router.Subscribe<UpdateMessageSendFailed>(u => OnUi(() => FindChat(u.Message.ChatId)?.OnMessageSent(u.Message, u.OldMessageId, u.Error?.Message))),
                router.Subscribe<UpdateMessageContent>(u => OnUi(() => FindChat(u.ChatId)?.OnMessageContentChanged(u.MessageId, u.NewContent))),
                router.Subscribe<UpdateMessageEdited>(u => OnUi(() => FindChat(u.ChatId)?.OnMessageEdited(u.MessageId, u.EditDate))),
                router.Subscribe<UpdateMessageInteractionInfo>(u => OnUi(() => FindChat(u.ChatId)?.OnInteractionInfoChanged(u.MessageId, u.InteractionInfo))),
                // FromCache: only dropped from TDLib's cache, the message still exists. Not permanent:
                // e.g. a message left the chat history after a reload; not a deletion either.
                router.Subscribe<UpdateDeleteMessages>(u =>
                {
                    if (u.IsPermanent && !u.FromCache)
                        OnUi(() => OnMessagesDeleted(u.ChatId, u.MessageIds));
                }),
            };
            _chatStore.ChatChanged += (chatId, kind) => OnUi(() =>
            {
                FindChat(chatId)?.OnChatChanged(kind);
                if (kind == ChatChangeKind.Unread)
                    ScheduleUnreadRecount();
            });
            _folderStore.FoldersChanged += () => OnUi(SyncFolders);
            _folderStore.UnreadChanged += key => OnUi(() => RefreshUnread(key));
            userStore.UserUpdated += user => OnUi(() => OnUserUpdated(user));

            _currentList = _chatLists.Main;
            AttachToCurrentList();
            SyncFolders();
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
                MessageBox.Show(WpfGram.Localization.L.Error("Error_OpenChatFailed", ex), "WpfGram", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        /// <summary>Selects a chat even if it is not in the visible part of the list. UI thread only.</summary>
        private void OpenChat(long chatId)
        {
            var vm = GetOrCreateChat(chatId);
            if (vm == null)
                return;

            SelectedChat = vm; // OnSelectedChatChanged loads its messages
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
                    // The list is drawn upside down: offset 0 is the newest end, the maximum the oldest.
                    if (scv.ScrollableHeight < 0 || scv.ScrollableHeight <= scv.VerticalOffset + 20)
                    {
                        if (SelectedChat != null)
                            await SelectedChat.GetMessages(5);
                    }
                    else if (scv.VerticalOffset <= 20 && SelectedChat is { HasGapToNewest: true } chat)
                    {
                        await chat.LoadNewerAsync();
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
        /// <summary>
        /// The user picked a chat in the list. The list's SelectedItem binding is one-way, so a chat
        /// opened from elsewhere (search, mention) that is not in the visible list stays open, and a
        /// chat scrolled out of the window or a tab switch does not close the conversation.
        /// </summary>
        internal void SelectChatFromList(ChatViewModel chat)
        {
            if (!ReferenceEquals(chat, SelectedChat))
                SelectedChat = chat;
        }

        #region Composer

        /// <summary>Reply or Edit, with the message it is about; shown as a panel above the input.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsComposerPanelVisible), nameof(ComposerTitle))]
        private ComposerMode _composerMode;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsComposerPanelVisible), nameof(ComposerTitle))]
        private MessageViewModel? _composerTarget;

        // The input text from before editing started; put back when editing ends.
        private string _textBeforeEdit = string.Empty;

        public bool IsComposerPanelVisible => ComposerMode != ComposerMode.None && ComposerTarget != null;

        public string ComposerTitle => ComposerMode switch
        {
            ComposerMode.Edit => WpfGram.Localization.L.Tr("Composer_Editing"),
            ComposerMode.Reply when ComposerTarget?.Message.IsOutgoing == true => WpfGram.Localization.L.Tr("Composer_ReplyToYou"),
            ComposerMode.Reply => WpfGram.Localization.L.Format("Composer_ReplyTo", ComposerTarget?.SenderName ?? SelectedChat?.Chat.Title),
            _ => string.Empty,
        };

        /// <summary>Raised when the input should get the keyboard focus (reply or edit started).</summary>
        public event Action? ComposerFocusRequested;

        [RelayCommand]
        private void Reply(MessageViewModel? message)
        {
            if (message == null || !message.Actions.HasFlag(MessageActions.Reply))
                return;
            if (ComposerMode == ComposerMode.Edit)
                MessageText = _textBeforeEdit;

            ComposerMode = ComposerMode.Reply;
            ComposerTarget = message;
            ComposerFocusRequested?.Invoke();
        }

        [RelayCommand]
        private void Edit(MessageViewModel? message)
        {
            if (message == null || !message.Actions.HasFlag(MessageActions.Edit))
                return;
            if (ComposerMode != ComposerMode.Edit)
                _textBeforeEdit = MessageText;

            ComposerMode = ComposerMode.Edit;
            ComposerTarget = message;
            // Plain text: the entities are not turned back into Markdown (see ParseMarkdown).
            MessageText = message.Text?.Text ?? string.Empty;
            ComposerFocusRequested?.Invoke();
        }

        /// <summary>The ✕ button and Esc: leaves reply/edit mode (edit puts the previous input back).</summary>
        [RelayCommand]
        private void CancelComposer()
        {
            if (ComposerMode == ComposerMode.Edit)
                MessageText = _textBeforeEdit;
            ResetComposer();
        }

        private void ResetComposer()
        {
            ComposerMode = ComposerMode.None;
            ComposerTarget = null;
            _textBeforeEdit = string.Empty;
        }

        private bool CanSendMessage() => SelectedChat != null && !string.IsNullOrWhiteSpace(MessageText);

        /// <summary>
        /// Enter / the send button: EditMessageText in edit mode, otherwise SendMessage (with the reply
        /// target in reply mode). AsyncRelayCommand also disables the command while a send is in flight.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanSendMessage))]
        private async Task SendMessageAsync()
        {
            var chat = SelectedChat;
            string text = MessageText;
            var mode = ComposerMode;
            var target = ComposerTarget;
            if (chat == null || string.IsNullOrWhiteSpace(text))
                return;

            var formatted = ParseMarkdown(text);
            try
            {
                if (mode == ComposerMode.Edit && target != null)
                {
                    // UpdateMessageContent and UpdateMessageEdited then update the bubble.
                    await _client.SendAsync<Message>(new EditMessageText(chat.Chat.Id, target.Message.Id, null,
                        new InputMessageText(formatted, new LinkPreviewOptions(), false)));
                    if (ReferenceEquals(ComposerTarget, target))
                    {
                        MessageText = _textBeforeEdit;
                        ResetComposer();
                    }
                    return;
                }

                InputMessageReplyTo? replyTo = mode == ComposerMode.Reply && target != null
                    ? new InputMessageReplyToMessage(0, target.Message.Id, null) // chat 0 = this chat
                    : null;
                var content = new InputMessageText(formatted, new LinkPreviewOptions(), true);

                // Answers at once with a temporary message (SendingState = pending, a temporary id);
                // UpdateMessageSendSucceeded / ...Failed follow. UpdateNewMessage brings the same
                // temporary message, and ChatViewModel adds it only once.
                var sent = await _client.SendAsync<Message>(new SendMessage(chat.Chat.Id, 0, replyTo, null, null, content));
                chat.AddNewMessage(sent);

                // Clear only if the user has not started typing something else (or switched chats) meanwhile.
                if (SelectedChat == chat && MessageText == text)
                    MessageText = string.Empty;
                if (mode == ComposerMode.Reply && ReferenceEquals(ComposerTarget, target))
                    ResetComposer();
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                Debug.WriteLine($"[MainViewModel.SendMessage] chat {chat.Chat.Id}: {ex}");
                ShowError(mode == ComposerMode.Edit ? "Error_EditFailed" : "Error_SendFailed", ex);
            }
        }

        /// <summary>
        /// Telegram MarkdownV2: *bold* _italic_ __underline__ ~strike~ ||spoiler|| `code` ```pre```
        /// [text](url). ParseTextEntities is one of the synchronous TDLib functions (Execute). MarkdownV2
        /// requires reserved characters such as . ! - ( ) to be escaped with a backslash; text that is not
        /// valid MarkdownV2 (most ordinary text) is sent exactly as typed, without entities.
        /// </summary>
        private FormattedText ParseMarkdown(string text)
        {
            try
            {
                if (_client.Execute(new ParseTextEntities(text, new TextParseModeMarkdown(2))) is FormattedText parsed
                    && !string.IsNullOrWhiteSpace(parsed.Text))
                    return parsed;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[MainViewModel.ParseMarkdown] {ex.Message}");
            }
            return new FormattedText(text, Array.Empty<TextEntity>());
        }

        // Leaving a chat saves its draft, entering one restores it. CommunityToolkit calls this after
        // SelectedChat changed.
        partial void OnSelectedChatChanged(ChatViewModel? oldValue, ChatViewModel newValue)
        {
            Info.SetChat(newValue);
            if (_resetting)
            {
                OnOpenedChatChanged(null, notifyTdLib: false);
                return;
            }
            if (oldValue != null)
                SaveDraft(oldValue);

            CancelRecording();
            ResetComposer();
            MessageText = string.Empty;
            CloseChatSearch();
            OnOpenedChatChanged(newValue);
            if (newValue != null)
            {
                RestoreDraft(newValue).Forget();
                // A jump to a found message loads its own history instead.
                if (newValue.Messages.Count == 0 && !_jumpPending)
                    newValue.GetMessages(100, true).Forget();
                newValue.GetUser().Forget();
            }
        }

        /// <summary>SetChatDraftMessage with the input text (and reply target); clears a draft the user emptied.</summary>
        private void SaveDraft(ChatViewModel chat)
        {
            // While editing, the input holds the edited message, not a draft.
            string text = ComposerMode == ComposerMode.Edit ? _textBeforeEdit : MessageText;
            long replyToId = ComposerMode == ComposerMode.Reply && ComposerTarget != null ? ComposerTarget.Message.Id : 0;

            var existing = chat.Chat.DraftMessage;
            string existingText = (existing?.InputMessageText as InputMessageText)?.Text?.Text ?? string.Empty;
            long existingReplyToId = (existing?.ReplyTo as InputMessageReplyToMessage)?.MessageId ?? 0;

            bool empty = string.IsNullOrWhiteSpace(text);
            if (empty && existing == null)
                return;
            // Unchanged: setting it again would only bump its date (and move the chat up the list).
            if (!empty && text == existingText && replyToId == existingReplyToId)
                return;

            DraftMessage? draft = empty
                ? null
                : new DraftMessage(
                    replyToId != 0 ? new InputMessageReplyToMessage(0, replyToId, null) : null,
                    0,
                    // Not parsed as Markdown: the draft comes back exactly as it was typed.
                    new InputMessageText(new FormattedText(text, Array.Empty<TextEntity>()), null, false));
            _client.SendAsync<Ok>(new SetChatDraftMessage(chat.Chat.Id, 0, draft)).Forget();
        }

        /// <summary>Fills the input from Chat.DraftMessage (and restores its reply target).</summary>
        private async Task RestoreDraft(ChatViewModel chat)
        {
            var draft = chat.Chat.DraftMessage;
            if (draft?.InputMessageText is InputMessageText input && !string.IsNullOrEmpty(input.Text?.Text))
                MessageText = input.Text.Text;

            if (draft?.ReplyTo is InputMessageReplyToMessage reply && reply.MessageId != 0
                && (reply.ChatId == 0 || reply.ChatId == chat.Chat.Id))
            {
                var target = await chat.FindOrLoadMessageAsync(reply.MessageId);
                if (target != null && SelectedChat == chat && ComposerMode == ComposerMode.None)
                {
                    ComposerMode = ComposerMode.Reply;
                    ComposerTarget = target;
                }
            }
        }

        #endregion

        #region Message actions (context menu)

        [RelayCommand]
        private void CopyText(MessageViewModel? message)
        {
            string? text = message?.Text?.Text;
            if (!string.IsNullOrEmpty(text))
                SetClipboard(text);
        }

        [RelayCommand]
        private async Task CopyLinkAsync(MessageViewModel? message)
        {
            if (message == null)
                return;
            try
            {
                var link = await _client.SendAsync<MessageLink>(new GetMessageLink(message.Message.ChatId, message.Message.Id, 0, false, false));
                SetClipboard(link.Link);
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                ShowError("Error_LinkFailed", ex);
            }
        }

        [RelayCommand]
        private async Task ForwardAsync(MessageViewModel? message)
        {
            if (message == null)
                return;

            // The chats of the main list that are loaded so far, in list order.
            var targets = new List<ForwardTarget>();
            foreach (long chatId in _chatLists.Main.Snapshot())
            {
                if (!_chatStore.TryGet(chatId, out var chat))
                    continue;
                var photo = chat.Photo?.Small?.Local;
                targets.Add(new ForwardTarget(chat.Id, chat.Title ?? string.Empty, photo?.IsDownloadingCompleted == true ? photo.Path : null));
            }

            long? toChatId = await _dialogs.PickForwardTargetAsync(targets);
            if (toChatId == null)
                return;
            try
            {
                await _client.SendAsync<Messages>(new ForwardMessages(toChatId.Value, 0, message.Message.ChatId,
                    new[] { message.Message.Id }, null, false, false));
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                ShowError("Error_ForwardFailed", ex);
            }
        }

        [RelayCommand]
        private async Task DeleteAsync(MessageViewModel? message)
        {
            if (message == null)
                return;

            var scope = await _dialogs.AskDeleteAsync(MessageActionRules.DeleteScopes(message.Facts));
            if (scope == null)
                return;
            try
            {
                // The bubble is removed on UpdateDeleteMessages.
                await _client.SendAsync<Ok>(new DeleteMessages(message.Message.ChatId, new[] { message.Message.Id },
                    scope == DeleteScope.ForEveryone));
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                ShowError("Error_DeleteFailed", ex);
            }
        }

        /// <summary>
        /// ResendMessages for a failed message. TDLib deletes the failed message (UpdateDeleteMessages)
        /// and sends it again as a new one (UpdateNewMessage).
        /// </summary>
        [RelayCommand]
        private async Task ResendAsync(MessageViewModel? message)
        {
            if (message == null || message.SendState != MessageSendState.Failed)
                return;
            try
            {
                long chatId = message.Message.ChatId, failedId = message.Message.Id;
                var resent = await _client.SendAsync<Messages>(new ResendMessages(chatId, new[] { failedId }, null));

                // The updates do the same; this only makes sure the failed copy never stays next to the new one.
                var chat = FindChat(chatId);
                chat?.OnMessagesDeleted(new[] { failedId });
                foreach (var m in resent.MessagesValue ?? Array.Empty<Message>())
                {
                    if (m != null)
                        chat?.AddNewMessage(m);
                }
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                ShowError("Error_ResendFailed", ex);
            }
        }

        private void OnMessagesDeleted(long chatId, long[] messageIds)
        {
            FindChat(chatId)?.OnMessagesDeleted(messageIds);

            // The message being replied to or edited is gone.
            var target = ComposerTarget;
            if (target != null && target.Message.ChatId == chatId && Array.IndexOf(messageIds, target.Message.Id) >= 0)
                CancelComposer();
        }

        private static void SetClipboard(string text)
        {
            try
            {
                Clipboard.SetText(text);
            }
            catch (System.Runtime.InteropServices.ExternalException ex)
            {
                // Another app holds the clipboard open.
                Debug.WriteLine($"[MainViewModel.SetClipboard] {ex.Message}");
            }
        }

        /// <param name="titleKey">Resource key of what failed, e.g. "Error_SendFailed".</param>
        private static void ShowError(string titleKey, Exception ex)
        {
            Debug.WriteLine($"[MainViewModel] {titleKey}: {ex}");
            MessageBox.Show(WpfGram.Localization.L.Error(titleKey, ex), "WpfGram", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        #endregion
    }
}
