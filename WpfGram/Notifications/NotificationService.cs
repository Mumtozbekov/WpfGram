using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

using CommunityToolkit.WinUI.Notifications;

using Windows.UI.Notifications;

using WpfGram.Extensions;
using WpfGram.Localization;
using WpfGram.Services.Telegram;
using WpfGram.Shell;

using TdApi = Telegram.Td.Api;

namespace WpfGram.Notifications
{
    /// <summary>
    /// Shows Windows toasts for TDLib's notification API (UpdateActiveNotifications, UpdateNotificationGroup,
    /// UpdateNotification). TDLib already leaves out muted chats and read messages and removes notifications
    /// once they are read elsewhere; this class only mirrors its list into the Action Center.
    /// </summary>
    public sealed class NotificationService : IDisposable
    {
        // TDLib sends no notifications at all while this option is 0 (its default).
        private const int GroupCountMax = 10;

        private readonly UpdateRouter _router;
        private readonly ITelegramClient _client;
        private readonly TdLifecycle _lifecycle;
        private readonly ChatStore _chats;
        private readonly UserStore _users;
        private readonly FileStore _files;
        private readonly ForegroundState _foreground;
        private readonly ISettingsService _settings;
        private readonly NotificationTracker _tracker = new();
        private readonly List<IDisposable> _subscriptions = new();
        private Action<long>? _openChat;

        public NotificationService(UpdateRouter router, ITelegramClient client, TdLifecycle lifecycle,
            ChatStore chats, UserStore users, FileStore files, ForegroundState foreground, ISettingsService settings)
        {
            _settings = settings;
            _router = router;
            _client = client;
            _lifecycle = lifecycle;
            _chats = chats;
            _users = users;
            _files = files;
            _foreground = foreground;
        }

        /// <summary>
        /// Starts listening. <paramref name="openChat"/> is called on the UI thread when a toast is clicked.
        /// </summary>
        public void Start(Action<long> openChat)
        {
            _openChat = openChat;
            _subscriptions.Add(_router.Subscribe<TdApi.UpdateActiveNotifications>(OnActiveNotifications));
            _subscriptions.Add(_router.Subscribe<TdApi.UpdateNotificationGroup>(OnNotificationGroup));
            _subscriptions.Add(_router.Subscribe<TdApi.UpdateNotification>(OnNotification));
            _lifecycle.StateChanged += OnAuthorizationState;
            if (_lifecycle.IsReady)
                EnableNotifications();

            try
            {
                // First access registers the app (AUMID + COM activator under HKCU) for an unpackaged exe.
                ToastNotificationManagerCompat.OnActivated += OnToastActivated;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Notifications] Toasts are unavailable: {ex}");
            }
        }

        public void Dispose()
        {
            _lifecycle.StateChanged -= OnAuthorizationState;
            _subscriptions.ForEach(s => s.Dispose());
            _subscriptions.Clear();
        }

        /// <summary>Forgets the notifications of a logged-out account and removes its toasts.</summary>
        public void Reset()
        {
            _tracker.Reset(Enumerable.Empty<NotificationTracker.ActiveGroup>());
            TryToast(() => ToastNotificationManagerCompat.History.Clear());
        }

        #region TDLib updates (TDLib thread)

        private void OnAuthorizationState(TdApi.AuthorizationState state)
        {
            switch (state)
            {
                case TdApi.AuthorizationStateReady:
                    EnableNotifications();
                    break;
                case TdApi.AuthorizationStateLoggingOut:
                    // Another account's messages must not stay in the Action Center.
                    Reset();
                    break;
            }
        }

        private void EnableNotifications() =>
            _client.SendAsync<TdApi.Ok>(new TdApi.SetOption("notification_group_count_max",
                new TdApi.OptionValueInteger(GroupCountMax))).Forget();

