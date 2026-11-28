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
using WpfGram.TgHandlers;

using Td = Telegram.Td;
using TdApi = Telegram.Td.Api;

namespace WpfGram.Helpers
{
    public class TgClientHelper
    {
        // Synchronous downloads can take far longer than the default request timeout.
        private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(5);

        public static Td.Client? TgClient = null;
        private static AuthorizationState _authorizationState;
        public static event Action<AuthorizationState> AuthorizationStateUpdated;
        public static event Action<BaseObject> UpdatedRecieved;
        public static event Action<BaseObject> CurrentUserUpdated;
        // Written from the TDLib thread, read from the UI thread.
        private static readonly ConcurrentDictionary<long, Chat> _chats = new();
        // Keeps arrival order so paging stays stable (ConcurrentDictionary has no order).
        private static readonly ConcurrentQueue<Chat> _chatOrder = new();

        private static Td.Client Client =>
            TgClient ?? throw new InvalidOperationException("TDLib client has not been created yet.");

        public static void Init()
        {
            _chats.Clear();
            _chatOrder.Clear();
        }
        public static void OnAuthorizationStateUpdated(AuthorizationState authorizationState)
        {
            _authorizationState = authorizationState;
            AuthorizationStateUpdated?.Invoke(authorizationState);
        }
        public static void OnUpdatedRecieved(BaseObject @object)
        {
            UpdatedRecieved?.Invoke(@object);
            if (@object is Chat chat)
            {
                if (_chats.TryAdd(chat.Id, chat))
                {
                    _chatOrder.Enqueue(chat);
                }
            }
        }
        public static Td.Client CreateTdClient()
        {
            Init();
            return Td.Client.Create(new UpdateHandler());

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
                        await DownloadFile(user.ProfilePhoto.Big.Id);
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

        /// <summary>
        /// Asks TDLib to load chats in batches of 5 until it answers 404 (everything is loaded).
        /// The chats themselves arrive as updates.
        /// </summary>
        public static async Task LoadChatsAsync(ChatList chatList)
        {
            while (true)
            {
                try
                {
                    await Client.SendAsync<Ok>(new LoadChats(chatList, 5));
                }
                catch (TdException ex) when (ex.Code == 404)
                {
                    return;
                }
            }
        }
        public static async Task<List<Chat>> GetChats(int page, int limit)
        {
            Chat[] snapshot = _chatOrder.ToArray();
            return snapshot.Skip((page - 1) * limit).Take(limit).ToList();
        }
        public static async Task<List<Message>> GetMessages(long chatId, long fromMessageId, int offset, int limit)
        {
            var messages = await TrySendAsync<Messages>(new GetChatHistory { ChatId = chatId, FromMessageId = fromMessageId, Offset = offset, Limit = limit, OnlyLocal = false });
            return messages?.MessagesValue?.ToList() ?? new List<Message>();
        }
        public static async Task<List<Chat>> GetChats(long[] ids)
        {
            var results = await Task.WhenAll(ids.Select(id => TrySendAsync<TdApi.Chat>(new GetChat(id))));
            return results.Where(chat => chat != null).Select(chat => chat!).ToList();
        }

        /// <summary>
        /// Downloads the file synchronously (from TDLib's point of view) and returns its local path.
        /// </summary>
        /// <exception cref="TdException">TDLib could not download the file.</exception>
        /// <exception cref="TimeoutException">The download did not finish in time.</exception>
        public async static Task<string> DownloadFile(int fileId)
        {
            var file = await Client.SendAsync<TdApi.File>(new TdApi.DownloadFile(fileId, 1, 0, 0, true), DownloadTimeout);
            return file.Local.Path;
        }

        public static Task<Message?> GetMessage(long chatId, long messageId)
        {
            return TrySendAsync<Message>(new TdApi.GetMessage(chatId, messageId));
        }

        public static Task<TdApi.User?> GetUser(long userId)
        {
            return TrySendAsync<TdApi.User>(new TdApi.GetUser(userId));
        }

        public static Task<TdApi.Chat?> GetChat(long chatId)
        {
            return TrySendAsync<TdApi.Chat>(new TdApi.GetChat(chatId));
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

        public async static Task<string> GetSenderName(MessageSender sender)
        {
            string senderName = string.Empty;

            if (sender is MessageSenderUser senderUser)
            {
                var user = await TgClientHelper.GetUser(senderUser.UserId);
                senderName = $"{user?.FirstName} {user?.LastName}";

            }
            else if (sender is MessageSenderChat senderChat)
            {
                var chat = await TgClientHelper.GetChat(senderChat.ChatId);
                senderName = chat?.Title;
            }
            return senderName;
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
