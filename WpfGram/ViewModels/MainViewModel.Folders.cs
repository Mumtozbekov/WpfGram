using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Threading;

using CommunityToolkit.Mvvm.ComponentModel;

using WpfGram.Services.Telegram;

namespace WpfGram.ViewModels
{
    // Chat folder tabs: Barchasi, the user's folders (UpdateChatFolders) and Arxiv.
    public partial class MainViewModel
    {
        private readonly ChatFolderStore _folderStore;
        // Tab view models by list key, kept across UpdateChatFolders so counters and selection survive.
        private readonly Dictionary<string, ChatFolderViewModel> _folderVms = new();
        private DispatcherTimer? _unreadRecountTimer;

        /// <summary>The tabs above the chat list, in Telegram's order.</summary>
        public ObservableCollection<ChatFolderViewModel> Folders { get; } = new();

        [ObservableProperty]
        private ChatFolderViewModel? _selectedFolder;

        /// <summary>Rebuilds <see cref="Folders"/> from the store, reusing tab view models. UI thread only.</summary>
        private void SyncFolders()
        {
            var tabs = _folderStore.Tabs;
            var wanted = new List<ChatFolderViewModel>(tabs.Count);
            foreach (var tab in tabs)
            {
                if (_folderVms.TryGetValue(tab.Key, out var vm))
                    vm.Update(tab);
                else
                    _folderVms[tab.Key] = vm = new ChatFolderViewModel(tab);
                wanted.Add(vm);
            }

            // Make Folders equal to wanted with moves, inserts and removals (keeps the ListBox selection).
            for (int i = 0; i < wanted.Count; i++)
            {
                int existing = Folders.IndexOf(wanted[i]);
                if (existing == i)
                    continue;
                if (existing >= 0)
                    Folders.Move(existing, i);
                else
                    Folders.Insert(i, wanted[i]);
            }
            while (Folders.Count > wanted.Count)
                Folders.RemoveAt(Folders.Count - 1);

            foreach (var vm in wanted)
                RefreshUnread(vm.Key);

            // The open folder was deleted: back to Barchasi.
            if (SelectedFolder == null || !wanted.Contains(SelectedFolder))
                SelectedFolder = wanted.FirstOrDefault(f => f.Key == ChatFolderTabs.MainKey);
        }

        partial void OnSelectedFolderChanged(ChatFolderViewModel? value)
        {
            if (value == null || value.Key == _currentList.Key)
                return;

            // Created on first use; the ChatViewModels in _chatVms are shared by all lists.
            _currentList = _chatLists.Get(value.ChatList);
            AttachToCurrentList(resetWindow: true);
            RefreshUnread(value.Key);
        }

        /// <summary>
        /// Shows the unread chat count of a tab: TDLib's UpdateUnreadChatCount when it was sent for that
        /// list, otherwise counted from the chats of the list (if its service exists already).
        /// </summary>
        private void RefreshUnread(string key)
        {
            if (!_folderVms.TryGetValue(key, out var vm))
                return;

            if (_folderStore.TryGetUnread(key, out var reported))
            {
                vm.SetUnread(reported);
                return;
            }
            if (_chatLists.TryGet(key, out var list))
                vm.SetUnread(CountUnread(list.Snapshot()));
        }

        private UnreadChatCount CountUnread(IEnumerable<long> chatIds)
        {
            int unread = 0, unmuted = 0;
            foreach (long id in chatIds)
            {
                if (!_chatStore.TryGet(id, out var chat) || (chat.UnreadCount == 0 && !chat.IsMarkedAsUnread))
                    continue;
                unread++;
                if ((chat.NotificationSettings?.MuteFor ?? 0) == 0)
                    unmuted++;
            }
            return new UnreadChatCount(unread, unmuted);
        }

        // Unread changes come in bursts (one per chat while TDLib catches up): recount at most twice a second.
        private void ScheduleUnreadRecount()
        {
            if (_unreadRecountTimer == null)
            {
                _unreadRecountTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                _unreadRecountTimer.Tick += (_, _) =>
                {
                    _unreadRecountTimer.Stop();
                    foreach (var key in _folderVms.Keys.ToList())
                    {
                        if (!_folderStore.TryGetUnread(key, out _))
                            RefreshUnread(key);
                    }
                };
            }
            if (!_unreadRecountTimer.IsEnabled)
                _unreadRecountTimer.Start();
        }
    }
}
