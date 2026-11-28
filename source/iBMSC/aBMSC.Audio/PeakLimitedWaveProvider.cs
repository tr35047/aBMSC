using System;
using NAudio.Wave;

namespace ABMSC.Audio
{
    // Linked stereo lookahead limiter. Float audio reaches this final conversion
    // intact, including peaks above full scale from mixing or time stretching.
    public sealed class PeakLimitedWaveProvider : IWaveProvider
    {
        const double Ceiling = 0.98;
        readonly ISampleProvider source;
        readonly float[] input = new float[512];
        readonly float[] left, right;
        readonly double[] peaks;
        readonly long[] peakFrames;
        readonly double release;
        int inputOffset, inputCount, head, queued, peakHead, peakCount;
        long nextFrame, currentFrame;
        bool ended;
        double gain = 1;

        public PeakLimitedWaveProvider(ISampleProvider source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (source.WaveFormat.Channels != 2 || source.WaveFormat.Encoding != WaveFormatEncoding.IeeeFloat)
                throw new ArgumentException("Stereo float required", nameof(source));
            this.source = source;
            int capacity = (int)Math.Ceiling(source.WaveFormat.SampleRate * 0.005) + 1;
            left = new float[capacity];
            right = new float[capacity];
            peaks = new double[capacity];
            peakFrames = new long[capacity];
            release = 1 - Math.Exp(-1.0 / (source.WaveFormat.SampleRate * 0.1));
            WaveFormat = new WaveFormat(source.WaveFormat.SampleRate, 16, 2);
        }

        public WaveFormat WaveFormat { get; }

        void FillLookahead()
        {
            while (queued < left.Length && !ended)
            {
                if (inputOffset == inputCount)
                {
                    inputCount = source.Read(input, 0, input.Length);
                    inputOffset = 0;
                    if (inputCount == 0) { ended = true; break; }
                    if ((inputCount & 1) != 0 || inputCount < 0 || inputCount > input.Length)
                        throw new InvalidOperationException("Incomplete stereo frame");
                }
                float l = input[inputOffset++], r = input[inputOffset++];
                // Invalid decoder values must not poison the gain envelope.
                if (float.IsNaN(l) || float.IsInfinity(l)) l = 0;
                if (float.IsNaN(r) || float.IsInfinity(r)) r = 0;
                int tail = (head + queued) % left.Length;
                left[tail] = l;
                right[tail] = r;
                double peak = Math.Max(Math.Abs((double)l), Math.Abs((double)r));
                while (peakCount > 0 && peaks[(peakHead + peakCount - 1) % peaks.Length] < peak) peakCount--;
                int peakTail = (peakHead + peakCount) % peaks.Length;
                peaks[peakTail] = peak;
                peakFrames[peakTail] = nextFrame++;
                peakCount++;
                queued++;
            }
        }

        public int Read(byte[] buffer, int offset, int count)
        {
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            if (offset < 0 || count < 0 || offset > buffer.Length - count) throw new ArgumentOutOfRangeException(nameof(count));
            int written = 0;
            while (written < count / 4)
            {
                FillLookahead();
                if (queued == 0) break;
                double target = peaks[peakHead] > Ceiling ? Ceiling / peaks[peakHead] : 1;
                if (currentFrame == 0) gain = target;
                if (target < gain)
                    gain += (target - gain) / Math.Max(1, peakFrames[peakHead] - currentFrame + 1);
                else
                    gain = Math.Min(target, gain + (1 - gain) * release);
                double currentPeak = Math.Max(Math.Abs((double)left[head]), Math.Abs((double)right[head]));
                if (currentPeak > Ceiling) gain = Math.Min(gain, Ceiling / currentPeak);
                WriteSample(buffer, offset + written * 4, left[head] * gain);
                WriteSample(buffer, offset + written * 4 + 2, right[head] * gain);
                head = (head + 1) % left.Length;
                queued--;
                currentFrame++;
                while (peakCount > 0 && peakFrames[peakHead] < currentFrame)
                {
                    peakHead = (peakHead + 1) % peaks.Length;
                    peakCount--;
                }
                written++;
            }
            return written * 4;
        }

        static void WriteSample(byte[] buffer, int offset, double sample)
        {
            int value = (int)Math.Round(Math.Max(-1.0, Math.Min(1.0, sample)) * 32767);
            buffer[offset] = (byte)value;
            buffer[offset + 1] = (byte)(value >> 8);
        }
    }
}
