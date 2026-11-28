using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Telegram.Td.Api;

using WpfGram.Extensions;
using WpfGram.Services.Telegram;

namespace WpfGram.ViewModels
{
    // Global search (chats, public chats, messages), search inside the open chat, and jumping to a message.
    public partial class MainViewModel
    {
        private static readonly TimeSpan SearchDelay = TimeSpan.FromMilliseconds(250);
        private static readonly TimeSpan HighlightTime = TimeSpan.FromSeconds(1.5);
        private const int SearchMessagesPageSize = 30;
        private const int ChatSearchPageSize = 50;

        #region Global search

        /// <summary>The search box above the chat list. Non-empty text replaces the list with results.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsSearchActive))]
        private string _searchText = string.Empty;

        public bool IsSearchActive => !string.IsNullOrWhiteSpace(SearchText);

        /// <summary>"Chatlar": SearchChats (chats from the local chat lists).</summary>
        public ObservableCollection<ChatViewModel> SearchChatResults { get; } = new();

        /// <summary>"Global": SearchPublicChats, without the chats already in "Chatlar".</summary>
        public ObservableCollection<ChatViewModel> SearchGlobalResults { get; } = new();

        /// <summary>"Xabarlar": SearchMessages, paged with NextOffset.</summary>
        public ObservableCollection<MessageSearchResult> SearchMessageResults { get; } = new();

        [ObservableProperty]
        private bool _isSearching;

        private CancellationTokenSource? _searchCts;
        // The query the results belong to, and the offset of the next "Xabarlar" page ("" = no more).
        private string _searchQuery = string.Empty;
        private string _searchMessagesOffset = string.Empty;
        private bool _isLoadingSearchMessages;

        /// <summary>Raised for Ctrl+K / Ctrl+F.</summary>
        public event Action? SearchFocusRequested;

        [RelayCommand]
        private void FocusSearch() => SearchFocusRequested?.Invoke();

        [RelayCommand]
        private void ClearSearch() => SearchText = string.Empty;

        partial void OnSearchTextChanged(string value)
        {
            _searchCts?.Cancel();
            _searchCts = new CancellationTokenSource();
            string query = value?.Trim() ?? string.Empty;

            if (query.Length == 0)
            {
                ClearSearchResults();
                return;
            }
            SearchAfterDelayAsync(query, _searchCts.Token).Forget();
        }

        private void ClearSearchResults()
        {
            _searchQuery = string.Empty;
            _searchMessagesOffset = string.Empty;
            SearchChatResults.Clear();
            SearchGlobalResults.Clear();
            SearchMessageResults.Clear();
            IsSearching = false;
        }

