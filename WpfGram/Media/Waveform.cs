using System;
using System.Collections.Generic;
using System.Linq;

namespace WpfGram.Media
{
    /// <summary>
    /// Telegram voice note waveforms: a sequence of 5-bit values (0..31) packed little-endian, bit by
    /// bit, into bytes (value i occupies bits 5i..5i+4 of the byte stream). Pure, unit tested.
    /// </summary>
    public static class Waveform
    {
        public const int MaxValue = 31;

        /// <summary>The number of values Telegram clients send (100 values = 63 bytes).</summary>
        public const int DefaultValueCount = 100;

        /// <summary>Unpacks all whole 5-bit values from <paramref name="packed"/>.</summary>
        public static int[] Unpack(byte[]? packed)
        {
            if (packed == null || packed.Length == 0)
                return Array.Empty<int>();

            int count = packed.Length * 8 / 5;
            var values = new int[count];
            for (int i = 0; i < count; i++)
            {
                int bit = i * 5;
                int index = bit >> 3;
                int shift = bit & 7;
                int word = packed[index] | (index + 1 < packed.Length ? packed[index + 1] << 8 : 0);
                values[i] = (word >> shift) & MaxValue;
            }
            return values;
        }

        /// <summary>Packs values (clamped to 0..31) into the 5-bit format; the inverse of <see cref="Unpack"/>.</summary>
        public static byte[] Pack(IReadOnlyList<int> values)
        {
            if (values == null || values.Count == 0)
                return Array.Empty<byte>();

            var packed = new byte[(values.Count * 5 + 7) / 8];
            for (int i = 0; i < values.Count; i++)
            {
                int value = Math.Clamp(values[i], 0, MaxValue);
                int bit = i * 5;
                int index = bit >> 3;
                int shift = bit & 7;
                int word = value << shift;
                packed[index] |= (byte)(word & 0xFF);
                if (index + 1 < packed.Length)
                    packed[index + 1] |= (byte)(word >> 8);
            }
            return packed;
        }

        /// <summary>
        /// Bar heights 0..1 for drawing <paramref name="barCount"/> bars: each bar is the maximum of its
        /// share of the values, scaled so the loudest value is 1. Empty or silent input gives zeros.
        /// </summary>
        public static double[] ToBars(IReadOnlyList<int> values, int barCount)
        {
            if (barCount <= 0)
                return Array.Empty<double>();

            var bars = new double[barCount];
            if (values == null || values.Count == 0)
                return bars;

            int max = values.Max();
            if (max <= 0)
                return bars;

            for (int b = 0; b < barCount; b++)
            {
                // Values [start, end) belong to bar b; at least one, so short waveforms are stretched.
                int start = (int)((long)b * values.Count / barCount);
                int end = Math.Max(start + 1, (int)((long)(b + 1) * values.Count / barCount));
                int peak = 0;
                for (int i = start; i < end && i < values.Count; i++)
                    peak = Math.Max(peak, values[i]);
                bars[b] = (double)peak / max;
            }
            return bars;
        }

        /// <summary>
        /// A waveform from recorded loudness peaks (one per short chunk, any non-negative scale):
        /// resampled to <paramref name="count"/> values by maximum and scaled so the loudest is 31.
        /// </summary>
        public static int[] FromPeaks(IReadOnlyList<float> peaks, int count = DefaultValueCount)
        {
            var values = new int[count];
            if (peaks == null || peaks.Count == 0 || count <= 0)
                return values;

            float max = peaks.Max();
            if (max <= 0)
                return values;

            for (int v = 0; v < count; v++)
            {
                int start = (int)((long)v * peaks.Count / count);
                int end = Math.Max(start + 1, (int)((long)(v + 1) * peaks.Count / count));
                float peak = 0;
                for (int i = start; i < end && i < peaks.Count; i++)
                    peak = Math.Max(peak, peaks[i]);
                values[v] = (int)Math.Round(peak / max * MaxValue);
            }
            return values;
        }
    }
}
