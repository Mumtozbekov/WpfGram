using System;

using CommunityToolkit.Mvvm.ComponentModel;

using Wpf.Ui.Controls;

using WpfGram.Services.Telegram;

using TdApi = Telegram.Td.Api;

namespace WpfGram.ViewModels
{
    /// <summary>A tab above the chat list: Barchasi, a chat folder, or Arxiv.</summary>
    public partial class ChatFolderViewModel : ObservableObject
    {
        public ChatFolderViewModel(FolderTabInfo info)
        {
            Key = info.Key;
            Id = info.FolderId;
            ChatList = info.Key switch
            {
                ChatFolderTabs.MainKey => new TdApi.ChatListMain(),
                ChatFolderTabs.ArchiveKey => new TdApi.ChatListArchive(),
                _ => new TdApi.ChatListFolder(info.FolderId),
            };
            Update(info);
        }

        /// <summary>The <see cref="ChatListKey"/>: "main", "archive" or "folder:{id}".</summary>
        public string Key { get; }

        /// <summary>TDLib chat folder id; 0 for Barchasi and Arxiv.</summary>
        public int Id { get; }

        public TdApi.ChatList ChatList { get; }

        [ObservableProperty]
        private string _name = string.Empty;

        /// <summary>TDLib's ChatFolderIcon.Name.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Icon))]
        private string? _iconName;

        /// <summary>Number of unread chats in this list.</summary>
        [ObservableProperty]
        private int _unreadCount;

        /// <summary>All unread chats are muted: the badge is grey.</summary>
        [ObservableProperty]
        private bool _isUnreadMuted;

        public SymbolRegular Icon => IconFor(IconName);

        private FolderTabInfo _info = null!;

        public void Update(FolderTabInfo info)
        {
            _info = info;
            Name = DisplayName(info);
            IconName = info.IconName;
        }

        /// <summary>After a language change: the main list, the archive and untitled folders are named by the app.</summary>
        public void RefreshName() => Name = DisplayName(_info);

        private static string DisplayName(FolderTabInfo info) => info.Key switch
        {
            ChatFolderTabs.MainKey => WpfGram.Localization.L.Tr("Folders_All"),
            ChatFolderTabs.ArchiveKey => WpfGram.Localization.L.Tr("Folders_Archive"),
            _ when string.IsNullOrWhiteSpace(info.Title) => WpfGram.Localization.L.Format("Folders_Untitled", info.FolderId),
            _ => info.Title,
        };

        public void SetUnread(UnreadChatCount count)
        {
            UnreadCount = count.Unread;
            IsUnreadMuted = count.Unread > 0 && count.UnreadUnmuted == 0;
        }

        // TDLib's folder icon names (Telegram's own set) mapped to Fluent symbols; anything else is a folder.
        private static SymbolRegular IconFor(string? name) => name switch
        {
            "All" => SymbolRegular.ChatMultiple20,
            "Archive" => SymbolRegular.Archive20,
            "Unread" => SymbolRegular.MailUnread20,
            "Unmuted" => SymbolRegular.Alert20,
            "Bots" => SymbolRegular.Bot20,
            "Channels" => SymbolRegular.Megaphone20,
            "Groups" => SymbolRegular.People20,
            "Private" => SymbolRegular.Person20,
            "Setup" => SymbolRegular.Settings20,
            "Cat" => SymbolRegular.AnimalCat20,
            "Crown" => SymbolRegular.Crown20,
            "Favorite" => SymbolRegular.Star20,
            "Game" => SymbolRegular.Games20,
            "Home" => SymbolRegular.Home20,
            "Love" => SymbolRegular.Heart20,
            "Study" or "Book" => SymbolRegular.Book20,
            "Travel" or "Airplane" => SymbolRegular.Airplane20,
            "Work" => SymbolRegular.Briefcase20,
            "Light" => SymbolRegular.Lightbulb20,
            "Like" => SymbolRegular.ThumbLike20,
            "Money" or "Trade" => SymbolRegular.Money20,
            _ => SymbolRegular.Folder20,
        };
    }

    /// <summary>A message found by the global search ("Xabarlar" section).</summary>
    public sealed class MessageSearchResult
    {
        public MessageSearchResult(ChatViewModel chat, TdApi.Message message)
        {
            Chat = chat;
            Message = message;
        }

        public ChatViewModel Chat { get; }

        public TdApi.Message Message { get; }

        public DateTime Date => DateTimeOffset.FromUnixTimeSeconds(Message.Date).LocalDateTime;
    }
}