        // Sent after start-up: what TDLib still considers unread. Toasts of anything else are stale.
        private void OnActiveNotifications(TdApi.UpdateActiveNotifications update)
        {
            _tracker.Reset(update.Groups.Select(g => new NotificationTracker.ActiveGroup(
                g.Id, g.ChatId, g.Notifications.Select(n => n.Id).ToArray())));

            TryToast(() =>
            {
                foreach (var toast in ToastNotificationManagerCompat.History.GetHistory())
                {
                    bool known = NotificationFormat.TryParseId(toast.Group, out int groupId)
                        && NotificationFormat.TryParseId(toast.Tag, out int notificationId)
                        && _tracker.Contains(groupId, notificationId);
                    if (!known)
                        ToastNotificationManagerCompat.History.Remove(toast.Tag, toast.Group);
                }
            });
        }

        private void OnNotificationGroup(TdApi.UpdateNotificationGroup update)
        {
            var change = _tracker.Apply(update.NotificationGroupId, update.ChatId,
                update.AddedNotifications.Select(n => n.Id), update.RemovedNotificationIds, update.TotalCount);

            string group = NotificationFormat.Group(update.NotificationGroupId);
            if (change.GroupCleared)
                TryToast(() => ToastNotificationManagerCompat.History.RemoveGroup(group));
            else if (change.Removed.Count > 0)
                TryToast(() =>
                {
                    foreach (int id in change.Removed)
                        ToastNotificationManagerCompat.History.Remove(NotificationFormat.Tag(id), group);
                });

            if (change.Added.Count == 0)
                return;
            // Turned off in Settings (this computer only); TDLib keeps its list, so turning it on works at once.
            if (!_settings.Current.NotificationsEnabled)
                return;
            // The user is reading this chat: the messages are on screen and get marked as read.
            if (_foreground.IsChatInFront(update.ChatId))
                return;

            var added = update.AddedNotifications.Where(n => change.Added.Contains(n.Id)).ToList();
            for (int i = 0; i < added.Count; i++)
            {
                // After a reconnect many arrive at once: only the newest pops up, the rest go to the Action Center.
                bool popup = i == added.Count - 1;
                // Sound id 0: the user turned the sound off for this kind of chat (Settings → Notifications).
                ShowAsync(update.NotificationGroupId, update.ChatId, update.Type, added[i], suppressPopup: !popup,
                    silent: update.NotificationSoundId == 0).Forget();
            }
        }

        // An existing notification changed (e.g. the message was edited): refresh its toast silently.
        private void OnNotification(TdApi.UpdateNotification update)
        {
            int groupId = update.NotificationGroupId;
            if (!_tracker.Contains(groupId, update.Notification.Id) || !_tracker.TryGetChatId(groupId, out long chatId))
                return;

            bool shown = false;
            TryToast(() => shown = ToastNotificationManagerCompat.History.GetHistory().Any(t =>
                t.Tag == NotificationFormat.Tag(update.Notification.Id) && t.Group == NotificationFormat.Group(groupId)));
            // Not re-added if the user dismissed it.
            if (shown)
                ShowAsync(groupId, chatId, null, update.Notification, suppressPopup: true, silent: true).Forget();
        }

        #endregion

        #region Showing toasts

