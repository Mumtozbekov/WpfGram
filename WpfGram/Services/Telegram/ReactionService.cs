using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

using WpfGram.Extensions;
using WpfGram.ViewModels;

using TdApi = Telegram.Td.Api;

namespace WpfGram.Services.Telegram
{
    /// <summary>
    /// TDLib side of message reactions: converts reaction types to the string keys of
    /// <see cref="ReactionRules"/>, keeps the default reaction (UpdateDefaultReactionType) and my user id,
    /// asks which reactions a message accepts, adds/removes them and loads custom emoji images and avatars.
    /// </summary>
    public sealed class ReactionService : IDisposable
    {
        private readonly ITelegramClient _client;
        private readonly UserStore _users;
        private readonly ChatStore _chats;
        private readonly FileStore _files;
        private readonly List<IDisposable> _subscriptions;
        // Image path of a custom emoji (its WEBP thumbnail), loaded once per id.
        private readonly ConcurrentDictionary<long, Task<string?>> _customEmoji = new();

        private volatile string? _defaultKey;
        private long _myId;

        public ReactionService(ITelegramClient client, UpdateRouter router, UserStore users, ChatStore chats, FileStore files)
        {
            _client = client;
            _users = users;
            _chats = chats;
            _files = files;
            _subscriptions = new List<IDisposable>
            {
                router.Subscribe<TdApi.UpdateDefaultReactionType>(u => _defaultKey = ToKey(u.ReactionType)),
                router.Subscribe<TdApi.UpdateOption>(u =>
                {
                    if (u.Name == "my_id")
                        System.Threading.Interlocked.Exchange(ref _myId, u.Value is TdApi.OptionValueInteger i ? i.Value : 0);
                }),
            };
        }

        public void Dispose() => _subscriptions.ForEach(s => s.Dispose());

        /// <summary>After a log-out: the next account has its own id, default reaction and files.</summary>
        public void Reset()
        {
            _defaultKey = null;
            System.Threading.Interlocked.Exchange(ref _myId, 0);
            _customEmoji.Clear();
        }

        /// <summary>The account's default reaction (double click), or null before TDLib sent it.</summary>
        public string? DefaultReactionKey => _defaultKey;

        /// <summary>My user id (option "my_id"); 0 before authorization.</summary>
        public long MyId => System.Threading.Interlocked.Read(ref _myId);

        public bool IsPremium => _users.TryGet(MyId, out var me) && me.IsPremium;

        public int MaxChosen => ReactionRules.MaxChosen(IsPremium);

        public static string? ToKey(TdApi.ReactionType? type) => type switch
        {
            TdApi.ReactionTypeEmoji e when !string.IsNullOrEmpty(e.Emoji) => ReactionRules.EmojiKey(e.Emoji),
            TdApi.ReactionTypeCustomEmoji c => ReactionRules.CustomEmojiKey(c.CustomEmojiId),
            _ => null,
        };

        public static TdApi.ReactionType? FromKey(string key)
        {
            if (ReactionRules.EmojiOf(key) is { } emoji)
                return new TdApi.ReactionTypeEmoji(emoji);
            if (ReactionRules.CustomEmojiIdOf(key) is long id)
                return new TdApi.ReactionTypeCustomEmoji(id);
            return null;
        }

        public static long SenderId(TdApi.MessageSender? sender) => sender switch
        {
            TdApi.MessageSenderUser u => u.UserId,
            TdApi.MessageSenderChat c => c.ChatId,
            _ => 0,
        };

        /// <summary>The reactions of <paramref name="info"/> in TDLib's order (paid/unknown types skipped).</summary>
        public static IReadOnlyList<ReactionState> ToStates(TdApi.MessageInteractionInfo? info)
        {
            var reactions = info?.Reactions;
            if (reactions == null || reactions.Length == 0)
                return Array.Empty<ReactionState>();

            var result = new List<ReactionState>(reactions.Length);
            foreach (var r in reactions)
            {
                if (r == null || ToKey(r.Type) is not { } key)
                    continue;
                var senders = (r.RecentSenderIds ?? Array.Empty<TdApi.MessageSender>()).Select(SenderId).Where(id => id != 0).ToArray();
                result.Add(new ReactionState(key, r.TotalCount, r.IsChosen, senders));
            }
            return result;
        }

