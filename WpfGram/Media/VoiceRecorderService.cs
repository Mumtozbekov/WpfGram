using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Concentus;
using Concentus.Enums;
using Concentus.Oggfile;

using NAudio.Wave;

using WpfGram.Helpers;

namespace WpfGram.Media
{
    /// <summary>A finished recording, ready for InputMessageVoiceNote.</summary>
    public sealed record RecordedVoice(string Path, int DurationSeconds, byte[] Waveform);

    /// <summary>The microphone cannot be used; <see cref="Exception.Message"/> is shown to the user.</summary>
    public sealed class MicrophoneUnavailableException : Exception
    {
        public MicrophoneUnavailableException(string message, Exception? inner = null) : base(message, inner) { }
    }

    /// <summary>
    /// Records a voice note: microphone (NAudio WaveInEvent, 48 kHz 16-bit mono) → Opus (Concentus,
    /// managed) → Ogg file in the app's temp folder. Also collects loudness peaks for the waveform.
    /// One recording at a time; Start/Stop/Cancel from the UI thread.
    /// </summary>
    public sealed class VoiceRecorderService
    {
        private const int SampleRate = 48000;
        // One loudness peak per 10 ms; Waveform.FromPeaks reduces them to 100 values.
        private const int PeakChunk = SampleRate / 100;
        private static readonly TimeSpan MinimumLength = TimeSpan.FromSeconds(0.7);

        private readonly object _gate = new();
        private WaveInEvent? _waveIn;
        private FileStream? _file;
        private OpusOggWriteStream? _ogg;
        private string? _path;
        private readonly List<float> _peaks = new();
        private float _chunkPeak;
        private int _chunkCount;
        private long _samples;
        private TaskCompletionSource<bool>? _stopped;

        static VoiceRecorderService()
        {
            OpusCodecFactory.AttemptToUseNativeLibrary = false;
        }

        public bool IsRecording => _waveIn != null;

        /// <summary>Recorded length so far.</summary>
        public TimeSpan Elapsed
        {
            get
            {
                lock (_gate)
                {
                    return TimeSpan.FromSeconds((double)_samples / SampleRate);
                }
            }
        }

