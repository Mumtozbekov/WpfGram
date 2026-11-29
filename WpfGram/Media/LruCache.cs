using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace WpfGram.Media
{
    /// <summary>
    /// A fixed-size cache that drops the least recently used entry when full. Not thread-safe: the sticker
    /// panel uses it on the UI thread only, to bound the memory of decoded sticker images.
    /// </summary>
    public sealed class LruCache<TKey, TValue> where TKey : notnull
    {
        private readonly Dictionary<TKey, LinkedListNode<(TKey Key, TValue Value)>> _map = new();
        private readonly LinkedList<(TKey Key, TValue Value)> _order = new(); // most recent first

        public LruCache(int capacity)
        {
            if (capacity <= 0)
                throw new ArgumentOutOfRangeException(nameof(capacity));
            Capacity = capacity;
        }

        public int Capacity { get; }

        public int Count => _map.Count;

        /// <summary>Raised with an entry that was dropped to make room.</summary>
        public event Action<TKey, TValue>? Evicted;

        public bool TryGet(TKey key, [MaybeNullWhen(false)] out TValue value)
        {
            if (_map.TryGetValue(key, out var node))
            {
                _order.Remove(node);
                _order.AddFirst(node);
                value = node.Value.Value;
                return true;
            }
            value = default;
            return false;
        }

        public void Set(TKey key, TValue value)
        {
            if (_map.TryGetValue(key, out var existing))
            {
                _order.Remove(existing);
                _map.Remove(key);
            }
            _map[key] = _order.AddFirst((key, value));

            while (_map.Count > Capacity && _order.Last is { } oldest)
            {
                _order.RemoveLast();
                _map.Remove(oldest.Value.Key);
                Evicted?.Invoke(oldest.Value.Key, oldest.Value.Value);
            }
        }

        public void Clear()
        {
            _map.Clear();
            _order.Clear();
        }
    }
}
