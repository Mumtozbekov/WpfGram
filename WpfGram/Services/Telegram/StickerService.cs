using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

using WpfGram.Extensions;
using WpfGram.Media;

using TdApi = Telegram.Td.Api;

namespace WpfGram.Services.Telegram
{
    /// <summary>
    /// Stickers from TDLib: the installed regular sets, the recent stickers, a set's stickers (fetched once,
    /// when the panel first shows it), suggestions for an emoji, and sending one.
    /// </summary>
    public sealed class StickerService : IDisposable
    {
        public const int SuggestionLimit = 10;

        private readonly ITelegramClient _client;
        private readonly List<IDisposable> _subscriptions;
        private readonly ConcurrentDictionary<long, Task<TdApi.StickerSet?>> _sets = new();

        public StickerService(ITelegramClient client, UpdateRouter router)
        {
            _client = client;
            _subscriptions = new List<IDisposable>
            {
                router.Subscribe<TdApi.UpdateInstalledStickerSets>(u =>
                {
                    if (u.StickerType is TdApi.StickerTypeRegular)
                        Changed?.Invoke();
                }),
                router.Subscribe<TdApi.UpdateRecentStickers>(u =>
                {
                    if (!u.IsAttached)
                        Changed?.Invoke();
                }),
            };
        }

        public void Dispose() => _subscriptions.ForEach(s => s.Dispose());

        /// <summary>The installed sets or the recent stickers changed (TDLib thread).</summary>
        public event Action? Changed;

        /// <summary>After a log-out: the next account has other sets.</summary>
        public void Reset() => _sets.Clear();

        public static StickerKind KindOf(TdApi.StickerFormat? format) => format switch
        {
            TdApi.StickerFormatTgs => StickerKind.Tgs,
            TdApi.StickerFormatWebm => StickerKind.Webm,
            _ => StickerKind.Webp,
        };

        public static ThumbnailKind KindOf(TdApi.Thumbnail? thumbnail) => thumbnail?.Format switch
        {
            null => ThumbnailKind.None,
            TdApi.ThumbnailFormatWebp => ThumbnailKind.Webp,
            TdApi.ThumbnailFormatJpeg => ThumbnailKind.Jpeg,
            TdApi.ThumbnailFormatPng => ThumbnailKind.Png,
            TdApi.ThumbnailFormatTgs => ThumbnailKind.Tgs,
            TdApi.ThumbnailFormatWebm => ThumbnailKind.Webm,
            _ => ThumbnailKind.Other,
        };

        /// <summary>The file of the sticker's still picture (see <see cref="StickerVisual.StillFor"/>), or null.</summary>
        public static TdApi.File? StillFile(TdApi.Sticker sticker) =>
            StickerVisual.StillFor(KindOf(sticker.Format), KindOf(sticker.Thumbnail)) switch
            {
                StillSource.Thumbnail => sticker.Thumbnail.File,
                StillSource.StickerFile => sticker.StickerValue,
                _ => null,
            };

        public async Task<IReadOnlyList<TdApi.StickerSetInfo>> GetInstalledSetsAsync()
        {
            try
            {
                var sets = await _client.SendAsync<TdApi.StickerSets>(new TdApi.GetInstalledStickerSets(new TdApi.StickerTypeRegular())).ConfigureAwait(false);
                return sets.Sets?.Where(s => s != null).ToArray() ?? Array.Empty<TdApi.StickerSetInfo>();
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                Debug.WriteLine($"[StickerService.GetInstalledSets] {ex.Message}");
                return Array.Empty<TdApi.StickerSetInfo>();
            }
        }

        public async Task<IReadOnlyList<TdApi.Sticker>> GetRecentAsync()
        {
            try
            {
                var stickers = await _client.SendAsync<TdApi.Stickers>(new TdApi.GetRecentStickers(false)).ConfigureAwait(false);
                return stickers.StickersValue?.Where(s => s != null).ToArray() ?? Array.Empty<TdApi.Sticker>();
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                Debug.WriteLine($"[StickerService.GetRecent] {ex.Message}");
                return Array.Empty<TdApi.Sticker>();
            }
        }

        /// <summary>The set with its stickers; asked from TDLib once per set (null if that failed, retried next time).</summary>
        public Task<TdApi.StickerSet?> GetSetAsync(long setId) => _sets.GetOrAdd(setId, LoadSetAsync);

        private async Task<TdApi.StickerSet?> LoadSetAsync(long setId)
        {
            try
            {
                return await _client.SendAsync<TdApi.StickerSet>(new TdApi.GetStickerSet(setId)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                Debug.WriteLine($"[StickerService.GetSet] {setId}: {ex.Message}");
                _sets.TryRemove(setId, out _);
                return null;
            }
        }

        /// <summary>Forgets cached sets (their stickers changed, e.g. after UpdateInstalledStickerSets).</summary>
        public void InvalidateSets() => _sets.Clear();

        /// <summary>Up to <see cref="SuggestionLimit"/> regular stickers for <paramref name="emoji"/> (installed sets first).</summary>
        public async Task<IReadOnlyList<TdApi.Sticker>> SuggestAsync(string emoji, long chatId)
        {
            try
            {
                var stickers = await _client.SendAsync<TdApi.Stickers>(
                    new TdApi.GetStickers(new TdApi.StickerTypeRegular(), emoji, SuggestionLimit, chatId)).ConfigureAwait(false);
                return stickers.StickersValue?.Where(s => s != null).Take(SuggestionLimit).ToArray() ?? Array.Empty<TdApi.Sticker>();
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                Debug.WriteLine($"[StickerService.Suggest] {emoji}: {ex.Message}");
                return Array.Empty<TdApi.Sticker>();
            }
        }

        /// <summary>
        /// Sends <paramref name="sticker"/> (InputMessageSticker), as a reply to <paramref name="replyToMessageId"/>
        /// when it is not 0, and puts it first in the recent stickers. Returns TDLib's temporary message.
        /// </summary>
        /// <exception cref="TdException">TDLib refused (e.g. stickers are not allowed in the chat).</exception>
        public async Task<TdApi.Message> SendAsync(long chatId, long replyToMessageId, TdApi.Sticker sticker)
        {
            var file = InputFileOf(sticker);
            var content = new TdApi.InputMessageSticker(file, null, sticker.Width, sticker.Height, sticker.Emoji ?? string.Empty);
            TdApi.InputMessageReplyTo? replyTo = replyToMessageId != 0
                ? new TdApi.InputMessageReplyToMessage(0, replyToMessageId, null) // chat 0 = this chat
                : null;
            var message = await _client.SendAsync<TdApi.Message>(new TdApi.SendMessage(chatId, 0, replyTo, null, null, content)).ConfigureAwait(false);

            // The panel's "recent" row; failing here does not matter for the message.
            _client.SendAsync<TdApi.Stickers>(new TdApi.AddRecentSticker(false, InputFileOf(sticker))).Forget();
            return message;
        }

        // The remote id stays valid across sessions; the local file id is the fallback.
        private static TdApi.InputFile InputFileOf(TdApi.Sticker sticker) =>
            !string.IsNullOrEmpty(sticker.StickerValue?.Remote?.Id)
                ? new TdApi.InputFileRemote(sticker.StickerValue.Remote.Id)
                : new TdApi.InputFileId(sticker.StickerValue?.Id ?? 0);
    }
}
