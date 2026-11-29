using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

using WpfGram.Extensions;
using WpfGram.Services.Telegram;

namespace WpfGram.ViewModels
{
    /// <summary>Reactions: chips, the quick-reaction picker and double click.</summary>
    public partial class MainViewModel
    {
        private readonly ReactionService _reactionService;

        public ReactionService Reactions => _reactionService;

        /// <summary>
        /// Adds the reaction, or takes it back if I had chosen it. The chips change at once (optimistic);
        /// if TDLib refuses, they go back to what TDLib last reported. UI thread only.
        /// </summary>
        public async Task ToggleReactionAsync(MessageViewModel? message, string? key)
        {
            if (message == null || string.IsNullOrEmpty(key) || !message.CanReact)
                return;

            var before = message.ReactionStates;
            bool remove = before.Any(r => r.Key == key && r.IsChosen);
            message.ShowReactions(ReactionRules.Toggle(before, key, _reactionService.MyId, _reactionService.MaxChosen));

            long chatId = message.Message.ChatId, messageId = message.Message.Id;
            try
            {
                // TDLib then sends UpdateMessageInteractionInfo with the real state.
                if (remove)
                    await _reactionService.RemoveAsync(chatId, messageId, key);
                else
                    await _reactionService.AddAsync(chatId, messageId, key);
            }
            catch (Exception ex) when (ex is TdException || ex is TimeoutException)
            {
                Debug.WriteLine($"[MainViewModel.ToggleReaction] {chatId}/{messageId} {key}: {ex.Message}");
                // The message may have been re-sent / replaced meanwhile: only undo on the same message.
                if (message.Message.Id == messageId)
                    message.ResetReactions();
                ShowError("Error_ReactionFailed", ex);
            }
        }

        /// <summary>Double click on a message: toggles the account's default reaction if the message takes it.</summary>
        public async Task ToggleDefaultReactionAsync(MessageViewModel? message)
        {
            if (message == null || !message.CanReact || _reactionService.DefaultReactionKey is not { } defaultKey)
                return;

            // Already chosen: no need to ask TDLib, it is taken back.
            if (message.ReactionStates.Any(r => r.Key == defaultKey && r.IsChosen))
            {
                await ToggleReactionAsync(message, defaultKey);
                return;
            }

            var available = await _reactionService.GetAvailableAsync(message.Message.ChatId, message.Message.Id);
            var key = ReactionRules.DoubleClickReaction(defaultKey, available);
            if (key != null)
                await ToggleReactionAsync(message, key);
        }
    }
}
