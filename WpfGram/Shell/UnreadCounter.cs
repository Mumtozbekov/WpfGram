using System;

using WpfGram.Services.Telegram;

using TdApi = Telegram.Td.Api;

namespace WpfGram.Shell
{
    /// <summary>
    /// Unread messages in unmuted chats of the main list (UpdateUnreadMessageCount), for the taskbar badge
    /// and the tray tooltip. Muted chats are left out like in the official apps.
    /// </summary>
    public sealed class UnreadCounter : IDisposable
    {
        private readonly IDisposable _subscription;
        private volatile int _count;

        /// <summary>Raised on the TDLib thread when the count changed.</summary>
        public event Action<int>? Changed;

        public int Count => _count;

        public UnreadCounter(UpdateRouter router)
        {
            _subscription = router.Subscribe<TdApi.UpdateUnreadMessageCount>(u =>
            {
                if (u.ChatList is not TdApi.ChatListMain || u.UnreadUnmutedCount == _count)
                    return;
                _count = u.UnreadUnmutedCount;
                Changed?.Invoke(_count);
            });
        }

        public void Dispose() => _subscription.Dispose();

        /// <summary>Back to 0 (after a log-out).</summary>
        public void Reset()
        {
            _count = 0;
            Changed?.Invoke(0);
        }
    }
}
