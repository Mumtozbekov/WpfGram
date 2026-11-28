using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace WpfGram.Media
{
    public enum MediaKind
    {
        /// <summary>Anything sent as a file (document).</summary>
        Document,
        Photo,
        Video,
    }

    /// <summary>One message (or album) to send: one item, or 2..10 photos/videos as an album.</summary>
    public sealed record SendBatch(IReadOnlyList<SendItem> Items, bool AsAlbum);

    public sealed record SendItem(string Path, MediaKind Kind);

    /// <summary>Formatting and send planning for media. Pure (no WPF or TDLib types), unit tested.</summary>
    public static class MediaFiles
    {
        /// <summary>Telegram's album limit.</summary>
        public const int MaxAlbumSize = 10;

        // Photos Telegram accepts as photos; GIFs go as files (TDLib turns them into animations).
        private static readonly HashSet<string> PhotoExtensions = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp", ".bmp" };
        private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".mov", ".m4v", ".webm", ".mkv", ".avi" };

        public static MediaKind KindOf(string path)
        {
            string ext = Path.GetExtension(path ?? string.Empty);
            if (PhotoExtensions.Contains(ext))
                return MediaKind.Photo;
            if (VideoExtensions.Contains(ext))
                return MediaKind.Video;
            return MediaKind.Document;
        }

        /// <summary>
        /// Splits the files into messages. With <paramref name="asMedia"/>, photos and videos are sent as
        /// such and grouped into albums of up to 10 (in the given order); other files and everything when
        /// sent "as files" go one message each.
        /// </summary>
        public static IReadOnlyList<SendBatch> PlanSend(IEnumerable<string> paths, bool asMedia)
        {
            var batches = new List<SendBatch>();
            var media = new List<SendItem>();

            void FlushMedia()
            {
                for (int i = 0; i < media.Count; i += MaxAlbumSize)
                {
                    var chunk = media.Skip(i).Take(MaxAlbumSize).ToList();
                    batches.Add(new SendBatch(chunk, chunk.Count > 1));
                }
                media.Clear();
            }

            foreach (string path in paths ?? Enumerable.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(path))
                    continue;
                var kind = asMedia ? KindOf(path) : MediaKind.Document;
                if (kind == MediaKind.Document)
                    batches.Add(new SendBatch(new[] { new SendItem(path, MediaKind.Document) }, false));
                else
                    media.Add(new SendItem(path, kind));
            }
            FlushMedia();
            return batches;
        }

        /// <summary>"0:07", "12:30", "1:02:03".</summary>
        public static string FormatDuration(double seconds)
        {
            if (double.IsNaN(seconds) || seconds < 0)
                seconds = 0;
            var t = TimeSpan.FromSeconds(Math.Floor(seconds));
            return t.TotalHours >= 1
                ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
                : $"{t.Minutes}:{t.Seconds:00}";
        }

        /// <summary>"512 B", "1.5 KB", "23.4 MB", "1.2 GB".</summary>
        public static string FormatSize(long bytes)
        {
            if (bytes < 0)
                bytes = 0;
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            double value = bytes;
            int unit = 0;
            while (value >= 1024 && unit < units.Length - 1)
            {
                value /= 1024;
                unit++;
            }
            return unit == 0
                ? $"{bytes} B"
                : value.ToString(value >= 100 ? "0" : "0.#", CultureInfo.InvariantCulture) + " " + units[unit];
        }

        /// <summary>"1.2 MB / 5 MB" while downloading.</summary>
        public static string FormatProgress(long done, long total) =>
            total > 0 ? $"{FormatSize(Math.Min(done, total))} / {FormatSize(total)}" : FormatSize(done);

        /// <summary>
        /// After a voice note ends: the next one to play, i.e. the nearest newer voice note in a list
        /// ordered newest first. Returns -1 if there is none (or the current one is not in the list).
        /// </summary>
        public static int NextNewerIndex<T>(IReadOnlyList<T> newestFirst, Func<T, long> idOf, Func<T, bool> isVoice, long currentId)
        {
            int current = -1;
            for (int i = 0; i < newestFirst.Count; i++)
            {
                if (idOf(newestFirst[i]) == currentId)
                {
                    current = i;
                    break;
                }
            }
            for (int i = current - 1; i >= 0; i--)
            {
                if (isVoice(newestFirst[i]))
                    return i;
            }
            return -1;
        }
    }
}
