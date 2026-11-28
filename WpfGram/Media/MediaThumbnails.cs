using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

using WpfGram.Services.Telegram;
using WpfGram.Utils;

using TdApi = Telegram.Td.Api;

namespace WpfGram.Media
{
    /// <summary>Preview images for videos, GIFs and video notes.</summary>
    public static class MediaThumbnails
    {
        /// <summary>The tiny inline JPEG TDLib sends with the message (blurry), or null.</summary>
        public static ImageSource? Mini(TdApi.Minithumbnail? mini)
        {
            if (mini?.Data == null || mini.Data.Length == 0)
                return null;
            try
            {
                return mini.Data.ToImage();
            }
            catch (Exception ex) when (ex is NotSupportedException || ex is IOException)
            {
                return null;
            }
        }

        /// <summary>
        /// The real thumbnail, downloaded if needed. Only JPEG/PNG (WPF cannot decode WebP or MPEG4
        /// thumbnails without extra codecs); null otherwise or on failure.
        /// </summary>
        public static async Task<ImageSource?> LoadAsync(TdApi.Thumbnail? thumbnail, FileStore files)
        {
            if (thumbnail?.File == null || thumbnail.Format is not (TdApi.ThumbnailFormatJpeg or TdApi.ThumbnailFormatPng))
                return null;
            try
            {
                string path = await files.DownloadAsync(thumbnail.File.Id, 8);
                return Load(path, 0);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[MediaThumbnails] {ex.Message}");
                return null;
            }
        }

        /// <summary>Loads an image file without keeping it open.</summary>
        public static ImageSource? Load(string path, int decodeWidth)
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(path);
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                if (decodeWidth > 0)
                    bitmap.DecodePixelWidth = decodeWidth;
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
            catch (Exception ex) when (ex is NotSupportedException || ex is IOException || ex is UriFormatException || ex is FileFormatException)
            {
                return null;
            }
        }
    }
}