        private async Task ShowAsync(int groupId, long chatId, TdApi.NotificationGroupType? groupType,
            TdApi.Notification notification, bool suppressPopup, bool silent)
        {
            await Task.Yield(); // leave the TDLib thread before any await on TDLib results
            TdApi.Chat chat;
            try
            {
                chat = await _chats.GetAsync(chatId);
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                Debug.WriteLine($"[Notifications] Chat {chatId}: {ex.Message}");
                return;
            }

            bool isGroup = chat.Type is TdApi.ChatTypeBasicGroup or TdApi.ChatTypeSupergroup { IsChannel: false };
            bool isChannel = chat.Type is TdApi.ChatTypeSupergroup { IsChannel: true };
            string? sender = null;
            string text;
            long messageId = 0;
            switch (notification.Type)
            {
                case TdApi.NotificationTypeNewMessage m:
                    messageId = m.Message.Id;
                    text = m.ShowPreview ? MessageSummary.Describe(m.Message.Content) : L.Tr("Kind_NewMessage");
                    if (isGroup)
                        sender = await SenderNameAsync(m.Message.SenderId);
                    break;
                case TdApi.NotificationTypeNewPushMessage p:
                    messageId = p.MessageId;
                    text = MessageSummary.Describe(p.Content);
                    sender = p.SenderName;
                    break;
                case TdApi.NotificationTypeNewSecretChat:
                    text = L.Tr("Notify_SecretChat");
                    break;
                case TdApi.NotificationTypeNewCall:
                    text = "📞 " + L.Tr("Notify_IncomingCall");
                    break;
                default:
                    return;
            }

            string? avatar = await AvatarPathAsync(chat);
            bool canReply = messageId != 0 && !isChannel;

            TryToast(() =>
            {
                var builder = new ToastContentBuilder()
                    .AddArgument(NotificationFormat.ChatIdKey, chatId.ToString(System.Globalization.CultureInfo.InvariantCulture))
                    .AddArgument(NotificationFormat.GroupIdKey, groupId)
                    .AddArgument(NotificationFormat.NotificationIdKey, notification.Id)
                    .AddArgument(NotificationFormat.MessageIdKey, messageId.ToString(System.Globalization.CultureInfo.InvariantCulture))
                    .AddArgument(NotificationFormat.ReplyAsThreadKey, isGroup)
                    .AddText(string.IsNullOrWhiteSpace(chat.Title) ? "WpfGram" : chat.Title, hintMaxLines: 1)
                    .AddText(NotificationFormat.Body(sender, text, isGroup))
                    .AddCustomTimeStamp(DateTimeOffset.FromUnixTimeSeconds(notification.Date).LocalDateTime);

                if (groupType is TdApi.NotificationGroupTypeMentions)
                    builder.AddAttributionText(L.Tr("Notify_Mentioned"));
                if (avatar != null)
                    builder.AddAppLogoOverride(new Uri(avatar), ToastGenericAppLogoCrop.Circle);
                if (canReply)
                {
                    builder.AddInputTextBox(NotificationFormat.ReplyInputId, placeHolderContent: L.Tr("Notify_ReplyPlaceholder"));
                    builder.AddButton(new ToastButton()
                        .SetContent(L.Tr("Common_Send"))
                        .SetTextBoxId(NotificationFormat.ReplyInputId)
                        .AddArgument(NotificationFormat.ActionKey, NotificationFormat.ReplyAction)
                        .SetBackgroundActivation()); // the reply is sent without showing the window
                }
                if (silent || notification.IsSilent)
                    builder.AddAudio(new ToastAudio { Silent = true });

                builder.Show(toast =>
                {
                    toast.Tag = NotificationFormat.Tag(notification.Id);
                    toast.Group = NotificationFormat.Group(groupId);
                    toast.SuppressPopup = suppressPopup;
                    toast.Dismissed += (_, e) =>
                    {
                        // Swiped away: TDLib forgets it too, so it is not shown again after a restart.
                        if (e.Reason == ToastDismissalReason.UserCanceled)
                            _client.SendAsync<TdApi.Ok>(new TdApi.RemoveNotification(groupId, notification.Id)).Forget();
                    };
                });
            });
        }

        private async Task<string?> SenderNameAsync(TdApi.MessageSender? sender)
        {
            try
            {
                switch (sender)
                {
                    case TdApi.MessageSenderUser u:
                        var user = await _users.GetAsync(u.UserId);
                        return $"{user.FirstName} {user.LastName}".Trim();
                    case TdApi.MessageSenderChat c:
                        return (await _chats.GetAsync(c.ChatId)).Title;
                }
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                Debug.WriteLine($"[Notifications] Sender: {ex.Message}");
            }
            return null;
        }

