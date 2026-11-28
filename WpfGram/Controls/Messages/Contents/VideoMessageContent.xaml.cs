using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

using Telegram.Td.Api;

using Wpf.Ui.Controls;

using WpfGram.Media;
using WpfGram.Rendering;
using WpfGram.Services.Telegram;
using WpfGram.ViewModels;

using TdFile = Telegram.Td.Api.File;

namespace WpfGram.Controls
{
    /// <summary>
    /// Video-like messages, three modes:
    /// <list type="bullet">
    /// <item>MessageVideo: thumbnail + duration + ▶; a click downloads it and plays it in <see cref="MediaViewerWindow"/>.</item>
    /// <item>MessageAnimation (GIF, really MP4): muted and looping while the bubble is realized; stopped and
    /// released when virtualization unloads it.</item>
    /// <item>MessageVideoNote: a round video; a click plays it here with sound, another click pauses.</item>
    /// </list>
    /// </summary>
    public partial class VideoMessageContent : UserControl
    {
        private enum Mode { Video, Animation, VideoNote }

        private readonly Mode _mode;
        private readonly FileTransfer? _transfer;
        private readonly int _duration;
        private bool _isLoaded;
        private bool _isPlaying;

        public VideoMessageContent()
        {
            InitializeComponent();
        }

        public VideoMessageContent(MessageViewModel message) : this()
        {
            DataContext = message;
            TdFile? file = null;
            Telegram.Td.Api.FormattedText? caption = null;
            Minithumbnail? mini = null;
            Thumbnail? thumbnail = null;

            switch (message.Content)
            {
                case MessageVideo v:
                    _mode = Mode.Video;
                    file = v.Video.VideoValue;
                    caption = v.Caption;
                    mini = v.Video.Minithumbnail;
                    thumbnail = v.Video.Thumbnail;
                    _duration = v.Video.Duration;
                    SetAspect(v.Video.Width, v.Video.Height);
                    break;
                case MessageAnimation a:
                    _mode = Mode.Animation;
                    file = a.Animation.AnimationValue;
                    caption = a.Caption;
                    mini = a.Animation.Minithumbnail;
                    thumbnail = a.Animation.Thumbnail;
                    _duration = a.Animation.Duration;
                    SetAspect(a.Animation.Width, a.Animation.Height);
                    break;
                case MessageVideoNote n:
                    _mode = Mode.VideoNote;
                    file = n.VideoNote.Video;
                    mini = n.VideoNote.Minithumbnail;
                    thumbnail = n.VideoNote.Thumbnail;
                    _duration = n.VideoNote.Duration;
                    MakeRound(220);
                    break;
            }

            FormattedTextView.SetText(CaptionText, caption);
            CaptionText.Visibility = string.IsNullOrEmpty(caption?.Text) ? Visibility.Collapsed : Visibility.Visible;
            Preview.Source = MediaThumbnails.Mini(mini);

            FileStore? files = null;
            try
            {
                files = App.GetRequiredService<FileStore>();
            }
            catch (InvalidOperationException)
            {
                // Designer.
            }

            if (file != null && files != null)
            {
                _transfer = new FileTransfer(file, files);
                _transfer.PropertyChanged += OnTransferChanged; // same lifetime as this control
                LoadThumbnailAsync(thumbnail, files);
            }

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            IsVisibleChanged += OnIsVisibleChanged;
            Refresh();
        }

        private void SetAspect(int width, int height)
        {
            if (width <= 0 || height <= 0)
                return;
            double scale = Math.Min(330.0 / width, 330.0 / height);
            MediaGrid.Width = Math.Max(120, width * Math.Min(scale, 1.5));
            MediaGrid.Height = Math.Max(90, height * Math.Min(scale, 1.5));
        }

        private void MakeRound(double size)
        {
            MediaGrid.Width = MediaGrid.Height = size;
            MediaGrid.Clip = new EllipseGeometry(new System.Windows.Point(size / 2, size / 2), size / 2, size / 2);
            Preview.Stretch = Stretch.UniformToFill;
            Player.Stretch = Stretch.UniformToFill;
        }

        private async void LoadThumbnailAsync(Thumbnail? thumbnail, FileStore files)
        {
            var image = await MediaThumbnails.LoadAsync(thumbnail, files);
            if (image != null)
                Preview.Source = image;
        }

