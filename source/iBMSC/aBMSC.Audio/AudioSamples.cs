using System;

namespace ABMSC.Audio
{
    public static class AudioSamples
    {
        // Avoid the legacy VB compiler's checked arithmetic in the sample loops.
        public static void Add(float[] target, int offset, float[] source, int sourceOffset, int count)
        {
            for (int i = 0; i < count; i++) target[offset + i] += source[sourceOffset + i];
        }

        public static void DecodePcm16(byte[] source, float[] target, int samples)
        {
            for (int i = 0; i < samples; i++)
                target[i] = (short)(source[i * 2] | source[i * 2 + 1] << 8) / 32768f;
        }

        public static void EncodePcm16(float[] source, int samples, byte[] target, int offset)
        {
            for (int i = 0; i < samples; i++)
            {
                int value = (int)Math.Round(Math.Max(-1.0, Math.Min(1.0, source[i])) * 32768);
                value = Math.Max(-32768, Math.Min(32767, value));
                target[offset + i * 2] = (byte)value;
                target[offset + i * 2 + 1] = (byte)(value >> 8);
            }
        }
    }
}
