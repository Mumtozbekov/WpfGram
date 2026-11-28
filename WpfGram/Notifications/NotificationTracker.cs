using System.Collections.Generic;
using System.Linq;

namespace WpfGram.Notifications
{
    /// <summary>
    /// TDLib's active notifications by group, as UpdateActiveNotifications / UpdateNotificationGroup report
    /// them. Tells which notifications are new (to show a toast) and which disappeared (to remove a toast).
    /// Thread-safe.
    /// </summary>
    public sealed class NotificationTracker
    {
        private readonly object _lock = new();
        private readonly Dictionary<int, Group> _groups = new();

        public readonly record struct ActiveGroup(int GroupId, long ChatId, IReadOnlyCollection<int> NotificationIds);

        /// <param name="Added">Notifications not known before, in the order TDLib sent them.</param>
        /// <param name="Removed">Known notifications that are gone.</param>
        /// <param name="GroupCleared">The whole group is gone (total count 0).</param>
        public sealed record GroupChange(IReadOnlyList<int> Added, IReadOnlyList<int> Removed, bool GroupCleared);

        /// <summary>Replaces everything with TDLib's list (UpdateActiveNotifications, sent at start-up).</summary>
        public void Reset(IEnumerable<ActiveGroup> groups)
        {
            lock (_lock)
            {
                _groups.Clear();
                foreach (var g in groups)
                    _groups[g.GroupId] = new Group(g.ChatId, g.NotificationIds);
            }
        }

        /// <summary>Applies an UpdateNotificationGroup.</summary>
        public GroupChange Apply(int groupId, long chatId, IEnumerable<int> added, IEnumerable<int> removed, int totalCount)
        {
            lock (_lock)
            {
                if (!_groups.TryGetValue(groupId, out var group))
                    _groups[groupId] = group = new Group(chatId, Enumerable.Empty<int>());
                group.ChatId = chatId;

                var gone = new List<int>();
                foreach (int id in removed)
                {
                    if (group.Ids.Remove(id))
                        gone.Add(id);
                }

                var fresh = new List<int>();
                foreach (int id in added)
                {
                    if (group.Ids.Add(id))
                        fresh.Add(id);
                }

                if (totalCount == 0)
                {
                    gone.AddRange(group.Ids.Where(id => !gone.Contains(id)));
                    _groups.Remove(groupId);
                    return new GroupChange(System.Array.Empty<int>(), gone, true);
                }
                return new GroupChange(fresh, gone, false);
            }
        }

        public bool Contains(int groupId, int notificationId)
        {
            lock (_lock)
                return _groups.TryGetValue(groupId, out var g) && g.Ids.Contains(notificationId);
        }

        public bool TryGetChatId(int groupId, out long chatId)
        {
            lock (_lock)
            {
                if (_groups.TryGetValue(groupId, out var g))
                {
                    chatId = g.ChatId;
                    return true;
                }
                chatId = 0;
                return false;
            }
        }

        private sealed class Group
        {
            public Group(long chatId, IEnumerable<int> ids)
            {
                ChatId = chatId;
                Ids = new HashSet<int>(ids);
            }

            public long ChatId;
            public readonly HashSet<int> Ids;
        }
    }
}
