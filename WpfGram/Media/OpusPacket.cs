using System;

namespace WpfGram.Media
{
    /// <summary>
    /// Reads the length of an Opus packet from its TOC byte (RFC 6716, section 3.1) without decoding it,
    /// so seeking can skip packets. Pure, unit tested.
    /// </summary>
    public static class OpusPacket
    {
        /// <summary>Samples per channel at 48 kHz in <paramref name="packet"/>; 0 if it is not a valid packet.</summary>
        public static int SamplesAt48k(ReadOnlySpan<byte> packet)
        {
            if (packet.Length == 0)
                return 0;

            byte toc = packet[0];
            int config = toc >> 3;
            // Frame size in 1/10 ms (2.5 ms = 25).
            int frameTenthsMs = config switch
            {
                < 12 => (config & 3) switch { 0 => 100, 1 => 200, 2 => 400, _ => 600 }, // SILK-only
                < 16 => (config & 1) == 0 ? 100 : 200,                                 // hybrid
                _ => (config & 3) switch { 0 => 25, 1 => 50, 2 => 100, _ => 200 },     // CELT-only
            };

            int frames;
            switch (toc & 3)
            {
                case 0:
                    frames = 1;
                    break;
                case 1:
                case 2:
                    frames = 2;
                    break;
                default:
                    if (packet.Length < 2)
                        return 0;
                    frames = packet[1] & 0x3F;
                    break;
            }

            int samples = frames * frameTenthsMs * 48 / 10;
            // A packet holds at most 120 ms.
            return samples is > 0 and <= 5760 ? samples : 0;
        }
    }
}
