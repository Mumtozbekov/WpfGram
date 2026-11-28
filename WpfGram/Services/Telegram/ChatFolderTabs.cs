using System;
using System.Collections.Generic;
using System.Linq;

namespace WpfGram.Services.Telegram
{
    /// <summary>
    /// One tab above the chat list: the main list, a folder, or the archive. <paramref name="Title"/> is the
    /// folder's own title, and empty for the main list, the archive and untitled folders: those names come
    /// from the UI language (ChatFolderViewModel).
    /// </summary>
    /// <param name="Key">The <see cref="ChatListKey"/> of the list: "main", "archive" or "folder:{id}".</param>
    /// <param name="FolderId">The TDLib chat folder id; 0 for main and archive.</param>
    /// <param name="IconName">TDLib's ChatFolderIcon.Name ("All", "Unread", "Bots", "Custom", ...).</param>
    public sealed record FolderTabInfo(string Key, int FolderId, string Title, string? IconName);

    /// <summary>Builds the tab order from UpdateChatFolders. Pure (no TDLib or WPF types), so it is unit tested.</summary>
    public static class ChatFolderTabs
    {
        public const string MainKey = "main";
        public const string ArchiveKey = "archive";

        public static string FolderKey(int folderId) => $"folder:{folderId}";

        /// <summary>
        /// Folders in TDLib's order with "Barchasi" inserted at <paramref name="mainChatListPosition"/>
        /// (UpdateChatFolders.MainChatListPosition; clamped, since Premium-only positions may exceed the
        /// list) and "Arxiv" last. Duplicate folder ids keep the first occurrence.
        /// </summary>
        public static IReadOnlyList<FolderTabInfo> Build(IEnumerable<(int Id, string Title, string? IconName)> folders, int mainChatListPosition)
        {
            var seen = new HashSet<int>();
            var tabs = new List<FolderTabInfo>();
            foreach (var (id, title, icon) in folders ?? Enumerable.Empty<(int, string, string?)>())
            {
                if (seen.Add(id))
                    tabs.Add(new FolderTabInfo(FolderKey(id), id, string.IsNullOrWhiteSpace(title) ? string.Empty : title, icon));
            }

            tabs.Insert(Math.Clamp(mainChatListPosition, 0, tabs.Count), new FolderTabInfo(MainKey, 0, string.Empty, "All"));
            tabs.Add(new FolderTabInfo(ArchiveKey, 0, string.Empty, "Archive"));
            return tabs;
        }

        /// <summary>
        /// Reads a folder's title from a TDLib ChatFolderInfo of any version: older TDLib has
        /// <c>string Title</c>, newer has <c>ChatFolderName Name</c> whose <c>Text</c> is a
        /// FormattedText (with <c>Text</c> the string). Reflection, so this compiles against either DLL.
        /// </summary>
        public static string ReadTitle(object? folderInfo)
        {
            if (folderInfo == null)
                return string.Empty;

            var type = folderInfo.GetType();
            foreach (string property in new[] { "Name", "Title" })
            {
                var value = type.GetProperty(property)?.GetValue(folderInfo);
                if (AsText(value, depth: 0) is { } text)
                    return text;
            }
            return string.Empty;
        }

        // string, or an object whose Text property (possibly nested: ChatFolderName.Text.Text) is one.
        private static string? AsText(object? value, int depth) => value switch
        {
            null => null,
            string s => s,
            _ when depth < 3 => AsText(value.GetType().GetProperty("Text")?.GetValue(value), depth + 1),
            _ => null,
        };
    }
}
