using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

using Td = Telegram.Td;
using TdApi = Telegram.Td.Api;

namespace WpfGram
{
    /// <summary>
    /// Логика взаимодействия для MediaViewerWindow.xaml
    /// </summary>
    public partial class MediaViewerWindow : Window
    {


        public ObservableCollection<TdApi.File> Photos
        {
            get { return (ObservableCollection<TdApi.File>)GetValue(PhotosProperty); }
            set { SetValue(PhotosProperty, value); }
        }

        // Using a DependencyProperty as the backing store for MyProperty.  This enables animation, styling, binding, etc...
        public static readonly DependencyProperty PhotosProperty =
            DependencyProperty.Register("Photos", typeof(ObservableCollection<TdApi.File>), typeof(MediaViewerWindow), new PropertyMetadata(null));


        public MediaViewerWindow()
        {
            InitializeComponent();
            Photos = new();
        }
        public MediaViewerWindow(TdApi.File photo) : this()
        {
            Photos.Add(photo);
        }

        private void CenteredListbox_Loaded(object sender, RoutedEventArgs e)
        {

        }

        private void CenteredListbox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {

        }

        private void btnClose_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void btnPrev_Click(object sender, RoutedEventArgs e)
        {
            if (imageList.SelectedIndex > 0)
                imageList.SelectedIndex--;
        }

        private void btnNext_Click(object sender, RoutedEventArgs e)
        {
            if (imageList.SelectedIndex < imageList.Items.Count - 1)
                imageList.SelectedIndex++;
        }

        #region Video mode

        private readonly System.Windows.Threading.DispatcherTimer _videoTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
        private bool _videoPlaying;
        private bool _videoLoop;
        private bool _seeking;
        private bool _fullScreen;

        /// <summary>
        /// Plays a downloaded video (or GIF) in this window: play/pause, seek, volume, full screen.
        /// The window is opaque in this mode: video in a transparent (layered) window is rendered in software.
        /// </summary>
        public static void ShowVideo(string path, bool muted = false, bool loop = false)
        {
            var window = new MediaViewerWindow(isVideo: true);
            window.StartVideo(path, muted, loop);
            window.Show();
            window.Activate();
        }

        private MediaViewerWindow(bool isVideo) : this()
        {
            AllowsTransparency = false; // can only be changed before the window is shown
            SetResourceReference(BackgroundProperty, "WgMediaBlack");
            VideoPanel.Visibility = Visibility.Visible;
            imageList.Visibility = Visibility.Collapsed;
            btnPrev.Visibility = btnNext.Visibility = btnClose.Visibility = Visibility.Collapsed;

            _videoTimer.Tick += (_, _) => UpdateVideoTime();
            PreviewKeyDown += VideoWindow_PreviewKeyDown;
            Closed += (_, _) =>
            {
                _videoTimer.Stop();
                VideoPlayer.Stop();
                VideoPlayer.Close();
            };
        }

        private void StartVideo(string path, bool muted, bool loop)
        {
            _videoLoop = loop;
            VideoPlayer.Volume = VolumeSlider.Value;
            VideoPlayer.IsMuted = muted;
            UpdateMuteIcon();
            VideoPlayer.Source = new Uri(path);
            VideoPlayer.Play();
            _videoPlaying = true;
            _videoTimer.Start();
            UpdatePlayPauseIcon();
        }

        private void VideoPlayer_MediaOpened(object sender, RoutedEventArgs e) => UpdateVideoTime();

        private void VideoPlayer_MediaEnded(object sender, RoutedEventArgs e)
        {
            VideoPlayer.Position = TimeSpan.Zero;
            if (_videoLoop)
                return;
            VideoPlayer.Pause();
            _videoPlaying = false;
            UpdatePlayPauseIcon();
            UpdateVideoTime();
        }