        /// <summary>
        /// The reactions <paramref name="messageId"/> accepts, in display order (top, recent, popular).
        /// Premium-only ones are left out for a non-Premium account. Empty if the message takes none.
        /// </summary>
        public async Task<IReadOnlyList<string>> GetAvailableAsync(long chatId, long messageId)
        {
            try
            {
                var available = await _client.SendAsync<TdApi.AvailableReactions>(
                    new TdApi.GetMessageAvailableReactions(chatId, messageId, ReactionRules.QuickCount)).ConfigureAwait(false);
                bool premium = IsPremium;
                IEnumerable<string> Keys(TdApi.AvailableReaction[]? list) =>
                    (list ?? Array.Empty<TdApi.AvailableReaction>())
                        .Where(a => a != null && (premium || !a.NeedsPremium))
                        .Select(a => ToKey(a.Type))
                        .OfType<string>();
                return ReactionRules.Available(Keys(available.TopReactions), Keys(available.RecentReactions), Keys(available.PopularReactions));
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                Debug.WriteLine($"[ReactionService.GetAvailable] {chatId}/{messageId}: {ex.Message}");
                return Array.Empty<string>();
            }
        }

        /// <exception cref="TdException">TDLib refused (e.g. the reaction is not allowed any more).</exception>
        public Task AddAsync(long chatId, long messageId, string key)
        {
            var type = FromKey(key) ?? throw new ArgumentException($"Not a reaction key: {key}", nameof(key));
            // updateRecentReactions: the reaction moves to the front of "recent" for the next picker.
            return _client.SendAsync<TdApi.Ok>(new TdApi.AddMessageReaction(chatId, messageId, type, false, true));
        }

        /// <exception cref="TdException">TDLib refused.</exception>
        public Task RemoveAsync(long chatId, long messageId, string key)
        {
            var type = FromKey(key) ?? throw new ArgumentException($"Not a reaction key: {key}", nameof(key));
            return _client.SendAsync<TdApi.Ok>(new TdApi.RemoveMessageReaction(chatId, messageId, type));
        }

        /// <summary>
        /// A local image of the custom emoji: its WEBP thumbnail (or the sticker itself when it is WEBP).
        /// Animated (TGS/WEBM) custom emoji without a still thumbnail give null. Low download priority.
        /// </summary>
        public Task<string?> GetCustomEmojiPathAsync(long customEmojiId) =>
            _customEmoji.GetOrAdd(customEmojiId, LoadCustomEmojiAsync);

        private async Task<string?> LoadCustomEmojiAsync(long customEmojiId)
        {
            try
            {
                var stickers = await _client.SendAsync<TdApi.Stickers>(new TdApi.GetCustomEmojiStickers(new[] { customEmojiId })).ConfigureAwait(false);
                var sticker = stickers.StickersValue?.FirstOrDefault();
                if (sticker == null)
                    return null;
                var file = sticker.Thumbnail?.Format is TdApi.ThumbnailFormatWebp or TdApi.ThumbnailFormatPng or TdApi.ThumbnailFormatJpeg
                    ? sticker.Thumbnail.File
                    : sticker.Format is TdApi.StickerFormatWebp ? sticker.StickerValue : null;
                return file == null ? null : await _files.DownloadAsync(file.Id, priority: 1).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException || ex is InvalidOperationException || ex is OperationCanceledException)
            {
                Debug.WriteLine($"[ReactionService.CustomEmoji] {customEmojiId}: {ex.Message}");
                _customEmoji.TryRemove(customEmojiId, out _); // try again next time
                return null;
            }
        }

        /// <summary>Name and small photo (downloaded) of a user or chat that reacted.</summary>
        public async Task<(string Name, string? Photo)> GetSenderAsync(long senderId)
        {
            try
            {
                TdApi.File? photo;
                string name;
                if (senderId > 0)
                {
                    var user = await _users.GetAsync(senderId).ConfigureAwait(false);
                    name = $"{user.FirstName} {user.LastName}".Trim();
                    photo = user.ProfilePhoto?.Small;
                }
                else
                {
                    var chat = await _chats.GetAsync(senderId).ConfigureAwait(false);
                    name = chat.Title ?? string.Empty;
                    photo = chat.Photo?.Small;
                }
                if (photo == null)
                    return (name, null);
                string path = photo.Local.IsDownloadingCompleted ? photo.Local.Path : await _files.DownloadAsync(photo.Id).ConfigureAwait(false);
                return (name, path);
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException || ex is InvalidOperationException || ex is OperationCanceledException)
            {
                Debug.WriteLine($"[ReactionService.GetSender] {senderId}: {ex.Message}");
                return (string.Empty, null);
            }
        }
    }
}
