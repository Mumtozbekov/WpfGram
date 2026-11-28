using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;

using CommunityToolkit.Mvvm.ComponentModel;

using WpfGram.Services;
using WpfGram.Services.Telegram;

using TdApi = Telegram.Td.Api;

namespace WpfGram.Media
{
    /// <summary>
    /// Download state of one TDLib file for a message control: progress from UpdateFile, download and
    /// cancel. Call <see cref="Attach"/> when the control is loaded and <see cref="Detach"/> when it is
    /// unloaded, so virtualized controls do not keep listening.
    /// </summary>
    public sealed partial class FileTransfer : ObservableObject
    {
        private readonly FileStore _store;
        private bool _attached;

        public FileTransfer(TdApi.File file, FileStore store)
        {
            _store = store;
            FileId = file.Id;
            Apply(store.TryGet(file.Id, out var latest) ? latest : file);
        }

        public int FileId { get; }

        [ObservableProperty]
        private bool _isDownloading;

        [ObservableProperty]
        private bool _isCompleted;

        /// <summary>0..1 while downloading.</summary>
        [ObservableProperty]
        private double _progress;

        [ObservableProperty]
        private string? _localPath;

        /// <summary>"5 MB", or "1.2 MB / 5 MB" while downloading.</summary>
        [ObservableProperty]
        private string _sizeText = string.Empty;

        public void Attach()
        {
            if (_attached)
                return;
            _attached = true;
            _store.FileUpdated += OnFileUpdated;
            if (_store.TryGet(FileId, out var latest))
                Apply(latest);
        }

        public void Detach()
        {
            if (!_attached)
                return;
            _attached = false;
            _store.FileUpdated -= OnFileUpdated;
        }

        // TDLib thread.
        private void OnFileUpdated(TdApi.File file)
        {
            if (file.Id == FileId)
                Application.Current?.Dispatcher.InvokeAsync(() => Apply(file));
        }

        private void Apply(TdApi.File file)
        {
            long total = file.Size > 0 ? file.Size : file.ExpectedSize;
            IsCompleted = file.Local.IsDownloadingCompleted && !string.IsNullOrEmpty(file.Local.Path) && File.Exists(file.Local.Path);
            LocalPath = IsCompleted ? file.Local.Path : null;
            IsDownloading = !IsCompleted && file.Local.IsDownloadingActive;
            Progress = total > 0 ? Math.Clamp((double)file.Local.DownloadedSize / total, 0, 1) : 0;
            SizeText = IsDownloading ? MediaFiles.FormatProgress(file.Local.DownloadedSize, total) : MediaFiles.FormatSize(total);
        }

        /// <summary>Downloads the file (or returns it if it is already there). Null if it failed or was cancelled.</summary>
        public async Task<string?> DownloadAsync(int priority = 16)
        {
            if (IsCompleted && LocalPath != null)
                return LocalPath;
            IsDownloading = true;
            try
            {
                string path = await _store.DownloadAsync(FileId, priority);
                if (_store.TryGet(FileId, out var latest))
                    Apply(latest);
                LocalPath = path;
                IsCompleted = true;
                IsDownloading = false;
                return path;
            }
            catch (OperationCanceledException)
            {
                IsDownloading = false;
                return null;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[FileTransfer] Download {FileId} failed: {ex.Message}");
                IsDownloading = false;
                return null;
            }
        }

        public async Task CancelAsync()
        {
            try
            {
                await _store.CancelDownloadAsync(FileId);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[FileTransfer] Cancel {FileId}: {ex.Message}");
            }
            IsDownloading = false;
        }
    }

    /// <summary>Opens received files with the shell, warning first about files that can run code.</summary>
    public static class FileOpener
    {
        /// <summary>
        /// Opens <paramref name="path"/> with its associated program (UseShellExecute). For executable and
        /// script types the user must confirm first. <paramref name="displayName"/> is what the user saw.
        /// </summary>
        public static async Task OpenAsync(string path, string displayName)
        {
            if (!File.Exists(path))
            {
                MessageBox.Show(WpfGram.Localization.L.Tr("File_NotFound"), "WpfGram", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // Check both the real file on disk and the name shown in the chat.
            if (FileSafety.IsDangerous(path) || FileSafety.IsDangerous(displayName))
            {
                var dialogs = App.GetRequiredService<MessageDialogs>();
                if (!await dialogs.ConfirmOpenDangerousAsync(FileSafety.SanitizeFileName(displayName)))
                    return;
            }

            try
            {
                // No arguments, no verbs: just the file, opened the way Explorer would open it.
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException)
            {
                MessageBox.Show(WpfGram.Localization.L.Format("File_OpenFailed", ex.Message), "WpfGram", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>Opens Explorer with the file selected.</summary>
        public static void ShowInFolder(string path)
        {
            if (!File.Exists(path))
                return;
            try
            {
                // Explorer's own syntax; the path is TDLib's (no quotes possible in Windows paths).
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{Path.GetFullPath(path)}\"") { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException)
            {
                Debug.WriteLine($"[FileOpener] ShowInFolder: {ex.Message}");
            }
        }
    }
}
