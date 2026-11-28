using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Telegram.Td.Api;

using WpfGram.Extensions;
using WpfGram.Services.Telegram;
using WpfGram.TgHandlers;

using Td = Telegram.Td;
using TdApi = Telegram.Td.Api;

namespace WpfGram.Helpers
{
    public class TgClientHelper
    {
        public static Td.Client? TgClient = null;
        private static AuthorizationState _authorizationState;
        public static event Action<AuthorizationState> AuthorizationStateUpdated;
        /// <summary>
        /// Legacy catch-all event, fed from <see cref="UpdateRouter"/> (and request results routed
        /// through DefaultHandler). New code should use <c>UpdateRouter.Subscribe&lt;T&gt;</c>.
        /// </summary>
        [Obsolete("Use UpdateRouter.Subscribe<TUpdate>() instead.")]
        public static event Action<BaseObject> UpdateReceived;
        public static event Action<BaseObject> CurrentUserUpdated;

        private static Td.Client Client =>
            TgClient ?? throw new InvalidOperationException("TDLib client has not been created yet.");

        public static void OnAuthorizationStateUpdated(AuthorizationState authorizationState)
        {
            _authorizationState = authorizationState;
            AuthorizationStateUpdated?.Invoke(authorizationState);
        }
        /// <summary>Raises the legacy <see cref="UpdateReceived"/> event.</summary>
        public static void OnUpdateReceived(BaseObject @object)
        {
#pragma warning disable CS0618 // the bridge itself has to raise the obsolete event
            UpdateReceived?.Invoke(@object);
#pragma warning restore CS0618
        }
        public static Td.Client CreateTdClient(UpdateRouter router)
        {
            return Td.Client.Create(new UpdateHandler(router));
        }
        public static AuthorizationState GetAuthorizationState()
        {

            return _authorizationState;

        }

        public static async Task OnCurrentUserUpdated(BaseObject @object)
        {
            if (@object is User user)
            {
                if (user.ProfilePhoto != null && string.IsNullOrEmpty(user.ProfilePhoto.Big.Local.Path))
                {
                    try
                    {
                        await App.GetRequiredService<FileStore>().DownloadAsync(user.ProfilePhoto.Big.Id);
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"[TgClientHelper.OnCurrentUserUpdated] Profile photo download failed: {ex}");
                    }
                }

                Global.Data.User = user;
            }
            CurrentUserUpdated?.Invoke(@object);
        }

        public static async Task<List<Message>> GetMessages(long chatId, long fromMessageId, int offset, int limit)
        {
            var messages = await TrySendAsync<Messages>(new GetChatHistory { ChatId = chatId, FromMessageId = fromMessageId, Offset = offset, Limit = limit, OnlyLocal = false });
            return messages?.MessagesValue?.ToList() ?? new List<Message>();
        }

        public static Task<Message?> GetMessage(long chatId, long messageId)
        {
            return TrySendAsync<Message>(new TdApi.GetMessage(chatId, messageId));
        }

        public static Task<TdApi.BasicGroupFullInfo?> GetBasicGroupFullInfo(long groupId)
        {
            return TrySendAsync<TdApi.BasicGroupFullInfo>(new TdApi.GetBasicGroupFullInfo(groupId));
        }
        public static Task<TdApi.SupergroupFullInfo?> GetSupergroupFullInfo(long groupId)
        {
            return TrySendAsync<TdApi.SupergroupFullInfo>(new TdApi.GetSupergroupFullInfo(groupId));
        }
        public static Task<TdApi.UserFullInfo?> GetUserFullInfo(long userId)
        {
            return TrySendAsync<TdApi.UserFullInfo>(new TdApi.GetUserFullInfo(userId));
        }

        /// <summary>Display name of a message sender, resolved through the stores (usually cache hits).</summary>
        public static async Task<string> GetSenderName(MessageSender? sender, UserStore users, ChatStore chats)
        {
            switch (sender)
            {
                case MessageSenderUser senderUser:
                    var user = await users.GetAsync(senderUser.UserId);
                    return $"{user.FirstName} {user.LastName}";
                case MessageSenderChat senderChat:
                    var chat = await chats.GetAsync(senderChat.ChatId);
                    return chat.Title;
                default:
                    return string.Empty;
            }
        }

        internal static Task<FoundChatMessages?> GetChatShared(long chatId, TdApi.SearchMessagesFilter _filter, long _fromMessageId = 0)
        {
            return TrySendAsync<FoundChatMessages>(new SearchChatMessages(chatId, "", null, _fromMessageId, 0, 10, _filter, 0));
        }

        /// <summary>
        /// Sends a request and returns null (after logging) when TDLib answers with an error or times out,
        /// matching the null-on-failure behaviour these helpers always had.
        /// </summary>
        private static async Task<T?> TrySendAsync<T>(TdApi.Function fn, [CallerMemberName] string caller = "")
            where T : class, TdApi.BaseObject
        {
            try
            {
                return await Client.SendAsync<T>(fn);
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                Debug.WriteLine($"[TgClientHelper.{caller}] {fn.GetType().Name} failed: {ex}");
                return null;
            }
        }
    }
}
