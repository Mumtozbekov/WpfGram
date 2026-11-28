using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

using Telegram.Td.Api;

using Wpf.Ui.Controls;

using WpfGram.Media;
using WpfGram.ViewModels;

namespace WpfGram.Controls
{
    /// <summary>
    /// A voice note: play/pause, waveform with progress (click to seek), time and speed. Playback is done
    /// by the shared <see cref="AudioPlayerService"/>; this control only reflects it for its own message.
    /// </summary>
    public partial class VoiceNoteMessageContent : UserControl
    {
        private readonly MessageViewModel? _message;
        private readonly VoiceNote? _voice;
        private readonly AudioPlayerService? _player;

        public VoiceNoteMessageContent()
        {
            InitializeComponent();
        }

        public VoiceNoteMessageContent(MessageViewModel message) : this()
        {
            _message = message;
            DataContext = message;
            _voice = (message.Content as MessageVoiceNote)?.VoiceNote;
            Wave.Values = Waveform.Unpack(_voice?.Waveform);
            Wave.SeekRequested += OnSeekRequested;

            try
            {
                _player = App.GetRequiredService<AudioPlayerService>();
                // Weak: the player is a singleton, bubbles come and go with virtualization.
                PropertyChangedEventManager.AddHandler(_player, OnPlayerChanged, string.Empty);
            }
            catch (InvalidOperationException)
            {
                // Designer.
            }
            Refresh();
        }

        private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

        private bool IsCurrent => _player != null && _message != null && _player.IsCurrent(_message.Message.ChatId, _message.Message.Id);

        private void Refresh()
        {
            double duration = _voice?.Duration ?? 0;
            bool current = IsCurrent;
            bool playing = current && _player!.IsPlaying;

            PlayIcon.Symbol = playing ? SymbolRegular.Pause24 : SymbolRegular.Play24;
            PlayButton.ToolTip = playing ? WpfGram.Localization.L.Tr("Voice_Pause") : WpfGram.Localization.L.Tr("Voice_Play");
            SpeedButton.Visibility = current ? Visibility.Visible : Visibility.Collapsed;

            if (current)
            {
                double total = _player!.Duration > 0 ? _player.Duration : duration;
                Wave.Progress = total > 0 ? _player.Position / total : 0;
                TimeText.Text = $"{MediaFiles.FormatDuration(_player.Position)} / {MediaFiles.FormatDuration(total)}";
                SpeedText.Text = _player.Speed.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "x";
            }
            else
            {
                Wave.Progress = 0;
                TimeText.Text = MediaFiles.FormatDuration(duration);
            }
        }

        private async void PlayButton_Click(object sender, RoutedEventArgs e)
        {
            if (_message == null || _player == null)
                return;
            if (IsCurrent)
            {
                _player.TogglePause();
                return;
            }

            DownloadRing.Visibility = Visibility.Visible;
            try
            {
                await App.GetRequiredService<MainViewModel>().PlayVoiceAsync(_message);
            }
            finally
            {
                DownloadRing.Visibility = Visibility.Collapsed;
            }
        }

        private async void OnSeekRequested(double fraction)
        {
            if (_message == null || _player == null)
                return;
            if (IsCurrent)
                _player.Seek(fraction);
            else
                await App.GetRequiredService<MainViewModel>().PlayVoiceAsync(_message, fraction);
        }

        private void SpeedButton_Click(object sender, RoutedEventArgs e) => _player?.CycleSpeed();
    }
}
