using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Telegram.Td.Api;

using WpfGram.Emoji;
using WpfGram.Extensions;
using WpfGram.Media;
using WpfGram.Services.Telegram;

namespace WpfGram.ViewModels
{
    /// <summary>Stickers: sending from the panel, and suggestions while the input is a single emoji.</summary>
    public partial class MainViewModel
    {
        private static readonly TimeSpan SuggestDelay = TimeSpan.FromMilliseconds(300);

        private StickerService _stickers = null!;
        private StickerImageLoader _stickerImages = null!;
        private CancellationTokenSource? _suggestCts;

        /// <summary>Stickers for the emoji in the input (GetStickers, up to 10), shown above the composer.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasStickerSuggestions))]
        private IReadOnlyList<StickerItemViewModel> _stickerSuggestions = Array.Empty<StickerItemViewModel>();

        public bool HasStickerSuggestions => StickerSuggestions.Count > 0;

        private void InitializeStickers(StickerService stickers, StickerImageLoader images)
        {
            _stickers = stickers;
            _stickerImages = images;
        }

        partial void OnMessageTextChanged(string value) => UpdateStickerSuggestions(value);

        private void UpdateStickerSuggestions(string text)
        {
            _suggestCts?.Cancel();
            _suggestCts?.Dispose();
            _suggestCts = null;

            string? emoji = EmojiText.SingleEmoji(text);
            var chat = SelectedChat;
            if (emoji == null || chat == null || ComposerMode == ComposerMode.Edit)
            {
                if (StickerSuggestions.Count > 0)
                    StickerSuggestions = Array.Empty<StickerItemViewModel>();
                return;
            }

            var cts = _suggestCts = new CancellationTokenSource();
            SuggestAsync(emoji, chat, cts.Token).Forget();
        }

        private async Task SuggestAsync(string emoji, ChatViewModel chat, CancellationToken ct)
        {
            try
            {
                await Task.Delay(SuggestDelay, ct); // typing: wait for a pause
            }
            catch (OperationCanceledException)
            {
                return;
            }

            var stickers = await _stickers.SuggestAsync(emoji, chat.Chat.Id);
            if (ct.IsCancellationRequested || SelectedChat != chat)
                return;

            var items = stickers.Take(StickerService.SuggestionLimit).Select(s => new StickerItemViewModel(_stickerImages, s)).ToArray();
            foreach (var item in items)
                item.EnsureImage(); // all of them are on screen
            StickerSuggestions = items;
        }

        [RelayCommand]
        private void DismissStickerSuggestions()
        {
            _suggestCts?.Cancel();
            StickerSuggestions = Array.Empty<StickerItemViewModel>();
        }

        /// <summary>A suggested sticker replaces the emoji that was typed.</summary>
        [RelayCommand]
        private async Task SendSuggestedStickerAsync(StickerItemViewModel? item)
        {
            if (item?.Sticker == null)
                return;
            string typed = MessageText;
            if (await SendStickerAsync(item.Sticker) && MessageText == typed)
                MessageText = string.Empty;
            StickerSuggestions = Array.Empty<StickerItemViewModel>();
        }

        /// <summary>
        /// Sends the sticker to the open chat, as a reply in reply mode (edit mode is left alone: a sticker is
        /// never an edit). Returns false if TDLib refused. UI thread only.
        /// </summary>
        public async Task<bool> SendStickerAsync(Sticker sticker)
        {
            var chat = SelectedChat;
            if (chat == null)
                return false;
            var mode = ComposerMode;
            var target = ComposerTarget;
            long replyTo = mode == ComposerMode.Reply && target != null ? target.Message.Id : 0;
            try
            {
                var sent = await _stickers.SendAsync(chat.Chat.Id, replyTo, sticker);
                chat.AddNewMessage(sent);
                if (mode == ComposerMode.Reply && ReferenceEquals(ComposerTarget, target))
                    ResetComposer();
                return true;
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                Debug.WriteLine($"[MainViewModel.SendSticker] chat {chat.Chat.Id}: {ex.Message}");
                ShowError("Error_StickerFailed", ex);
                return false;
            }
        }
    }
}
