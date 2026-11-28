using System;
using System.Collections.Generic;

namespace WpfGram.ViewModels
{
    public enum MessageSendState
    {
        /// <summary>On the server (or an incoming message).</summary>
        Sent,
        /// <summary>Being sent: MessageSendingStatePending.</summary>
        Pending,
        /// <summary>MessageSendingStateFailed.</summary>
        Failed,
    }

    [Flags]
    public enum MessageActions
    {
        None = 0,
        Reply = 1 << 0,
        Edit = 1 << 1,
        CopyText = 1 << 2,
        CopyLink = 1 << 3,
        Forward = 1 << 4,
        Delete = 1 << 5,
        Resend = 1 << 6,
    }

    public enum DeleteScope
    {
        /// <summary>DeleteMessages(revoke: false).</summary>
        ForMe,
        /// <summary>DeleteMessages(revoke: true).</summary>
        ForEveryone,
    }

    /// <summary>What the context menu needs to know about a message, taken from TDLib's Message and Chat.</summary>
    public readonly record struct MessageFacts(
        MessageSendState SendState,
        bool CanRetry,
        bool IsTextMessage,
        bool HasText,
        bool IsServiceMessage,
        bool CanBeEdited,
        bool CanBeForwarded,
        bool CanBeDeletedOnlyForSelf,
        bool CanBeDeletedForAllUsers,
        bool IsSupergroupOrChannel,
        bool CanWriteToChat);

    /// <summary>
    /// Decides which message actions are offered. Pure (no TDLib or WPF types), so it is unit tested.
    /// TDLib's own Can* flags are authoritative; the rest only hides actions that cannot work yet
    /// (e.g. replying to or linking a message that is still being sent).
    /// </summary>
    public static class MessageActionRules
    {
        public static MessageActions For(in MessageFacts f)
        {
            var actions = MessageActions.None;
            bool sent = f.SendState == MessageSendState.Sent;

            if (sent && !f.IsServiceMessage && f.CanWriteToChat)
                actions |= MessageActions.Reply;
            if (sent && f.IsTextMessage && f.CanBeEdited)
                actions |= MessageActions.Edit;
            if (f.HasText)
                actions |= MessageActions.CopyText;
            // Only supergroups and channels have message links (public or t.me/c/... for members).
            if (sent && f.IsSupergroupOrChannel && !f.IsServiceMessage)
                actions |= MessageActions.CopyLink;
            if (sent && f.CanBeForwarded)
                actions |= MessageActions.Forward;
            if (f.CanBeDeletedOnlyForSelf || f.CanBeDeletedForAllUsers)
                actions |= MessageActions.Delete;
            if (f.SendState == MessageSendState.Failed && f.CanRetry)
                actions |= MessageActions.Resend;

            return actions;
        }

        /// <summary>The choices in the delete dialog, the default first. Empty if it cannot be deleted.</summary>
        public static IReadOnlyList<DeleteScope> DeleteScopes(in MessageFacts f)
        {
            var scopes = new List<DeleteScope>(2);
            if (f.CanBeDeletedOnlyForSelf)
                scopes.Add(DeleteScope.ForMe);
            if (f.CanBeDeletedForAllUsers)
                scopes.Add(DeleteScope.ForEveryone);
            return scopes;
        }
    }
}
