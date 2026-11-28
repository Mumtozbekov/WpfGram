using Telegram.Td.Api;

using WpfGram.Services.Telegram;

namespace WpfGram.ViewModels
{
    /// <summary>
    /// Log-out: everything of the old account is dropped, and the lists are attached again once the
    /// next account is authorized (TDLib does not answer list requests before that).
    /// </summary>
    public partial class MainViewModel
    {
        // Set while ResetSession runs: OnSelectedChatChanged must not send drafts or CloseChat to the closed client.
        private bool _resetting;
        // The lists were dropped; attach again on the next AuthorizationStateReady.
        private bool _needsAttach;

        private void InitializeSession(TdLifecycle lifecycle)
        {
            WpfGram.Localization.LocalizationService.Instance.LanguageChanged += () =>
            {
                foreach (var folder in Folders)
                    folder.RefreshName();
                if (_chatSearched)
                    ChatSearchStatus = _chatSearch.Status(true, WpfGram.Localization.L.Tr("ChatSearch_NotFound"));
            };
            lifecycle.StateChanged += state =>
            {
                if (state is AuthorizationStateReady)
                    OnUi(OnAuthorized);
            };
        }

        /// <summary>Forgets the chats, folders, search and composer of the logged-out account. UI thread.</summary>
        public void ResetSession()
        {
            _resetting = true;
            try
            {
                SearchText = string.Empty;
                CloseChatSearch();
                ResetComposer();
                MessageText = string.Empty;
                SelectedChat = null!;

                _currentListAttachment?.Dispose();
                _currentListAttachment = null;
                _attachment = new object(); // drops list events still queued on the dispatcher
                _order.Clear();
                Chats.Clear();
                _chatVms.Clear();
                _visibleLimit = InitialLoad;

                SelectedFolder = null;
                Folders.Clear();
                _folderVms.Clear();
                _needsAttach = true;
            }
            finally
            {
                _resetting = false;
            }
        }

        private void OnAuthorized()
        {
            if (!_needsAttach)
                return;
            _needsAttach = false;
            _currentList = _chatLists.Main; // a new, empty service after ChatListRegistry.Reset
            AttachToCurrentList();
            SyncFolders();
        }
    }
}
