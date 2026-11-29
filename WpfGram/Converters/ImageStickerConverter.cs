using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using System.Windows.Media;

using Telegram.Td.Api;

using WpfGram.Helpers;
using WpfGram.Services.Telegram;

namespace WpfGram.Converters
{
    internal class ImageStickerConverter : MarkupExtension, IValueConverter
    {
        public  object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            // WEBM (video) stickers: WPF cannot play VP9, so their still thumbnail is shown for now.
            if (value is MessageSticker { Sticker.Format: StickerFormatWebm } video)
            {
                var still = StickerService.StillFile(video.Sticker);
                if (still == null)
                    return string.Empty;
                // The notifier shows nothing for a null result.
                var task = Task.Run<BitmapSource>(async () =>
                {
                    try
                    {
                        string path = still.Local?.IsDownloadingCompleted == true && System.IO.File.Exists(still.Local.Path)
                            ? still.Local.Path
                            : await App.GetRequiredService<FileStore>().DownloadAsync(still.Id);
                        return WpfGram.Media.StickerImageLoader.Decode(path, 320)!;
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"[ImageStickerConverter] WEBM thumbnail failed: {ex.Message}");
                        return null!;
                    }
                });
                return new TaskCompletionNotifier<BitmapSource>(task);
            }
            if (value is MessageSticker msg)
            {
                try
                {


                    if (!string.IsNullOrEmpty(msg.Sticker.StickerValue.Local.Path) && System.IO.File.Exists(msg.Sticker.StickerValue.Local.Path))
                    {
                        var task = Task.Run(async () =>
                        {
                            var img = LoadWebP(msg.Sticker.StickerValue.Local.Path);
                            return img;
                        });
                        return new TaskCompletionNotifier<BitmapSource>(task);
                     

                    }
                    else
                    {
                        var task = Task.Run(async () =>
                        {

                            try
                            {
                                var stickerPath = await App.GetRequiredService<FileStore>().DownloadAsync(msg.Sticker.StickerValue.Id);
                                if (string.IsNullOrEmpty(stickerPath))
                                    return null;

                                return LoadWebP(stickerPath);
                            }
                            catch (Exception ex)
                            {
                                Debug.WriteLine($"[ImageStickerConverter] Sticker download failed: {ex}");
                                return null;
                            }
                        });
                        return new TaskCompletionNotifier<BitmapSource>(task);
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[ImageStickerConverter] Convert failed: {ex}");
                }

            }
            return string.Empty;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }

        public override object ProvideValue(IServiceProvider serviceProvider)
        {
            return this;
        }

        BitmapSource LoadWebP(string path)
        {
            var decoder = BitmapDecoder.Create(new Uri(path, UriKind.Relative), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None);
            var converted = new FormatConvertedBitmap(decoder.Frames[0], PixelFormats.Bgra32, null, 0);
            converted.Freeze();
            return converted;
        }
    }
}
