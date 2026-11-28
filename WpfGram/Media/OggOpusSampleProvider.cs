using System;
using System.IO;

using Concentus;
using Concentus.Oggfile;

using NAudio.Wave;

namespace WpfGram.Media
{
    /// <summary>
    /// Decodes an Ogg Opus file (Telegram voice notes) on the fly into 48 kHz mono float samples for
    /// NAudio. Fully managed: Concentus is told not to look for a native libopus.
    /// </summary>
    /// <remarks>
    /// Seeking does not use OpusOggReadStream.SeekTo: in Concentus.OggFile 1.0.7 it restarted from the
    /// beginning mid-file and returned nothing once the end had been reached. Instead the file is
    /// reopened and whole packets are skipped by their TOC length (<see cref="OpusPacket"/>).
    /// </remarks>
    public sealed class OggOpusSampleProvider : ISampleProvider, IDisposable
    {
        public const int SampleRate = 48000;
        // The longest Opus packet: 120 ms at 48 kHz.
        private const int MaxPacketSamples = 5760;

        private readonly string _path;
        private readonly IOpusDecoder _decoder;
        private readonly short[] _decodeBuffer = new short[MaxPacketSamples];
        private FileStream _stream = null!;
        private OpusOggReadStream _reader = null!;
        private short[] _packet = Array.Empty<short>();
        private int _packetOffset;
        private int _packetLength;
        private long _samplesRead;

        static OggOpusSampleProvider()
        {
            OpusCodecFactory.AttemptToUseNativeLibrary = false;
        }

        public OggOpusSampleProvider(string path)
        {
            _path = path;
            _decoder = OpusCodecFactory.CreateDecoder(SampleRate, 1, null);
            Open();
            TotalTime = _reader.TotalTime;
        }

        private void Open()
        {
            _stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            try
            {
                // The reader's own decoder is unused: packets are read raw and decoded by _decoder.
                _reader = new OpusOggReadStream(OpusCodecFactory.CreateDecoder(SampleRate, 1, null), _stream);
            }
            catch
            {
                _stream.Dispose();
                throw;
            }
            _decoder.ResetState();
            _packet = Array.Empty<short>();
            _packetOffset = _packetLength = 0;
            _samplesRead = 0;
        }

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 1);

        /// <summary>Length from the Ogg granule positions; zero if the file does not say.</summary>
        public TimeSpan TotalTime { get; }

        /// <summary>Decoded position (ahead of what is audible by the output buffer).</summary>
        public TimeSpan Position => TimeSpan.FromSeconds((double)_samplesRead / SampleRate);

        /// <summary>Continues from <paramref name="position"/> (also after the end was reached).</summary>
        public void Seek(TimeSpan position)
        {
            long target = Math.Max(0, (long)(position.TotalSeconds * SampleRate));
            _stream.Dispose();
            Open();

            long at = 0;
            while (_reader.HasNextPacket)
            {
                byte[]? raw = _reader.ReadNextRawPacket();
                if (raw == null || raw.Length == 0)
                    continue;
                int length = OpusPacket.SamplesAt48k(raw);
                if (at + length > target)
                {
                    // The target is inside this packet: decode it and start part-way.
                    if (Decode(raw))
                        _packetOffset = (int)Math.Clamp(target - at, 0, _packetLength);
                    break;
                }
                at += length;
            }
            _samplesRead = target;
        }

        private bool Decode(byte[] raw)
        {
            try
            {
                _packetLength = _decoder.Decode(raw, _decodeBuffer, MaxPacketSamples, false);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is OpusException || ex is IndexOutOfRangeException)
            {
                _packetLength = 0; // a broken packet: skip it
            }
            _packet = _decodeBuffer;
            _packetOffset = 0;
            return _packetLength > 0;
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int written = 0;
            while (written < count)
            {
                if (_packetOffset >= _packetLength)
                {
                    if (!_reader.HasNextPacket)
                        break;
                    byte[]? raw = _reader.ReadNextRawPacket();
                    if (raw == null || raw.Length == 0 || !Decode(raw))
                        continue;
                }

                int n = Math.Min(count - written, _packetLength - _packetOffset);
                for (int i = 0; i < n; i++)
                    buffer[offset + written + i] = _packet[_packetOffset + i] / 32768f;
                _packetOffset += n;
                written += n;
            }
            _samplesRead += written;
            return written;
        }

        public void Dispose()
        {
            _stream.Dispose();
        }
    }

    /// <summary>
    /// Plays its source faster (1.5x, 2x) by reading it at <see cref="Speed"/> samples per output
    /// sample with linear interpolation. Simple and glitch-free, but the pitch rises with the speed.
    /// </summary>
    public sealed class SpeedSampleProvider : ISampleProvider
    {
        private readonly ISampleProvider _source;
        private readonly float[] _sourceBuffer = new float[8192];
        private int _sourceCount;
        private double _sourcePosition; // fractional index into _sourceBuffer
        private float _previous;

        public SpeedSampleProvider(ISampleProvider source)
        {
            if (source.WaveFormat.Channels != 1)
                throw new ArgumentException("Mono only.", nameof(source));
            _source = source;
        }

        public WaveFormat WaveFormat => _source.WaveFormat;

        /// <summary>1 = normal. Can be changed while playing.</summary>
        public double Speed { get; set; } = 1;

        /// <summary>Forget buffered input (after the source was seeked).</summary>
        public void Reset()
        {
            _sourceCount = 0;
            _sourcePosition = 0;
            _previous = 0;
        }

        public int Read(float[] buffer, int offset, int count)
        {
            double speed = Math.Clamp(Speed, 0.25, 4);
            int written = 0;
            while (written < count)
            {
                // Floor, not a cast: the position is -1..0 right after a refill (between the last sample
                // of the previous buffer, index -1, and the first of this one).
                int index = (int)Math.Floor(_sourcePosition);
                if (index + 1 >= _sourceCount)
                {
                    // Keep the last sample for interpolation across buffer refills.
                    if (_sourceCount > 0)
                        _previous = _sourceBuffer[_sourceCount - 1];
                    _sourcePosition -= _sourceCount;
                    _sourceCount = _source.Read(_sourceBuffer, 0, _sourceBuffer.Length);
                    if (_sourceCount == 0)
                        break;
                    continue;
                }

                float a = index < 0 ? _previous : _sourceBuffer[index];
                float b = _sourceBuffer[index + 1];
                double frac = _sourcePosition - index;
                buffer[offset + written++] = (float)(a + (b - a) * frac);
                _sourcePosition += speed;
            }
            return written;
        }
    }
}
