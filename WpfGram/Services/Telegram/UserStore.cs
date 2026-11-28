using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;

using TdApi = Telegram.Td.Api;

namespace WpfGram.Services.Telegram
{
    /// <summary>
    /// Cache of TDLib users, kept current from UpdateUser / UpdateUserStatus.
    /// </summary>
    /// <remarks>
    /// TDLib sends UpdateUser before it references a user anywhere, so <see cref="GetAsync"/> is
    /// normally answered from the cache; a request is sent only on a miss, and concurrent misses
    /// for the same id share one request.
    /// </remarks>
    public sealed class UserStore : IDisposable
    {
        private readonly ITelegramClient _client;
        private readonly ConcurrentDictionary<long, TdApi.User> _users = new();
        private readonly ConcurrentDictionary<long, Task<TdApi.User>> _inFlight = new();
        private readonly List<IDisposable> _subscriptions;

        /// <summary>Raised on the TDLib thread after a cached user changed.</summary>
        public event Action<TdApi.User>? UserUpdated;

        public UserStore(ITelegramClient client, UpdateRouter router)
        {
            _client = client;
            _subscriptions = new List<IDisposable>
            {
                router.Subscribe<TdApi.UpdateUser>(OnUpdateUser),
                router.Subscribe<TdApi.UpdateUserStatus>(OnUpdateUserStatus),
            };
        }

        public void Dispose() => _subscriptions.ForEach(s => s.Dispose());

        /// <summary>Forgets every user (after a log-out).</summary>
        public void Reset()
        {
            _users.Clear();
            _inFlight.Clear();
        }

        public bool TryGet(long userId, [NotNullWhen(true)] out TdApi.User? user) => _users.TryGetValue(userId, out user);

        /// <summary>Returns the cached user, or fetches it once.</summary>
        /// <exception cref="WpfGram.Extensions.TdException">TDLib does not know the user.</exception>
        public Task<TdApi.User> GetAsync(long userId)
        {
            if (_users.TryGetValue(userId, out var cached))
                return Task.FromResult(cached);

            var tcs = new TaskCompletionSource<TdApi.User>(TaskCreationOptions.RunContinuationsAsynchronously);
            var task = _inFlight.GetOrAdd(userId, tcs.Task);
            if (task == tcs.Task)
                _ = FetchAsync(userId, tcs);
            return task;
        }

        private async Task FetchAsync(long userId, TaskCompletionSource<TdApi.User> tcs)
        {
            try
            {
                var user = await _client.SendAsync<TdApi.User>(new TdApi.GetUser(userId)).ConfigureAwait(false);
                // An UpdateUser may have arrived meanwhile; keep the object that is already shared.
                tcs.TrySetResult(_users.GetOrAdd(userId, user));
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
            finally
            {
                _inFlight.TryRemove(new KeyValuePair<long, Task<TdApi.User>>(userId, tcs.Task));
            }
        }

        private void OnUpdateUser(TdApi.UpdateUser update)
        {
            _users[update.User.Id] = update.User;
            UserUpdated?.Invoke(update.User);
        }

        private void OnUpdateUserStatus(TdApi.UpdateUserStatus update)
        {
            if (!_users.TryGetValue(update.UserId, out var user))
                return;

            lock (user)
            {
                user.Status = update.Status;
            }
            UserUpdated?.Invoke(user);
        }
    }
}
