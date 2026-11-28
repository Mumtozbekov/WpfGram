using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;

namespace WpfGram.Services.Telegram
{
    /// <summary>
    /// The loaded messages of one chat, newest first, with O(1) lookup by message id. Not thread-safe:
    /// UI thread only. Pure (no TDLib or WPF types), so it is unit tested.
    /// </summary>
    /// <remarks>
    /// A message that is being sent has a temporary id until TDLib reports UpdateMessageSendSucceeded
    /// (or ...Failed) with the real one; <see cref="ChangeId"/> moves the item to the new key. Old
    /// temporary ids and deleted ids are "retired": the same message arrives both as the SendMessage
    /// result and as UpdateNewMessage, and one of them can be processed after the id was already
    /// replaced, so a retired id is never added again.
    /// </remarks>
    public sealed class MessageList<T> where T : class
    {
        private readonly Func<T, long> _idOf;
        private readonly Dictionary<long, T> _byId = new();
        private readonly HashSet<long> _retired = new();

        public MessageList(Func<T, long> idOf)
        {
            _idOf = idOf ?? throw new ArgumentNullException(nameof(idOf));
        }

        /// <summary>Newest first (index 0 is the newest message).</summary>
        public ObservableCollection<T> Items { get; } = new();

        public int Count => Items.Count;

        public bool Contains(long id) => _byId.ContainsKey(id);

        /// <summary>A replaced temporary id or a deleted message: it will not be added again.</summary>
        public bool IsRetired(long id) => _retired.Contains(id);

        /// <summary>True if a message with this id would be added (checked before creating its view model).</summary>
        public bool CanAdd(long id) => !_byId.ContainsKey(id) && !_retired.Contains(id);

        public bool TryGet(long id, [NotNullWhen(true)] out T? item) => _byId.TryGetValue(id, out item);

        /// <summary>Adds a message that just arrived. False if it is already shown or its id is retired.</summary>
        public bool AddNewest(T item) => Insert(0, item);

        /// <summary>Adds an older message from history. False if it is already shown or its id is retired.</summary>
        public bool AddOldest(T item) => Insert(Items.Count, item);

        private bool Insert(int index, T item)
        {
            long id = _idOf(item);
            if (_byId.ContainsKey(id) || _retired.Contains(id))
                return false;

            Items.Insert(index, item);
            _byId.Add(id, item);
            return true;
        }

        /// <summary>
        /// The message shown under <paramref name="oldId"/> now has <paramref name="newId"/> (it was sent,
        /// or failed and got a new id). Returns the item, which keeps its position, so the caller can
        /// update its contents. Returns null if <paramref name="oldId"/> is not shown. If
        /// <paramref name="newId"/> is somehow already shown, the old item is dropped and the existing
        /// one is returned, so the message never appears twice.
        /// </summary>
        public T? ChangeId(long oldId, long newId)
        {
            if (oldId == newId)
                return _byId.TryGetValue(oldId, out var same) ? same : null;

            if (!_byId.Remove(oldId, out var item))
            {
                _retired.Add(oldId);
                return null;
            }
            _retired.Add(oldId);

            if (_byId.TryGetValue(newId, out var existing))
            {
                Items.Remove(item);
                return existing;
            }

            _byId.Add(newId, item);
            return item;
        }

        /// <summary>
        /// Drops all shown messages (e.g. before showing the history around a found message). Retired
        /// ids stay retired.
        /// </summary>
        public void Clear()
        {
            Items.Clear();
            _byId.Clear();
        }

        /// <summary>Removes the given messages (and retires their ids). Returns how many were shown.</summary>
        public int Remove(IEnumerable<long> ids)
        {
            int removed = 0;
            foreach (long id in ids)
            {
                _retired.Add(id);
                if (_byId.Remove(id, out var item))
                {
                    Items.Remove(item);
                    removed++;
                }
            }
            return removed;
        }
    }
}
