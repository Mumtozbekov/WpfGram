using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using TdApi = Telegram.Td.Api;

namespace WpfGram.Services.Telegram
{
    /// <summary>
    /// Tracks TDLib files from UpdateFile and downloads them asynchronously.
    /// </summary>
    public sealed class FileStore : IDisposable
    {
        private readonly ITelegramClient _client;
        private readonly ConcurrentDictionary<int, TdApi.File> _files = new();
        private readonly ConcurrentDictionary<int, Task<string>> _downloads = new();
        private readonly ConcurrentDictionary<int, PendingDownload> _pending = new();
        private readonly IDisposable _subscription;

        /// <summary>Raised on the TDLib thread for every UpdateFile (use it for progress bars).</summary>
        public event Action<TdApi.File>? FileUpdated;

        public FileStore(ITelegramClient client, UpdateRouter router)
        {
            _client = client;
            _subscription = router.Subscribe<TdApi.UpdateFile>(u => OnUpdateFile(u.File));
        }

        public void Dispose() => _subscription.Dispose();

        /// <summary>Forgets every file and cancels waiting downloads (after a log-out; file ids are per account).</summary>
        public void Reset()
        {
            foreach (var fileId in _pending.Keys)
            {
                if (_pending.TryRemove(fileId, out var pending))
                    pending.Completion.TrySetCanceled();
            }
            _downloads.Clear();
            _files.Clear();
        }

        /// <summary>
        /// Returns the local path of the file, downloading it first if needed.
        /// Concurrent calls for the same file share one download; cancelling
        /// <paramref name="ct"/> only stops this caller from waiting.
        /// </summary>
        /// <exception cref="WpfGram.Extensions.TdException">TDLib rejected the download.</exception>
        /// <exception cref="InvalidOperationException">The download stopped before completing.</exception>
        public Task<string> DownloadAsync(int fileId, int priority = 1, CancellationToken ct = default)
        {
            if (_files.TryGetValue(fileId, out var known) && IsCompleted(known))
                return Task.FromResult(known.Local.Path);

            var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var task = _downloads.GetOrAdd(fileId, tcs.Task);
            if (task == tcs.Task)
                _ = StartDownloadAsync(fileId, priority, tcs);

            return ct.CanBeCanceled ? task.WaitAsync(ct) : task;
        }

        /// <summary>The latest state TDLib reported for the file (from UpdateFile or a download), if any.</summary>
        public bool TryGet(int fileId, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out TdApi.File? file) =>
            _files.TryGetValue(fileId, out file);

        /// <summary>
        /// Stops downloading the file (CancelDownloadFile). Callers waiting in <see cref="DownloadAsync"/>
        /// get an <see cref="OperationCanceledException"/>.
        /// </summary>
        public async Task CancelDownloadAsync(int fileId)
        {
            if (_pending.TryRemove(fileId, out var pending))
            {
                _downloads.TryRemove(new KeyValuePair<int, Task<string>>(fileId, pending.Completion.Task));
                pending.Completion.TrySetCanceled();
            }
            await _client.SendAsync<TdApi.Ok>(new TdApi.CancelDownloadFile(fileId, false)).ConfigureAwait(false);
        }

        private async Task StartDownloadAsync(int fileId, int priority, TaskCompletionSource<string> tcs)
        {
            var pending = new PendingDownload(tcs);
            _pending[fileId] = pending;
            try
            {
                var file = await _client.SendAsync<TdApi.File>(
                    new TdApi.DownloadFile(fileId, priority, 0, 0, false)).ConfigureAwait(false);
                _files[file.Id] = file;

                if (IsCompleted(file))
                    Complete(fileId, file.Local.Path);
                else if (!file.Local.IsDownloadingActive)
                    Fail(fileId, new InvalidOperationException($"TDLib did not start downloading file {fileId}."));
                else
                    pending.Started = true; // from now on an inactive, incomplete UpdateFile means it stopped
            }
            catch (Exception ex)
            {
                Fail(fileId, ex);
            }
        }

        private void OnUpdateFile(TdApi.File file)
        {
            _files[file.Id] = file;
            FileUpdated?.Invoke(file);

            if (!_pending.TryGetValue(file.Id, out var pending))
                return;

            if (IsCompleted(file))
                Complete(file.Id, file.Local.Path);
            else if (pending.Started && !file.Local.IsDownloadingActive)
                Fail(file.Id, new InvalidOperationException($"Download of file {file.Id} was stopped."));
        }

        private void Complete(int fileId, string path)
        {
            if (_pending.TryRemove(fileId, out var pending))
            {
                _downloads.TryRemove(new KeyValuePair<int, Task<string>>(fileId, pending.Completion.Task));
                pending.Completion.TrySetResult(path);
            }
        }

        private void Fail(int fileId, Exception ex)
        {
            if (_pending.TryRemove(fileId, out var pending))
            {
                _downloads.TryRemove(new KeyValuePair<int, Task<string>>(fileId, pending.Completion.Task));
                pending.Completion.TrySetException(ex);
            }
        }

        private static bool IsCompleted(TdApi.File file) =>
            file.Local.IsDownloadingCompleted && !string.IsNullOrEmpty(file.Local.Path);

        private sealed class PendingDownload
        {
            public PendingDownload(TaskCompletionSource<string> completion) => Completion = completion;

            public TaskCompletionSource<string> Completion { get; }
            public volatile bool Started;
        }
    }
}