        private void VideoPlayer_MediaFailed(object? sender, ExceptionRoutedEventArgs e)
        {
            MessageBox.Show(this, WpfGram.Localization.L.Format("Viewer_PlayFailed", e.ErrorException?.Message), "WpfGram", MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
        }

        private void VideoPlayer_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => TogglePlay();

        private void TogglePlay()
        {
            if (_videoPlaying)
                VideoPlayer.Pause();
            else
                VideoPlayer.Play();
            _videoPlaying = !_videoPlaying;
            UpdatePlayPauseIcon();
        }

        private void UpdatePlayPauseIcon() =>
            PlayPauseIcon.Symbol = _videoPlaying ? Wpf.Ui.Controls.SymbolRegular.Pause24 : Wpf.Ui.Controls.SymbolRegular.Play24;

        private void UpdateMuteIcon() =>
            MuteIcon.Symbol = VideoPlayer.IsMuted || VideoPlayer.Volume == 0 ? Wpf.Ui.Controls.SymbolRegular.SpeakerMute24 : Wpf.Ui.Controls.SymbolRegular.Speaker224;

        private void UpdateVideoTime()
        {
            if (!VideoPlayer.NaturalDuration.HasTimeSpan)
                return;
            double total = VideoPlayer.NaturalDuration.TimeSpan.TotalSeconds;
            double position = VideoPlayer.Position.TotalSeconds;
            if (!_seeking && total > 0)
                SeekSlider.Value = position / total;
            VideoTime.Text = $"{Media.MediaFiles.FormatDuration(position)} / {Media.MediaFiles.FormatDuration(total)}";
        }

        private void SeekSlider_DragStarted(object sender, System.Windows.Controls.Primitives.DragStartedEventArgs e) => _seeking = true;

        private void SeekSlider_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
        {
            _seeking = false;
            SeekTo(SeekSlider.Value);
        }

        // A click on the track (IsMoveToPointEnabled) without dragging.
        private void SeekSlider_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!_seeking)
                Dispatcher.InvokeAsync(() => SeekTo(SeekSlider.Value));
        }

        private void SeekTo(double fraction)
        {
            if (VideoPlayer.NaturalDuration.HasTimeSpan)
                VideoPlayer.Position = TimeSpan.FromSeconds(fraction * VideoPlayer.NaturalDuration.TimeSpan.TotalSeconds);
            UpdateVideoTime();
        }

        private void btnPlayPause_Click(object sender, RoutedEventArgs e) => TogglePlay();

        private void btnMute_Click(object sender, RoutedEventArgs e)
        {
            VideoPlayer.IsMuted = !VideoPlayer.IsMuted;
            UpdateMuteIcon();
        }

        private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (VideoPlayer == null)
                return; // raised during InitializeComponent
            VideoPlayer.Volume = e.NewValue;
            if (e.NewValue > 0)
                VideoPlayer.IsMuted = false;
            UpdateMuteIcon();
        }

        private void btnFullScreen_Click(object sender, RoutedEventArgs e) => ToggleFullScreen();

        // Maximized without a border fills the work area; full screen also covers the taskbar (Topmost).
        private void ToggleFullScreen()
        {
            _fullScreen = !_fullScreen;
            if (_fullScreen)
            {
                WindowState = WindowState.Normal; // re-maximize so the window covers the taskbar
                Topmost = true;
                WindowState = WindowState.Maximized;
            }
            else
            {
                Topmost = false;
            }
            btnVideoClose.Visibility = _fullScreen ? Visibility.Collapsed : Visibility.Visible;
            FullScreenIcon.Symbol = _fullScreen ? Wpf.Ui.Controls.SymbolRegular.FullScreenMinimize24 : Wpf.Ui.Controls.SymbolRegular.FullScreenMaximize24;
        }

        // Space = play/pause, F = full screen, Esc = leave full screen / close, arrows = ±5 s.
        private void VideoWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Space:
                    TogglePlay();
                    break;
                case Key.F:
                    ToggleFullScreen();
                    break;
                case Key.Escape:
                    if (_fullScreen)
                        ToggleFullScreen();
                    else
                        Close();
                    break;
                case Key.Left:
                    VideoPlayer.Position -= TimeSpan.FromSeconds(5);
                    break;
                case Key.Right:
                    VideoPlayer.Position += TimeSpan.FromSeconds(5);
                    break;
                default:
                    return;
            }
            e.Handled = true;
        }

        #endregion
    }
}