        private void OnTransferChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

        private void Refresh()
        {
            bool downloading = _transfer?.IsDownloading == true;
            Ring.Visibility = downloading ? Visibility.Visible : Visibility.Collapsed;
            if (downloading)
            {
                Ring.Progress = (_transfer!.Progress) * 100;
                OverlayIcon.Symbol = SymbolRegular.Dismiss24;
            }
            else
            {
                OverlayIcon.Symbol = _isPlaying ? SymbolRegular.Pause24 : SymbolRegular.Play24;
            }

            // A playing GIF or video note shows no button; a paused video note shows ▶.
            Overlay.Visibility = downloading || !_isPlaying ? Visibility.Visible : Visibility.Collapsed;
            if (_mode == Mode.Animation && !downloading)
                Overlay.Visibility = Visibility.Collapsed;

            string time = _mode == Mode.Animation ? WpfGram.Localization.L.Tr("Kind_Gif") : MediaFiles.FormatDuration(_duration);
            BadgeText.Text = downloading ? $"{time} · {_transfer!.SizeText}" : time;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _isLoaded = true;
            _transfer?.Attach();
            Refresh();
            if (_mode == Mode.Animation)
                StartAnimationAsync();
        }

        // Virtualization unloads bubbles that scrolled away: stop and release the decoder.
        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            _isLoaded = false;
            _transfer?.Detach();
            ReleasePlayer();
        }

        private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (_mode != Mode.Animation || Player.Source == null)
                return;
            if (IsVisible)
                Player.Play();
            else
                Player.Pause();
        }

        private async void StartAnimationAsync()
        {
            if (_transfer == null)
                return;
            string? path = await _transfer.DownloadAsync(priority: 4);
            if (path == null || !_isLoaded || _mode != Mode.Animation)
                return;
            StartPlayer(path, muted: true);
        }

        private void StartPlayer(string path, bool muted)
        {
            try
            {
                Player.IsMuted = muted;
                Player.Source = new Uri(path);
                Player.Visibility = Visibility.Visible;
                Player.Play();
                _isPlaying = true;
            }
            catch (Exception ex) when (ex is UriFormatException || ex is InvalidOperationException)
            {
                Debug.WriteLine($"[VideoMessageContent] {ex.Message}");
                ReleasePlayer();
            }
            Refresh();
        }

        private void ReleasePlayer()
        {
            if (Player.Source != null)
            {
                Player.Stop();
                Player.Close();
                Player.Source = null;
            }
            Player.Visibility = Visibility.Collapsed;
            _isPlaying = false;
            Refresh();
        }

        private void Player_MediaOpened(object sender, RoutedEventArgs e) => Preview.Visibility = Visibility.Hidden;

        private void Player_MediaEnded(object sender, RoutedEventArgs e)
        {
            if (_mode == Mode.Animation)
            {
                Player.Position = TimeSpan.Zero; // loop
                Player.Play();
            }
            else
            {
                ReleasePlayer();
                Preview.Visibility = Visibility.Visible;
            }
        }

        private void Player_MediaFailed(object? sender, ExceptionRoutedEventArgs e)
        {
            Debug.WriteLine($"[VideoMessageContent] Cannot play: {e.ErrorException?.Message}");
            ReleasePlayer();
            Preview.Visibility = Visibility.Visible;
        }

        private async void Media_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_transfer == null)
                return;
            e.Handled = true;

            if (_transfer.IsDownloading)
            {
                await _transfer.CancelAsync();
                return;
            }

            if (_mode == Mode.VideoNote)
            {
                if (Player.Source != null)
                {
                    if (_isPlaying)
                        Player.Pause();
                    else
                        Player.Play();
                    _isPlaying = !_isPlaying;
                    Refresh();
                    return;
                }
                string? notePath = await _transfer.DownloadAsync(priority: 32);
                if (notePath != null && _isLoaded)
                    StartPlayer(notePath, muted: false);
                return;
            }

            // Video, or a GIF opened large: in the media viewer, with sound and controls.
            string? path = await _transfer.DownloadAsync(priority: 32);
            if (path != null)
                MediaViewerWindow.ShowVideo(path, muted: _mode == Mode.Animation, loop: _mode == Mode.Animation);
        }
    }
}