        // Debounced: each keystroke cancels the previous wait, so only a pause of 250 ms searches.
        private async Task SearchAfterDelayAsync(string query, CancellationToken token)
        {
            try
            {
                await Task.Delay(SearchDelay, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            ClearSearchResults();
            _searchQuery = query;
            IsSearching = true;

            // The three searches run together; each fills its section when it answers.
            var local = SearchLocalChatsAsync(query, token);
            var global = SearchPublicChatsAsync(query, token);
            var messages = LoadSearchMessagesAsync(query, string.Empty, token);
            await local;
            await global;
            await messages;

            if (!token.IsCancellationRequested)
                IsSearching = false;
        }

        private async Task<long[]> SearchLocalChatsAsync(string query, CancellationToken token)
        {
            var found = await TrySearchAsync<Chats>(new SearchChats(query, 50), token);
            long[] ids = found?.ChatIds ?? Array.Empty<long>();
            if (token.IsCancellationRequested)
                return ids;

            foreach (long id in ids)
            {
                if (GetOrCreateChat(id) is { } vm)
                    SearchChatResults.Add(vm);
            }
            // Public chats that are also local results are shown only once, under "Chatlar".
            RemoveFrom(SearchGlobalResults, ids);
            return ids;
        }

        private async Task SearchPublicChatsAsync(string query, CancellationToken token)
        {
            // TDLib rejects very short queries for public chats; no need to ask.
            if (query.TrimStart('@').Length < 2)
                return;

            var found = await TrySearchAsync<Chats>(new SearchPublicChats(query), token);
            if (found == null || token.IsCancellationRequested)
                return;

            var local = SearchChatResults.Select(c => c.Chat.Id);
            foreach (long id in SearchMerge.GlobalOnly(local, found.ChatIds ?? Array.Empty<long>()))
            {
                if (GetOrCreateChat(id) is { } vm)
                    SearchGlobalResults.Add(vm);
            }
        }

        private static void RemoveFrom(ObservableCollection<ChatViewModel> list, long[] ids)
        {
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (Array.IndexOf(ids, list[i].Chat.Id) >= 0)
                    list.RemoveAt(i);
            }
        }

        private async Task LoadSearchMessagesAsync(string query, string offset, CancellationToken token)
        {
            if (_isLoadingSearchMessages)
                return;
            _isLoadingSearchMessages = true;
            try
            {
                // chatList null: all chats, whatever list they are in.
                var found = await TrySearchAsync<FoundMessages>(
                    new SearchMessages(null, query, offset, SearchMessagesPageSize, new SearchMessagesFilterEmpty(), 0, 0), token);
                if (found == null || token.IsCancellationRequested || query != _searchQuery)
                    return;

                foreach (var message in found.Messages ?? Array.Empty<Message>())
                {
                    if (message != null && GetOrCreateChat(message.ChatId) is { } chat)
                        SearchMessageResults.Add(new MessageSearchResult(chat, message));
                }
                _searchMessagesOffset = found.NextOffset ?? string.Empty;
            }
            finally
            {
                _isLoadingSearchMessages = false;
            }
        }

        /// <summary>Scrolled to the end of the results: the next page of "Xabarlar".</summary>
        [RelayCommand]
        private async Task LoadMoreSearchMessagesAsync()
        {
            if (!IsSearchActive || string.IsNullOrEmpty(_searchMessagesOffset) || _searchCts == null)
                return;
            await LoadSearchMessagesAsync(_searchQuery, _searchMessagesOffset, _searchCts.Token);
        }

        private async Task<T?> TrySearchAsync<T>(Function fn, CancellationToken token) where T : class, BaseObject
        {
            try
            {
                return await _client.SendAsync<T>(fn, token);
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                Debug.WriteLine($"[MainViewModel.Search] {fn.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        /// <summary>A chat result: open it and leave the search.</summary>
        [RelayCommand]
        private void OpenSearchChat(ChatViewModel? chat)
        {
            if (chat == null)
                return;
            SelectedChat = chat;
            SearchText = string.Empty;
        }

        /// <summary>A message result: open its chat at that message; the results stay.</summary>
        [RelayCommand]
        private Task OpenSearchMessageAsync(MessageSearchResult? result) =>
            result == null ? Task.CompletedTask : OpenMessageAsync(result.Chat, result.Message.Id);

        #endregion

        #region Jump to a message

        // Set while OpenMessageAsync selects a chat, so OnSelectedChatChanged does not load the latest page.
        private bool _jumpPending;

        /// <summary>Raised to scroll the message list to a message (after a jump).</summary>
        public event Action<MessageViewModel>? ScrollToMessageRequested;

        /// <summary>
        /// Opens <paramref name="chat"/> at <paramref name="messageId"/>: the history around it is loaded
        /// (GetChatHistory with offset -15) unless it is already shown, then it is scrolled into view and
        /// highlighted for 1.5 s. UI thread only.
        /// </summary>
        private async Task OpenMessageAsync(ChatViewModel chat, long messageId)
        {
            if (!ReferenceEquals(SelectedChat, chat))
            {
                _jumpPending = true;
                try
                {
                    SelectedChat = chat;
                }
                finally
                {
                    _jumpPending = false;
                }
            }

            var message = await chat.JumpToMessageAsync(messageId);
            if (message == null || !ReferenceEquals(SelectedChat, chat))
                return;

            ScrollToMessageRequested?.Invoke(message);
            await HighlightAsync(message);
        }

        private static async Task HighlightAsync(MessageViewModel message)
        {
            message.IsHighlighted = true;
            await Task.Delay(HighlightTime);
            message.IsHighlighted = false;
        }

        #endregion

        #region Search in the open chat

        private readonly ChatSearchNavigator _chatSearch = new();
        private CancellationTokenSource? _chatSearchCts;
        private bool _chatSearched;

        [ObservableProperty]
        private bool _isChatSearchOpen;

        [ObservableProperty]
        private string _chatSearchQuery = string.Empty;

        /// <summary>"3 / 17", "Not found" (in the UI language) or "".</summary>
        [ObservableProperty]
        private string _chatSearchStatus = string.Empty;

        /// <summary>Raised when the in-chat search box should get the focus.</summary>
        public event Action? ChatSearchFocusRequested;

        /// <summary>The 🔍 in the chat header, or a clicked hashtag (with the hashtag as query).</summary>
        [RelayCommand]
        private void OpenChatSearch(string? query)
        {
            if (SelectedChat == null)
                return;
            IsChatSearchOpen = true;
            if (!string.IsNullOrEmpty(query))
                ChatSearchQuery = query;
            ChatSearchFocusRequested?.Invoke();
        }

        /// <summary>A hashtag (or cashtag) in a message was clicked: search for it in this chat.</summary>
        [RelayCommand]
        private void SearchHashtag(string? hashtag) => OpenChatSearch(hashtag);

        [RelayCommand]
        private void CloseChatSearch()
        {
            _chatSearchCts?.Cancel();
            IsChatSearchOpen = false;
            ChatSearchQuery = string.Empty;
            ResetChatSearch();
        }

        private void ResetChatSearch()
        {
            _chatSearch.Reset();
            _chatSearched = false;
            UpdateChatSearchState();
        }

        partial void OnChatSearchQueryChanged(string value)
        {
            _chatSearchCts?.Cancel();
            _chatSearchCts = new CancellationTokenSource();
            ResetChatSearch();

            string query = value?.Trim() ?? string.Empty;
            if (query.Length > 0 && SelectedChat != null)
                ChatSearchAfterDelayAsync(SelectedChat, query, _chatSearchCts.Token).Forget();
        }

        private async Task ChatSearchAfterDelayAsync(ChatViewModel chat, string query, CancellationToken token)
        {
            try
            {
                await Task.Delay(SearchDelay, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (!await LoadChatSearchPageAsync(chat, query, 0, token))
                return;
            _chatSearched = true;
            // Show the newest match first.
            if (_chatSearch.Older() == SearchStep.Moved)
                await ShowChatSearchResultAsync(chat);
            UpdateChatSearchState();
        }

        private async Task<bool> LoadChatSearchPageAsync(ChatViewModel chat, string query, long fromMessageId, CancellationToken token)
        {
            var found = await TrySearchAsync<FoundChatMessages>(
                new SearchChatMessages(chat.Chat.Id, query, null, fromMessageId, 0, ChatSearchPageSize, new SearchMessagesFilterEmpty(), 0),
                token);
            if (found == null || token.IsCancellationRequested || !ReferenceEquals(chat, SelectedChat))
                return false;

            _chatSearch.AddPage(
                (found.Messages ?? Array.Empty<Message>()).Where(m => m != null).Select(m => m.Id),
                found.TotalCount,
                found.NextFromMessageId);
            return true;
        }

        /// <summary>↑ (and Enter): the next older match.</summary>
        [RelayCommand]
        private async Task ChatSearchOlderAsync()
        {
            var chat = SelectedChat;
            if (chat == null || _chatSearchCts == null)
                return;

            var step = _chatSearch.Older();
            if (step == SearchStep.NeedsMore)
            {
                if (!await LoadChatSearchPageAsync(chat, ChatSearchQuery.Trim(), _chatSearch.NextFromMessageId, _chatSearchCts.Token))
                    return;
                step = _chatSearch.Older();
            }
            if (step == SearchStep.Moved)
                await ShowChatSearchResultAsync(chat);
            UpdateChatSearchState();
        }

        /// <summary>↓: the next newer match.</summary>
        [RelayCommand]
        private async Task ChatSearchNewerAsync()
        {
            var chat = SelectedChat;
            if (chat == null)
                return;
            if (_chatSearch.Newer() == SearchStep.Moved)
                await ShowChatSearchResultAsync(chat);
            UpdateChatSearchState();
        }

        private Task ShowChatSearchResultAsync(ChatViewModel chat)
        {
            UpdateChatSearchState();
            return _chatSearch.Current is long id ? OpenMessageAsync(chat, id) : Task.CompletedTask;
        }

        [ObservableProperty]
        private bool _canChatSearchOlder;

        [ObservableProperty]
        private bool _canChatSearchNewer;

        private void UpdateChatSearchState()
        {
            ChatSearchStatus = _chatSearch.Status(_chatSearched, WpfGram.Localization.L.Tr("ChatSearch_NotFound"));
            CanChatSearchOlder = _chatSearch.CanGoOlder;
            CanChatSearchNewer = _chatSearch.CanGoNewer;
        }

        #endregion
    }
}
