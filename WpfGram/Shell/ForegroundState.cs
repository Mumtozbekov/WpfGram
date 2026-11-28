using System;
using System.Threading;

namespace WpfGram.Shell
{
    /// <summary>
    /// What the user is looking at: whether the main window is active and which chat is open.
    /// Written on the UI thread, read from any thread (the notification service reads it on the TDLib thread).
    /// </summary>
    public sealed class ForegroundState
    {
        private volatile bool _isWindowActive;
        private long _openChatId;

        /// <summary>Raised on the UI thread after either value changed.</summary>
        public event Action? Changed;

        /// <summary>The main window is visible, not minimized and has focus.</summary>
        public bool IsWindowActive => _isWindowActive;

        /// <summary>The chat shown in the conversation pane, 0 for none.</summary>
        public long OpenChatId => Interlocked.Read(ref _openChatId);

        public void SetWindowActive(bool active)
        {
            if (_isWindowActive == active)
                return;
            _isWindowActive = active;
            Changed?.Invoke();
        }

        public void SetOpenChat(long chatId)
        {
            if (Interlocked.Exchange(ref _openChatId, chatId) != chatId)
                Changed?.Invoke();
        }

        /// <summary>The user is reading this chat right now, so a toast for it would only be noise.</summary>
        public bool IsChatInFront(long chatId) => chatId != 0 && IsWindowActive && OpenChatId == chatId;
    }
}
