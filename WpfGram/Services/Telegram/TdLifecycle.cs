using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

using WpfGram.Extensions;
using WpfGram.Helpers;
using WpfGram.TgHandlers;

using TdApi = Telegram.Td.Api;

namespace WpfGram.Services.Telegram
{
    /// <summary>
    /// Starts and stops the TDLib client: sends SetTdlibParameters as soon as TDLib asks for them (whether
    /// or not a window is shown) and closes the database cleanly on exit with Close → AuthorizationStateClosed.
    /// Without Close, TDLib is killed with the process in the middle of writing and the database can break.
    /// After a log-out TDLib closes the client by itself; <see cref="Restart"/> then creates a new one.
    /// </summary>
    public sealed class TdLifecycle
    {
        private readonly UpdateRouter _router;
        private volatile TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private volatile TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TelegramOptions? _options;
        private DatabaseKey? _databaseKey;
        private int _started;
        private int _parametersSent;
        private int _closeSent;

        public TdLifecycle(UpdateRouter router) => _router = router;

        /// <summary>Raised on the TDLib thread for every authorization state (never with null).</summary>
        public event Action<TdApi.AuthorizationState>? StateChanged;

        /// <summary>
        /// Raised on the TDLib thread when TDLib closed the client without the app asking for it (after
        /// LogOut, or when the session was terminated from another device). The handler must drop all
        /// account data and call <see cref="Restart"/>.
        /// </summary>
        public event Action? ClosedUnexpectedly;

        public TdApi.AuthorizationState? State => TgClientHelper.GetAuthorizationState();

        public bool IsReady => State is TdApi.AuthorizationStateReady;

        /// <summary>Starts following authorization states. Call once, after the database key is known.</summary>
        public void Start(TelegramOptions options, DatabaseKey databaseKey)
        {
            if (Interlocked.Exchange(ref _started, 1) == 1)
                return;
            _options = options;
            _databaseKey = databaseKey;
            TgClientHelper.AuthorizationStateUpdated += OnStateUpdated;
            // The first update may have arrived before this subscription.
            OnStateUpdated(TgClientHelper.GetAuthorizationState());
        }

        /// <summary>Completes when TDLib is authorized (at once if it already is).</summary>
        public Task WaitForReadyAsync(TimeSpan timeout, CancellationToken ct = default) =>
            IsReady ? Task.CompletedTask : _ready.Task.WaitAsync(timeout, ct);

        /// <summary>
        /// Sends Close and waits for AuthorizationStateClosed, at most <paramref name="timeout"/>.
        /// Returns false on timeout (the process exits anyway; TDLib then recovers on the next start).
        /// </summary>
        public async Task<bool> CloseAsync(TimeSpan timeout)
        {
            if (State is TdApi.AuthorizationStateClosed || TgClientHelper.TgClient == null)
                return true;

            if (Interlocked.Exchange(ref _closeSent, 1) == 0)
            {
                var sw = Stopwatch.StartNew();
                _ = TgClientHelper.TgClient.SendAsync<TdApi.Ok>(new TdApi.Close()).ContinueWith(
                    t => Debug.WriteLine($"[TdLifecycle] Close failed: {t.Exception?.GetBaseException().Message}"),
                    TaskContinuationOptions.OnlyOnFaulted);
                _ = _closed.Task.ContinueWith(_ => Debug.WriteLine($"[TdLifecycle] Closed after {sw.ElapsedMilliseconds} ms"));
            }

            try
            {
                await _closed.Task.WaitAsync(timeout).ConfigureAwait(false);
                return true;
            }
            catch (TimeoutException)
            {
                Debug.WriteLine($"[TdLifecycle] TDLib did not close within {timeout.TotalSeconds} s");
                return false;
            }
        }

        // TDLib thread. AuthorizationRequestHandler passes null after an error ("repeat last action").
        private void OnStateUpdated(TdApi.AuthorizationState? state)
        {
            if (state == null)
                return;

            switch (state)
            {
                case TdApi.AuthorizationStateWaitTdlibParameters:
                    if (Interlocked.Exchange(ref _parametersSent, 1) == 0)
                        SendParameters();
                    break;
                case TdApi.AuthorizationStateReady:
                    _ready.TrySetResult();
                    break;
                case TdApi.AuthorizationStateClosed:
                    _closed.TrySetResult();
                    break;
            }

            // Logged out or closing: the next WaitForReadyAsync waits for a new login.
            if (state is not TdApi.AuthorizationStateReady && _ready.Task.IsCompleted)
                _ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            StateChanged?.Invoke(state);

            if (state is TdApi.AuthorizationStateClosed && Volatile.Read(ref _closeSent) == 0)
                ClosedUnexpectedly?.Invoke();
        }

        /// <summary>
        /// Creates a new TDLib client after the old one closed (log-out). TDLib then asks for the
        /// parameters again and the login starts from the phone number. Call after the account data was reset.
        /// </summary>
        public void Restart()
        {
            if (Volatile.Read(ref _closeSent) == 1)
                return; // the app is exiting
            _closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Interlocked.Exchange(ref _parametersSent, 0);
            TgClientHelper.TgClient = TgClientHelper.CreateTdClient(_router);
            Debug.WriteLine("[TdLifecycle] New TDLib client created after the previous one closed");
        }

        private void SendParameters()
        {
            var request = new TdApi.SetTdlibParameters
            {
                DatabaseDirectory = AppPaths.DatabaseDirectory,
                FilesDirectory = AppPaths.FilesDirectory,
                DatabaseEncryptionKey = _databaseKey?.Value,
                UseMessageDatabase = true, // also required for TDLib's notification API
                UseChatInfoDatabase = true,
                UseFileDatabase = true,
                UseSecretChats = true,
                ApiId = _options?.ApiId ?? 0,
                ApiHash = _options?.ApiHash ?? string.Empty,
                // The language the user chose in the app; Telegram uses it e.g. for texts it generates itself.
                SystemLanguageCode = WpfGram.Localization.LocalizationService.Instance.Language,
                DeviceModel = "Desktop",
                ApplicationVersion = "1.0",
                EnableStorageOptimizer = true,
            };
            TgClientHelper.TgClient?.Send(request, new AuthorizationRequestHandler());
        }
    }
}
