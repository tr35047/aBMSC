using System;
using SoundTouch;

namespace ABMSC.Audio
{
    // Array boundary for the legacy VB compiler; Span<T> stays inside this assembly.
    public sealed class TempoProcessor
    {
        readonly SoundTouchProcessor processor;

        public TempoProcessor(int sampleRate, double tempo)
        {
            processor = new SoundTouchProcessor { SampleRate = sampleRate, Channels = 2 };
            // Full correlation search and longer overlap reduce phase modulation
            // in slow stereo music, while source lookahead remains below 200 ms.
            processor.SetSetting(SettingId.UseQuickSeek, 0);
            processor.SetSetting(SettingId.SequenceDurationMs, 100);
            processor.SetSetting(SettingId.SeekWindowDurationMs, 30);
            processor.SetSetting(SettingId.OverlapDurationMs, 12);
            processor.Tempo = tempo;
        }

        public double Tempo { get { return processor.Tempo; } set { processor.Tempo = value; } }
        public int AvailableFrames { get { return processor.AvailableSamples; } }
        public void Put(float[] samples, int frames) { processor.PutSamples(samples, frames); }
        public int Receive(float[] samples, int frames)
        {
            Span<float> output = samples;
            return processor.ReceiveSamples(output, frames);
        }
    }
}
