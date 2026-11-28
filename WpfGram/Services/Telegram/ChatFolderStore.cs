using System;
using System.Collections.Generic;
using System.Linq;

using TdApi = Telegram.Td.Api;

namespace WpfGram.Services.Telegram
{
    /// <summary>Unread counters of one chat list from UpdateUnreadChatCount (chats, not messages).</summary>
    public readonly record struct UnreadChatCount(int Unread, int UnreadUnmuted);

    /// <summary>
    /// The latest chat folders (UpdateChatFolders) and unread chat counts per list (UpdateUnreadChatCount).
    /// Created at startup, because TDLib sends both right after authorization, before the main view
    /// model exists. Events are raised on the TDLib thread.
    /// </summary>
    public sealed class ChatFolderStore : IDisposable
    {
        private readonly object _gate = new();
        private readonly List<IDisposable> _subscriptions;
        private readonly Dictionary<string, UnreadChatCount> _unread = new();
        private IReadOnlyList<FolderTabInfo> _tabs = ChatFolderTabs.Build(Array.Empty<(int, string, string?)>(), 0);

        /// <summary>The folder list or its order changed.</summary>
        public event Action? FoldersChanged;

        /// <summary>(list key) TDLib reported new unread counters for that list.</summary>
        public event Action<string>? UnreadChanged;

        public ChatFolderStore(UpdateRouter router)
        {
            _subscriptions = new List<IDisposable>
            {
                router.Subscribe<TdApi.UpdateChatFolders>(u =>
                {
                    var tabs = ChatFolderTabs.Build(
                        (u.ChatFolders ?? Array.Empty<TdApi.ChatFolderInfo>())
                            .Select(f => (f.Id, ChatFolderTabs.ReadTitle(f), f.Icon?.Name)),
                        u.MainChatListPosition);
                    lock (_gate)
                    {
                        _tabs = tabs;
                    }
                    FoldersChanged?.Invoke();
                }),
                router.Subscribe<TdApi.UpdateUnreadChatCount>(u =>
                {
                    string key = ChatListKey.From(u.ChatList);
                    lock (_gate)
                    {
                        _unread[key] = new UnreadChatCount(u.UnreadCount, u.UnreadUnmutedCount);
                    }
                    UnreadChanged?.Invoke(key);
                }),
            };
        }

        /// <summary>Barchasi, the folders and Arxiv, in display order.</summary>
        public IReadOnlyList<FolderTabInfo> Tabs
        {
            get
            {
                lock (_gate)
                {
                    return _tabs;
                }
            }
        }

        /// <summary>False until TDLib has reported counters for that list (then they are computed instead).</summary>
        public bool TryGetUnread(string key, out UnreadChatCount count)
        {
            lock (_gate)
            {
                return _unread.TryGetValue(key, out count);
            }
        }

        public void Dispose() => _subscriptions.ForEach(s => s.Dispose());

        /// <summary>Back to no folders and no counters (after a log-out).</summary>
        public void Reset()
        {
            lock (_gate)
            {
                _tabs = ChatFolderTabs.Build(Array.Empty<(int, string, string?)>(), 0);
                _unread.Clear();
            }
            FoldersChanged?.Invoke();
        }
    }
}
