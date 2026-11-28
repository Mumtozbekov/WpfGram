using System;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Threading;

using TdApi = Telegram.Td.Api;

namespace WpfGram.Services.Telegram
{
    /// <summary>
    /// Routes TDLib updates to subscribers by their exact runtime type.
    /// </summary>
    /// <remarks>
    /// Handlers are invoked synchronously on the TDLib thread, in subscription order.
    /// They must be fast and must not touch WPF objects directly: a subscriber that updates
    /// view models or UI is responsible for marshalling to <c>Application.Current.Dispatcher</c>.
    /// An exception thrown by one handler is logged and does not stop the others.
    /// </remarks>
    public sealed class UpdateRouter
    {
        private readonly ConcurrentDictionary<Type, ImmutableList<Delegate>> _handlers = new();

        /// <summary>
        /// Subscribes to updates of type <typeparamref name="TUpdate"/> (exact type match).
        /// <c>Subscribe&lt;TdApi.BaseObject&gt;</c> receives every update.
        /// Dispose the returned object to unsubscribe.
        /// </summary>
        public IDisposable Subscribe<TUpdate>(Action<TUpdate> handler) where TUpdate : TdApi.BaseObject
        {
            ArgumentNullException.ThrowIfNull(handler);

            Action<TdApi.BaseObject> wrapper = update => handler((TUpdate)update);
            _handlers.AddOrUpdate(
                typeof(TUpdate),
                _ => ImmutableList.Create<Delegate>(wrapper),
                (_, list) => list.Add(wrapper));

            return new Subscription(this, typeof(TUpdate), wrapper);
        }

        /// <summary>Called by the TDLib update handler for every incoming update.</summary>
        public void Publish(TdApi.BaseObject update)
        {
            if (update == null)
                return;

            Dispatch(update.GetType(), update);
            Dispatch(typeof(TdApi.BaseObject), update);
        }

        private void Dispatch(Type type, TdApi.BaseObject update)
        {
            if (!_handlers.TryGetValue(type, out var handlers))
                return;

            foreach (var handler in handlers)
            {
                try
                {
                    ((Action<TdApi.BaseObject>)handler)(update);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[UpdateRouter] Handler for {update.GetType().Name} failed: {ex}");
                }
            }
        }

        private void Unsubscribe(Type type, Delegate wrapper)
        {
            _handlers.AddOrUpdate(type, _ => ImmutableList<Delegate>.Empty, (_, list) => list.Remove(wrapper));
        }

        private sealed class Subscription : IDisposable
        {
            private UpdateRouter? _router;
            private readonly Type _type;
            private readonly Delegate _wrapper;

            public Subscription(UpdateRouter router, Type type, Delegate wrapper)
            {
                _router = router;
                _type = type;
                _wrapper = wrapper;
            }

            public void Dispose()
            {
                Interlocked.Exchange(ref _router, null)?.Unsubscribe(_type, _wrapper);
            }
        }
    }
}
