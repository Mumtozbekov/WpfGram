using System;
using System.Diagnostics;
using System.Windows.Threading;

using CommunityToolkit.Mvvm.ComponentModel;

using NAudio.Wave;

namespace WpfGram.Media
{
    /// <summary>
    /// Plays voice notes (Ogg Opus), one at a time: starting another stops the current one. Singleton,
    /// used from the UI thread only. Controls follow it through PropertyChanged and show their own
    /// state when <see cref="IsCurrent"/> is true for their message.
    /// </summary>
    public sealed partial class AudioPlayerService : ObservableObject, IDisposable
    {
        private static readonly double[] Speeds = { 1, 1.5, 2 };

        private WaveOutEvent? _output;
        private OggOpusSampleProvider? _source;
        private SpeedSampleProvider? _speedProvider;
        private readonly DispatcherTimer _timer;
        // Set when we stop on purpose, so PlaybackStopped is not taken for "finished".
        private bool _stopping;

        [ObservableProperty]
        private long _chatId;

        [ObservableProperty]
        private long _messageId;

        [ObservableProperty]
        private bool _isPlaying;

        /// <summary>Seconds played (approximate: the output buffers a little ahead).</summary>
        [ObservableProperty]
        private double _position;

        /// <summary>Seconds; from the file, or the message's duration when the file does not say.</summary>
        [ObservableProperty]
        private double _duration;

        [ObservableProperty]
        private double _speed = 1;

        /// <summary>(chatId, messageId) A voice note played to its end (not stopped or replaced).</summary>
        public event Action<long, long>? PlaybackCompleted;

        /// <summary>(message) Playing could not start, e.g. no audio output device.</summary>
        public event Action<string>? PlaybackFailed;

        public AudioPlayerService()
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            _timer.Tick += (_, _) => UpdatePosition();
        }

        public bool IsCurrent(long chatId, long messageId) => ChatId == chatId && MessageId == messageId && _output != null;

        /// <summary>Plays the file from the start (or <paramref name="startFraction"/>), stopping anything else.</summary>
        public void Play(long chatId, long messageId, string path, double durationHint, double startFraction = 0)
        {
            StopInternal();
            try
            {
                _source = new OggOpusSampleProvider(path);
                _speedProvider = new SpeedSampleProvider(_source) { Speed = Speed };
                _output = new WaveOutEvent { DesiredLatency = 200 };
                _output.PlaybackStopped += OnPlaybackStopped;
                _output.Init(_speedProvider);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AudioPlayerService] Cannot play {path}: {ex}");
                StopInternal();
                PlaybackFailed?.Invoke(ex is NAudio.MmException
                    ? WpfGram.Localization.L.Tr("Audio_NoDevice")
                    : WpfGram.Localization.L.Format("Audio_PlayFailed", ex.Message));
                return;
            }

            ChatId = chatId;
            MessageId = messageId;
            double fileSeconds = _source.TotalTime.TotalSeconds;
            Duration = fileSeconds > 0 ? fileSeconds : Math.Max(durationHint, 0);
            Position = 0;
            if (startFraction > 0 && Duration > 0)
                Seek(startFraction);

            _output.Play();
            IsPlaying = true;
            _timer.Start();
        }

        public void TogglePause()
        {
            if (_output == null)
                return;
            if (IsPlaying)
            {
                _output.Pause();
                IsPlaying = false;
                _timer.Stop();
            }
            else
            {
                _output.Play();
                IsPlaying = true;
                _timer.Start();
            }
        }

        /// <summary>Jumps to a fraction (0..1) of the current voice note.</summary>
        public void Seek(double fraction)
        {
            if (_source == null || _speedProvider == null || Duration <= 0)
                return;
            var position = TimeSpan.FromSeconds(Math.Clamp(fraction, 0, 1) * Duration);
            _source.Seek(position);
            _speedProvider.Reset();
            Position = position.TotalSeconds;
        }

        /// <summary>1x → 1.5x → 2x → 1x. Applies to what is playing and to the next voice notes.</summary>
        public void CycleSpeed()
        {
            int i = Array.IndexOf(Speeds, Speed);
            Speed = Speeds[(i + 1) % Speeds.Length];
            if (_speedProvider != null)
                _speedProvider.Speed = Speed;
        }

        public void Stop()
        {
            StopInternal();
            ChatId = 0;
            MessageId = 0;
        }

        private void UpdatePosition()
        {
            if (_source != null)
                Position = Math.Min(_source.Position.TotalSeconds, Duration > 0 ? Duration : double.MaxValue);
        }

        // WaveOutEvent raises this on the thread that created it (the UI thread, via its SynchronizationContext).
        private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
        {
            if (!ReferenceEquals(sender, _output) || _stopping)
                return;

            long chatId = ChatId, messageId = MessageId;
            StopInternal();
            Position = 0;
            if (e.Exception != null)
                Debug.WriteLine($"[AudioPlayerService] Playback error: {e.Exception}");
            else
                PlaybackCompleted?.Invoke(chatId, messageId);
        }

        private void StopInternal()
        {
            _timer.Stop();
            _stopping = true;
            try
            {
                _output?.Stop();
                _output?.Dispose();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AudioPlayerService] Stop: {ex.Message}");
            }
            finally
            {
                _stopping = false;
            }
            _source?.Dispose();
            _output = null;
            _source = null;
            _speedProvider = null;
            IsPlaying = false;
        }

        public void Dispose() => Stop();
    }
}
