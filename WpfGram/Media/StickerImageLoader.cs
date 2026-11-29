using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

using WpfGram.Services.Telegram;

using TdApi = Telegram.Td.Api;

namespace WpfGram.Media
{
    /// <summary>
    /// Still pictures of stickers for grids (panel, suggestions, set icons): downloaded with the lowest
    /// priority, decoded off the UI thread at <see cref="DecodeWidth"/> px (not the 512 px original) and kept
    /// in an LRU of <see cref="Capacity"/> images (~20 MB), so scrolling through many sets does not keep every
    /// image in memory. UI thread only.
    /// </summary>
    public sealed class StickerImageLoader
    {
        /// <summary>Cells are 64 px: 128 px stays sharp at 200 % scaling.</summary>
        public const int DecodeWidth = 128;
        public const int Capacity = 300;

        private readonly FileStore _files;
        private readonly LruCache<int, BitmapSource> _cache = new(Capacity);
        private readonly Dictionary<int, Task<BitmapSource?>> _inFlight = new();

        public StickerImageLoader(FileStore files)
        {
            _files = files;
        }

        public bool TryGet(int fileId, out BitmapSource? image) => _cache.TryGet(fileId, out image);

        /// <summary>The decoded image of <paramref name="file"/>; null if it cannot be downloaded or decoded.</summary>
        public Task<BitmapSource?> LoadAsync(TdApi.File file)
        {
            if (_cache.TryGet(file.Id, out var cached))
                return Task.FromResult<BitmapSource?>(cached);
            if (_inFlight.TryGetValue(file.Id, out var running))
                return running;

            var task = LoadCoreAsync(file);
            _inFlight[file.Id] = task;
            return task;
        }

        private async Task<BitmapSource?> LoadCoreAsync(TdApi.File file)
        {
            try
            {
                string path = file.Local?.IsDownloadingCompleted == true && File.Exists(file.Local.Path)
                    ? file.Local.Path
                    : await _files.DownloadAsync(file.Id, priority: 1);
                var image = await Task.Run(() => Decode(path));
                if (image != null)
                    _cache.Set(file.Id, image);
                return image;
            }
            catch (Exception ex) when (ex is Extensions.TdException || ex is TimeoutException || ex is InvalidOperationException || ex is OperationCanceledException)
            {
                Debug.WriteLine($"[StickerImageLoader] file {file.Id}: {ex.Message}");
                return null;
            }
            finally
            {
                _inFlight.Remove(file.Id);
            }
        }

        /// <summary>Decodes WEBP/PNG/JPEG through WIC, scaled down while decoding. Any thread.</summary>
        public static BitmapSource? Decode(string path, int width = DecodeWidth)
        {
            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.UriSource = new Uri(path, UriKind.Absolute);
                image.DecodePixelWidth = width;
                image.CacheOption = BitmapCacheOption.OnLoad; // read now, do not keep the file open
                image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch (Exception ex) when (ex is IOException || ex is NotSupportedException || ex is UriFormatException
                                       || ex is ArgumentException || ex is InvalidOperationException
                                       || ex is System.Runtime.InteropServices.COMException)
            {
                Debug.WriteLine($"[StickerImageLoader] {path}: {ex.Message}");
                return null;
            }
        }

        /// <summary>After a log-out: file ids belong to the account.</summary>
        public void Clear()
        {
            _cache.Clear();
            _inFlight.Clear();
        }
    }
}
