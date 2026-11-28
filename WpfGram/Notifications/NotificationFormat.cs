using System.Globalization;

namespace WpfGram.Notifications
{
    /// <summary>Toast tags, arguments and text, kept free of WinRT and TDLib types so they can be tested.</summary>
    public static class NotificationFormat
    {
        // Toast activation argument keys.
        public const string ActionKey = "action";
        public const string ReplyAction = "reply";
        public const string ChatIdKey = "chat";
        public const string GroupIdKey = "group";
        public const string NotificationIdKey = "notification";
        public const string MessageIdKey = "message";
        public const string ReplyAsThreadKey = "quote";

        /// <summary>Id of the inline text box; its text arrives in UserInput under this key.</summary>
        public const string ReplyInputId = "replyText";

        /// <summary>Longest preview line; Windows cuts long text anyway, this keeps the payload small.</summary>
        public const int MaxBodyLength = 200;

        /// <summary>A toast's Tag is TDLib's notification id and its Group the notification group id.</summary>
        public static string Tag(int notificationId) => notificationId.ToString(CultureInfo.InvariantCulture);

        public static string Group(int groupId) => groupId.ToString(CultureInfo.InvariantCulture);

        public static bool TryParseId(string? value, out int id) =>
            int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out id);

        public static bool TryParseLong(string? value, out long id) =>
            long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out id);

        /// <summary>
        /// The second toast line: "Sender: text" in groups, only the text in private chats and channels
        /// (where the title already says who wrote). Collapsed to one line and shortened.
        /// </summary>
        public static string Body(string? senderName, string text, bool showSender)
        {
            string body = (text ?? string.Empty).Replace("\r", " ").Replace('\n', ' ').Trim();
            if (showSender && !string.IsNullOrWhiteSpace(senderName))
                body = $"{senderName.Trim()}: {body}";
            return body.Length <= MaxBodyLength ? body : body.Substring(0, MaxBodyLength - 1) + "…";
        }

        /// <summary>A boolean toast argument; ToastArguments writes true as "1".</summary>
        public static bool ParseFlag(string? value) =>
            value == "1" || string.Equals(value, "true", System.StringComparison.OrdinalIgnoreCase);

        /// <summary>The text typed into the toast's reply box, or null when there is nothing to send.</summary>
        public static string? ReplyText(object? userInput)
        {
            string? text = (userInput as string)?.Trim();
            return string.IsNullOrEmpty(text) ? null : text;
        }
    }
}