        // The small chat photo, downloaded if needed; a toast without a picture is better than a late one.
        private async Task<string?> AvatarPathAsync(TdApi.Chat chat)
        {
            var file = chat.Photo?.Small;
            if (file == null)
                return null;
            if (file.Local.IsDownloadingCompleted && System.IO.File.Exists(file.Local.Path))
                return file.Local.Path;
            try
            {
                return await _files.DownloadAsync(file.Id, priority: 16).WaitAsync(TimeSpan.FromSeconds(3));
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException || ex is InvalidOperationException || ex is OperationCanceledException)
            {
                return null;
            }
        }

        #endregion

        #region Toast clicks (any thread)

        private void OnToastActivated(ToastNotificationActivatedEventArgsCompat e)
        {
            ToastArguments args;
            try
            {
                args = ToastArguments.Parse(e.Argument);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Notifications] Bad toast arguments '{e.Argument}': {ex.Message}");
                return;
            }

            args.TryGetValue(NotificationFormat.ChatIdKey, out string? chatText);
            NotificationFormat.TryParseLong(chatText, out long chatId);

            args.TryGetValue(NotificationFormat.ActionKey, out string? action);
            if (action == NotificationFormat.ReplyAction)
            {
                e.UserInput.TryGetValue(NotificationFormat.ReplyInputId, out object? input);
                string? text = NotificationFormat.ReplyText(input);
                if (text == null || chatId == 0)
                    return;

                args.TryGetValue(NotificationFormat.GroupIdKey, out string? groupText);
                args.TryGetValue(NotificationFormat.NotificationIdKey, out string? notificationText);
                args.TryGetValue(NotificationFormat.MessageIdKey, out string? messageText);
                args.TryGetValue(NotificationFormat.ReplyAsThreadKey, out string? quoteText);
                NotificationFormat.TryParseId(groupText, out int groupId);
                NotificationFormat.TryParseId(notificationText, out int notificationId);
                NotificationFormat.TryParseLong(messageText, out long messageId);
                bool quote = NotificationFormat.ParseFlag(quoteText);
                SendReplyAsync(chatId, groupId, notificationId, messageId, quote, text).Forget();
                return;
            }

            Application.Current?.Dispatcher.InvokeAsync(() => _openChat?.Invoke(chatId));
        }

        /// <summary>
        /// Sends the text typed into a toast. In groups it answers the message (as a reply), so it is clear
        /// what it refers to. Then the message is marked as read, which also removes its notification.
        /// </summary>
        private async Task SendReplyAsync(long chatId, int groupId, int notificationId, long messageId, bool quote, string text)
        {
            try
            {
                // Clicking "Yuborish" may have started the app; TDLib first has to open the database.
                await _lifecycle.WaitForReadyAsync(TimeSpan.FromSeconds(30));
                var replyTo = quote && messageId != 0 ? new TdApi.InputMessageReplyToMessage(0, messageId, null) : null;
                var content = new TdApi.InputMessageText(new TdApi.FormattedText(text, Array.Empty<TdApi.TextEntity>()), null, false);
                await _client.SendAsync<TdApi.Message>(new TdApi.SendMessage(chatId, 0, replyTo, null, null, content));

                if (messageId != 0)
                    await _client.SendAsync<TdApi.Ok>(new TdApi.ViewMessages(chatId, new[] { messageId }, new TdApi.MessageSourceNotification(), true));
                if (groupId != 0 && notificationId != 0)
                    await _client.SendAsync<TdApi.Ok>(new TdApi.RemoveNotificationGroup(groupId, notificationId));
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                Debug.WriteLine($"[Notifications] Reply to {chatId} failed: {ex}");
                TryToast(() => new ToastContentBuilder()
                    .AddArgument(NotificationFormat.ChatIdKey, chatId.ToString(System.Globalization.CultureInfo.InvariantCulture))
                    .AddText(L.Tr("Notify_ReplyFailed"))
                    .AddText(ex.Message)
                    .Show());
            }
        }

        #endregion

        // Toasts are an OS feature that can be off or broken (policy, Focus Assist, a corrupt registration);
        // that must never take the app down.
        private static void TryToast(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Notifications] {ex}");
            }
        }
    }
}
