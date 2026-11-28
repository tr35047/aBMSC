using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using ABMSC.Audio;
using iBMSC;
using NAudio.Wave;

static class AudioStabilityTests
{
    const int SampleRate = 44100;
    static int checks;
    static void Check(bool condition, string message)
    {
        checks++;
        if (!condition) throw new Exception(message);
    }

    sealed class FloatTone : IWaveProvider, ISampleProvider
    {
        readonly int length;
        readonly double amplitude;
        int position;
        public FloatTone(int length, double amplitude) { this.length = length; this.amplitude = amplitude; }
        public WaveFormat WaveFormat { get { return new WaveFormat(SampleRate, 16, 2); } }
        WaveFormat ISampleProvider.WaveFormat { get { return WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2); } }
        public int Read(byte[] buffer, int offset, int count) { throw new Exception("Float playback must never take the clipped PCM path"); }
        public int Read(float[] buffer, int offset, int count)
        {
            int frames = Math.Min(count / 2, length - position);
            for (int i = 0; i < frames; i++)
            {
                float value = (float)(amplitude * Math.Sin((position + i) * 2 * Math.PI * 440 / SampleRate));
                buffer[offset + i * 2] = value;
                buffer[offset + i * 2 + 1] = value * .5f;
            }
            position += frames;
            return frames * 2;
        }
    }

    static byte[] Render(IWaveProvider source, int frames)
    {
        using (var result = new MemoryStream())
        {
            var buffer = new byte[frames * 4 + 16];
            Check(source.Read(buffer, 8, 0) == 0, "empty read does not prime or advance audio");
            for (int total = 0; ; )
            {
                for (int i = 0; i < buffer.Length; i++) buffer[i] = 0x5a;
                int count = source.Read(buffer, 8, frames * 4);
                Check(count >= 0 && count <= frames * 4 && count % 4 == 0, "complete PCM frames");
                Check(buffer.Take(8).All(b => b == 0x5a) && buffer.Skip(8 + count).All(b => b == 0x5a), "output respects offset and count");
                if (count == 0) break;
                result.Write(buffer, 8, count);
                total += count;
                Check(total < SampleRate * 4 * 40, "finite stream drains without an infinite padded tail");
            }
            Check(source.Read(buffer, 0, buffer.Length) == 0, "EOF stays finite");
            return result.ToArray();
        }
    }

    static double Distortion(byte[] pcm)
    {
        // Fit the known fundamental after the attack/release settles. Hard clipping
        // leaves a large residual even though its FFT still has the right peak.
        int first = SampleRate, count = SampleRate;
        double sine = 0, cosine = 0;
        for (int i = 0; i < count; i++)
        {
            double value = BitConverter.ToInt16(pcm, (first + i) * 4) / 32767.0;
            double phase = (first + i) * 2 * Math.PI * 440 / SampleRate;
            sine += value * Math.Sin(phase);
            cosine += value * Math.Cos(phase);
        }
        sine *= 2.0 / count;
        cosine *= 2.0 / count;
        double residual = 0, energy = 0;
        for (int i = 0; i < count; i++)
        {
            double value = BitConverter.ToInt16(pcm, (first + i) * 4) / 32767.0;
            double phase = (first + i) * 2 * Math.PI * 440 / SampleRate;
            double error = value - sine * Math.Sin(phase) - cosine * Math.Cos(phase);
            residual += error * error;
            energy += value * value;
        }
        return Math.Sqrt(residual / energy);
    }

    static void Peaks(List<string> report)
    {
        var note = new float[4096];
        for (int i = 0; i < note.Length / 2; i++) note[i * 2] = note[i * 2 + 1] = (float)Math.Sin(i * 2 * Math.PI * 440 / SampleRate);
        var mixer = new PlaybackMixer(new[] {
            new PlaybackEvent { Frame = 17, Samples = note }, new PlaybackEvent { Frame = 17, Samples = note }
        }, 0, 2065);
        var rate = new PlaybackRateProvider(mixer);
        var floats = new float[1024];
        Check(((ISampleProvider)rate).Read(floats, 0, floats.Length) == floats.Length, "float mixer feeds the rate provider");
        Check(floats.Max() > 1.5, "overlapping notes retain peaks above full scale before final limiting");
        Check(floats.Take(34).All(x => x == 0), "float path preserves sample-exact onset");

        var stretched = new PlaybackRateProvider(new FloatTone(SampleRate, 2.4)) { Rate = .5 };
        Check(((ISampleProvider)stretched).Read(floats, 0, floats.Length) == floats.Length && floats.Max() > 2,
            "time stretcher receives unclipped float peaks");

        var pcm = Render(new PeakLimitedWaveProvider(new PlaybackRateProvider(new FloatTone(SampleRate * 3, 2.4))), 887);
        Check(pcm.Length == SampleRate * 3 * 4, "limiter lookahead preserves exact duration and tail");
        Check(pcm.SequenceEqual(Render(new PeakLimitedWaveProvider(new PlaybackRateProvider(new FloatTone(SampleRate * 3, 2.4))), 127)),
            "limiting is independent of device buffer boundaries");
        int peak = 0, jump = 0, previous = 0;
        for (int i = 0; i < pcm.Length / 4; i++)
        {
            int left = BitConverter.ToInt16(pcm, i * 4), right = BitConverter.ToInt16(pcm, i * 4 + 2);
            peak = Math.Max(peak, Math.Abs(left));
            jump = Math.Max(jump, Math.Abs(left - previous));
            Check(Math.Abs(left - right * 2) <= 1, "linked gain preserves stereo balance");
            previous = left;
        }
        Check(peak <= Math.Ceiling(.98 * 32767), "overloads never hit PCM clipping rails");
        Check(jump < 5000, "lookahead gain changes do not create a click");
        double distortion = Distortion(pcm);
        Check(distortion < .01, "overload remains a sine instead of a clipped waveform: " + distortion);
        var quiet = Render(new PeakLimitedWaveProvider(new PlaybackRateProvider(new FloatTone(300, .2))), 13);
        Check(quiet.Length == 300 * 4, "short streams flush lookahead exactly");
        for (int i = 0; i < 300; i++)
        {
            int expected = (int)Math.Round((float)(.2 * Math.Sin(i * 2 * Math.PI * 440 / SampleRate)) * 32767.0);
            Check(BitConverter.ToInt16(quiet, i * 4) == expected, "below-ceiling audio passes unchanged");
        }
        report.Add(String.Format("Overload 2.4x: peak {0}; largest sample step {1}; residual distortion {2:P3}", peak, jump, distortion));
    }

    static void Live(List<string> report)
    {
        var rate = new PlaybackRateProvider(new FloatTone(SampleRate * 4, 1.6));
        var output = new PeakLimitedWaveProvider(rate);
        var block = new byte[882 * 4];
        int jump = 0, quiet = 0, longestQuiet = 0, previous = 0;
        double previousClock = 0;
        for (int n = 0; n < 250; n++)
        {
            if (n == 10) rate.Rate = .5;
            if (n == 60) rate.Rate = .1;
            if (n == 100) rate.Rate = 1;
            if (n == 150) rate.Rate = .75;
            if (n == 200) rate.Rate = 1;
            Check(output.Read(block, 0, block.Length) == block.Length, "no dropout through repeated speed changes");
            double clock = rate.SourceFrameAt((n + 1) * 882);
            Check(clock >= previousClock, "audible clock remains monotonic with limiter lookahead");
            previousClock = clock;
            for (int i = 0; i < 882; i++)
            {
                int value = BitConverter.ToInt16(block, i * 4);
                jump = Math.Max(jump, Math.Abs(value - previous));
                quiet = Math.Abs(value) < 5 ? quiet + 1 : 0;
                longestQuiet = Math.Max(longestQuiet, quiet);
                previous = value;
            }
        }
        Check(jump < 5000 && longestQuiet < 100, "no clicks or silent gaps after slowing down and returning to 1x");
        long total = 250L * 882 + Render(output, 887).Length / 4;
        Check(Math.Abs(rate.SourceFrameAt(total) - SampleRate * 4) < 1, "limiter and live tempo mapping preserve end time");
        report.Add("Live 1/.5/.1/1/.75/1: largest sample step " + jump + "; longest quiet run " + longestQuiet + " frames");
    }

    static void Load(List<string> report)
    {
        var samples = new float[SampleRate * 4 * 2];
        for (int i = 0; i < samples.Length / 2; i++) samples[i * 2] = samples[i * 2 + 1] = (float)(.1 * Math.Sin(i * 2 * Math.PI * 440 / SampleRate));
        foreach (double speed in new[] { 1.0, .5, .1 })
        {
            var events = Enumerable.Range(0, 64).Select(i => new PlaybackEvent { Samples = samples }).ToArray();
            var rate = new PlaybackRateProvider(new PlaybackMixer(events, 0, SampleRate * 4)) { Rate = speed };
            var output = new PeakLimitedWaveProvider(rate);
            var block = new byte[SampleRate * 4 * 60 / 1000];
            var timer = Stopwatch.StartNew();
            double worst = 0;
            long rendered = 0;
            for (int n = 0; n < 100; n++)
            {
                long before = timer.ElapsedTicks;
                int count = output.Read(block, 0, block.Length);
                worst = Math.Max(worst, (timer.ElapsedTicks - before) * 1000.0 / Stopwatch.Frequency);
                if (count == 0) break;
                rendered += count / 4;
            }
            double elapsed = timer.Elapsed.TotalMilliseconds;
            Check(worst < 120, "64-voice mixing and DSP fit within the queued audio reserve: " + worst);
            Check(elapsed < rendered * 1000.0 / SampleRate, "dense playback renders faster than realtime at " + speed);
            report.Add(String.Format("64 voices, {0:F2}x: worst 60 ms refill {1:F2} ms; total CPU {2:F1} ms for {3:F1} ms audio", speed, worst, elapsed, rendered * 1000.0 / SampleRate));
        }
    }

    sealed class StallingSilence : IWaveProvider
    {
        int position, nextStall = SampleRate / 4;
        public WaveFormat WaveFormat { get { return new WaveFormat(SampleRate, 16, 2); } }
        public int Read(byte[] buffer, int offset, int count)
        {
            int frames = Math.Min(count / 4, SampleRate * 2 - position);
            if (frames <= 0) return 0;
            if (position >= nextStall)
            {
                Thread.Sleep(75);
                nextStall += SampleRate / 4;
            }
            Array.Clear(buffer, offset, frames * 4);
            position += frames;
            return frames * 4;
        }
    }

    static double DeviceRun(int latency)
    {
        using (var stopped = new ManualResetEvent(false))
        using (var output = new WaveOutEvent { DesiredLatency = latency, NumberOfBuffers = 3 })
        {
            Exception error = null;
            output.PlaybackStopped += (s, e) => { error = e.Exception; stopped.Set(); };
            output.Init(new StallingSilence());
            var timer = Stopwatch.StartNew();
            output.Play();
            Check(stopped.WaitOne(10000), "device playback drains under injected stalls");
            Check(error == null, "no device error under injected stalls");
            return timer.Elapsed.TotalMilliseconds;
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            var report = new List<string>();
            if (args.Contains("--device"))
            {
                double before = DeviceRun(60), after = DeviceRun(180);
                Check(before - after > 100, "larger buffers prevent the old output's audible underrun delays");
                report.Add(String.Format("2 s device stream, 75 ms refill stalls: old 60 ms queue {0:F1} ms; new 180 ms queue {1:F1} ms", before, after));
            }
            else { Peaks(report); Live(report); Load(report); }
            Directory.CreateDirectory(Path.Combine(args[0], "artifacts"));
            File.WriteAllLines(Path.Combine(args[0], "artifacts", args.Contains("--device") ? "audio-device-stability.txt" : "audio-stability.txt"), report);
            Console.WriteLine(String.Join(Environment.NewLine, report));
            Console.WriteLine("PASS: " + checks + " audio stability assertions");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