        /// <exception cref="MicrophoneUnavailableException">No microphone, or Windows does not let us use it.</exception>
        public void Start()
        {
            if (IsRecording)
                return;
            if (WaveInEvent.DeviceCount == 0)
                throw new MicrophoneUnavailableException("Mikrofon topilmadi. Mikrofonni ulang va qayta urinib ko'ring.");

            Directory.CreateDirectory(AppPaths.TempDirectory);
            _path = Path.Combine(AppPaths.TempDirectory, $"voice-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.ogg");
            _peaks.Clear();
            _chunkPeak = 0;
            _chunkCount = 0;
            _samples = 0;

            try
            {
                _file = new FileStream(_path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                var encoder = OpusCodecFactory.CreateEncoder(SampleRate, 1, OpusApplication.OPUS_APPLICATION_VOIP, null);
                encoder.Bitrate = 32000;
                _ogg = new OpusOggWriteStream(encoder, _file, new OpusTags(), SampleRate, 5, false);

                _waveIn = new WaveInEvent
                {
                    WaveFormat = new WaveFormat(SampleRate, 16, 1),
                    BufferMilliseconds = 60,
                };
                _waveIn.DataAvailable += OnDataAvailable;
                _waveIn.RecordingStopped += OnRecordingStopped;
                _stopped = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _waveIn.StartRecording();
            }
            catch (Exception ex)
            {
                Cleanup(deleteFile: true);
                Debug.WriteLine($"[VoiceRecorder] Start failed: {ex}");
                throw new MicrophoneUnavailableException(
                    "Mikrofonni ishga tushirib bo'lmadi. U boshqa dasturda band bo'lishi yoki Windows ruxsat bermagan " +
                    "bo'lishi mumkin: Sozlamalar → Maxfiylik va xavfsizlik → Mikrofon → \"Ish stoli ilovalariga " +
                    "mikrofonga kirishga ruxsat berish\" yoqilganini tekshiring.", ex);
            }
        }

        // NAudio raises this on its recording thread.
        private void OnDataAvailable(object? sender, WaveInEventArgs e)
        {
            int count = e.BytesRecorded / 2;
            if (count == 0)
                return;
            var samples = new short[count];
            Buffer.BlockCopy(e.Buffer, 0, samples, 0, count * 2);

            lock (_gate)
            {
                if (_ogg == null)
                    return;
                _ogg.WriteSamples(samples, 0, count);
                _samples += count;
                foreach (short s in samples)
                {
                    float level = Math.Abs(s / 32768f);
                    if (level > _chunkPeak)
                        _chunkPeak = level;
                    if (++_chunkCount == PeakChunk)
                    {
                        _peaks.Add(_chunkPeak);
                        _chunkPeak = 0;
                        _chunkCount = 0;
                    }
                }
            }
        }

        private void OnRecordingStopped(object? sender, StoppedEventArgs e)
        {
            if (e.Exception != null)
                Debug.WriteLine($"[VoiceRecorder] Stopped with error: {e.Exception}");
            _stopped?.TrySetResult(true);
        }

        /// <summary>
        /// Stops and finishes the file. Returns null if the recording was too short (it is deleted).
        /// </summary>
        /// <exception cref="MicrophoneUnavailableException">Only silence was recorded (Windows blocked the microphone).</exception>
        public async Task<RecordedVoice?> StopAsync()
        {
            if (_waveIn == null)
                return null;

            _waveIn.StopRecording();
            if (_stopped != null)
                await Task.WhenAny(_stopped.Task, Task.Delay(2000));

            string? path;
            TimeSpan length;
            List<float> peaks;
            lock (_gate)
            {
                try
                {
                    _ogg?.Finish(); // flushes the last frame and closes the Ogg stream
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[VoiceRecorder] Finish: {ex.Message}");
                }
                if (_chunkCount > 0)
                    _peaks.Add(_chunkPeak);
                path = _path;
                length = TimeSpan.FromSeconds((double)_samples / SampleRate);
                peaks = _peaks.ToList();
                Cleanup(deleteFile: false);
            }

            if (path == null || length < MinimumLength)
            {
                TryDelete(path);
                return null;
            }
            if (peaks.Count > 0 && peaks.Max() == 0)
            {
                TryDelete(path);
                throw new MicrophoneUnavailableException(
                    "Mikrofondan ovoz kelmadi. Windows ruxsat bermagan bo'lishi mumkin: Sozlamalar → Maxfiylik va " +
                    "xavfsizlik → Mikrofon.");
            }

            byte[] waveform = Waveform.Pack(Waveform.FromPeaks(peaks));
            return new RecordedVoice(path, Math.Max(1, (int)Math.Round(length.TotalSeconds)), waveform);
        }

        /// <summary>Stops and throws the recording away.</summary>
        public void Cancel()
        {
            if (_waveIn == null)
                return;
            try
            {
                _waveIn.StopRecording();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[VoiceRecorder] Cancel: {ex.Message}");
            }
            lock (_gate)
            {
                Cleanup(deleteFile: true);
            }
        }

        private void Cleanup(bool deleteFile)
        {
            if (_waveIn != null)
            {
                _waveIn.DataAvailable -= OnDataAvailable;
                _waveIn.RecordingStopped -= OnRecordingStopped;
                _waveIn.Dispose();
            }
            _waveIn = null;
            _ogg = null;
            _file?.Dispose();
            _file = null;
            if (deleteFile)
                TryDelete(_path);
            _path = null;
        }

        private static void TryDelete(string? path)
        {
            try
            {
                if (path != null && File.Exists(path))
                    File.Delete(path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
