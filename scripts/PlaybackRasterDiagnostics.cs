using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;
using iBMSC;

// Offscreen diagnosis of the real chart renderer at ideal, constant frame times.
// No window is shown and no chart or preference is saved.
static class PlaybackRasterDiagnostics
{
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint period);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint period);
    static readonly BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static object Get(object target, string name)
    {
        var field = target.GetType().GetField(name, Flags);
        return field != null ? field.GetValue(target) : target.GetType().GetProperty(name, Flags).GetValue(target, null);
    }
    static void Set(object target, string name, object value) { target.GetType().GetField(name, Flags).SetValue(target, value); }
    static object Call(object target, string name, params object[] args) { return target.GetType().GetMethod(name, Flags).Invoke(target, args); }
    static double[] Measure(Bitmap bitmap, Rectangle bounds)
    {
        double total = 0, first = 0, second = 0, maximum = 0;
        for (int y = bounds.Top; y < bounds.Bottom; y++)
        {
            double row = 0;
            for (int x = bounds.Left; x < bounds.Right; x++)
            {
                var color = bitmap.GetPixel(x, y);
                row += color.R + color.G + color.B;
            }
            total += row; first += y * row; second += y * y * row;
            maximum = Math.Max(maximum, row);
        }
        double center = first / total;
        return new[] { center, second / total - center * center, maximum };
    }
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            if (args.Length > 1 && args[1] == "--device") return Device(args[0]);
            if (args.Length > 1 && args[1] == "--frames") return Frames(args[0]);
            return Run(args);
        }
        catch (Exception ex)
        {
            for (Exception current = ex; current != null; current = current.InnerException)
                Console.Error.WriteLine(current.GetType().FullName + ": " + current.Message);
            Console.Error.WriteLine(ex.StackTrace);
            return 1;
        }
    }
    static int Frames(string root)
    {
        string directory = Path.Combine(root, "artifacts", "video-jitter");
        Directory.CreateDirectory(directory);
        var lines = new List<string> { "frame,wall_seconds,wall_step_ms,visual_step_ms,render_ms,target_seconds,scheduled_error_ms,device_seconds,submitted_seconds,estimate,prediction" };
        var periods = new List<double>();
        var visualSteps = new List<double>();
        var renderTimes = new List<double>();
        var scheduledErrors = new List<double>();
        bool precision = timeBeginPeriod(1) == 0;
        try
        {
            using (var form = new Form1())
            using (var context = new ApplicationContext())
            using (var session = new PlaybackSession(new PlaybackTimeline(new PlaybackNote[0], 144.9, 10000), new string[1], root, new PlaybackSampleCache(), 0))
            using (var bitmap = new Bitmap(1162, 916))
            using (var canvas = Graphics.FromImage(bitmap))
            {
                var panel = (Panel)Get(form, "PMainIn");
                Set(form, "spMain", new[] { (Panel)Get(form, "PMainInL"), panel, (Panel)Get(form, "PMainInR") });
                Call(form, "InitializeNewBMS");
                panel.Dock = DockStyle.None;
                panel.Size = bitmap.Size;
                Set(form, "gxHeight", 3.75f);
                var notes = new Form1.Note[1678];
                notes[0] = new Form1.Note(1, -1, 1449000, 0, false);
                for (int i = 1; i < notes.Length; i++) notes[i] = new Form1.Note(4 + i % 4, i * 24, 10000, 0, false);
                Set(form, "K", notes);
                Set(form, "playback", session);
                Set(form, "IsInitializing", false);
                IntPtr handle = form.Handle; // Create an invisible dispatcher; never Show it.
                var watch = new Stopwatch();
                int frame = 0;
                double previousTime = 0, previousVisual = 0, previousTarget = 0;
                Action<double> callback = delegate(double target)
                {
                    double time = watch.Elapsed.TotalSeconds;
                    double visual = session.Timeline.TimeAt(session.VisualPositionAt(target));
                    var visualClock = Get(session, "visualClock");
                    double estimate = (double)Get(visualClock, "estimate");
                    double prediction = estimate + target - (double)Get(visualClock, "lastTimestamp");
                    double submitted = (long)Get(Get(session, "rateProvider"), "RenderedOutputFrames") / 44100.0;
                    double beforeRender = watch.Elapsed.TotalSeconds;
                    Call(form, "SetPlaybackViewport", 1, -session.Timeline.PositionAt(visual));
                    Call(form, "RefreshPanel", 1, new Rectangle(Point.Empty, bitmap.Size), canvas);
                    double render = (watch.Elapsed.TotalSeconds - beforeRender) * 1000;
                    if (time > .5)
                    {
                        periods.Add((time - previousTime) * 1000);
                        visualSteps.Add((visual - previousVisual) * 1000);
                        renderTimes.Add(render);
                        scheduledErrors.Add(((visual - previousVisual) - (target - previousTarget)) * 1000);
                    }
                    lines.Add(String.Format(System.Globalization.CultureInfo.InvariantCulture, "{0},{1:R},{2:R},{3:R},{4:R},{5:R},{6:R},{7:R},{8:R},{9:R},{10:R}", frame++, time, (time - previousTime) * 1000, (visual - previousVisual) * 1000, render, target, ((visual - previousVisual) - (target - previousTarget)) * 1000, session.Seconds, submitted, estimate, prediction));
                    previousTime = time; previousVisual = visual; previousTarget = target;
                    if (time > 5) context.ExitThread();
                };
                var pumpType = typeof(Form1).Assembly.GetType("iBMSC.PlaybackFramePump");
                session.Play();
                watch.Start();
                using (var pump = (IDisposable)Activator.CreateInstance(pumpType, new object[] { form, callback })) Application.Run(context);
                Call(form, "ClearPlaybackScenes");
                Call(form, "ClearNoteHeads");
                Call(form, "ClearNoteLabels");
                Set(form, "playback", null);
            }
        }
        finally { if (precision) timeEndPeriod(1); }
        File.WriteAllLines(Path.Combine(directory, "local-frame-pump.csv"), lines);
        double mean = periods.Average();
        double std = Math.Sqrt(periods.Average(t => (t - mean) * (t - mean)));
        double visualMean = visualSteps.Average();
        double visualStd = Math.Sqrt(visualSteps.Average(t => (t - visualMean) * (t - visualMean)));
        var summary = new[] {
            String.Format("Production frame pump, invisible dispatcher: {0} samples; mean {1:F3} ms, min {2:F3} ms, max {3:F3} ms, std {4:F3} ms", periods.Count, mean, periods.Min(), periods.Max(), std),
            String.Format("Visual step: mean {0:F3} ms, min {1:F3} ms, max {2:F3} ms, std {3:F3} ms", visualMean, visualSteps.Min(), visualSteps.Max(), visualStd),
            String.Format("Actual offscreen chart render: mean {0:F3} ms, max {1:F3} ms", renderTimes.Average(), renderTimes.Max()),
            String.Format("Scheduled visual-step error: max {0:F5} ms", scheduledErrors.Max(v => Math.Abs(v)))
        };
        Console.WriteLine(String.Join(Environment.NewLine, summary));
        File.WriteAllLines(Path.Combine(directory, "local-frame-pump-summary.txt"), summary);
        return 0;
    }
    static int Device(string root)
    {
        string directory = Path.Combine(root, "artifacts", "video-jitter");
        Directory.CreateDirectory(directory);
        var lines = new List<string> { "wall_seconds,device_seconds,visual_seconds,is_frame" };
        var changes = new List<double>();
        var intervals = new List<double>();
        var corrections = new List<double>();
        bool precision = timeBeginPeriod(1) == 0;
        try
        {
            using (var session = new PlaybackSession(new PlaybackTimeline(new PlaybackNote[0], 144.9, 10000), new string[1], root, new PlaybackSampleCache(), 0))
            {
                // Empty chart: the output device receives silence; no UI is opened.
                session.Play();
                var watch = Stopwatch.StartNew();
                double lastDevice = 0, lastChange = 0, previousVisual = 0, previousTime = 0;
                double deadline = 1.0 / 60;
                while (watch.Elapsed.TotalSeconds < 5)
                {
                    double time = watch.Elapsed.TotalSeconds;
                    double device = session.Seconds;
                    if (device > lastDevice)
                    {
                        if (time > .5) { changes.Add((device - lastDevice) * 1000); intervals.Add((time - lastChange) * 1000); }
                        lastDevice = device; lastChange = time;
                    }
                    bool frame = time >= deadline;
                    double visual = double.NaN;
                    if (frame)
                    {
                        visual = session.VisualSeconds;
                        if (time > .5) corrections.Add(((visual - previousVisual) - (time - previousTime)) * 1000);
                        previousVisual = visual; previousTime = time;
                        deadline += 1.0 / 60;
                    }
                    lines.Add(String.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:R},{1:R},{2:R},{3}", time, device, visual, frame ? 1 : 0));
                    Thread.Sleep(1);
                }
            }
        }
        finally { if (precision) timeEndPeriod(1); }
        File.WriteAllLines(Path.Combine(directory, "device-clock.csv"), lines);
        double average = corrections.Average();
        double std = Math.Sqrt(corrections.Average(v => (v - average) * (v - average)));
        var summary = new[] {
            String.Format("Local driver position updates: {0}; mean reported step {1:F3} ms, min {2:F3} ms, max {3:F3} ms", changes.Count, changes.Average(), changes.Min(), changes.Max()),
            String.Format("Local device change wall intervals: mean {0:F3} ms, min {1:F3} ms, max {2:F3} ms", intervals.Average(), intervals.Min(), intervals.Max()),
            String.Format("Visual-clock correction beyond actual frame elapsed time: mean {0:F4} ms, min {1:F4} ms, max {2:F4} ms, std {3:F4} ms", average, corrections.Min(), corrections.Max(), std)
        };
        Console.WriteLine(String.Join(Environment.NewLine, summary));
        File.WriteAllLines(Path.Combine(directory, "device-clock-summary.txt"), summary);
        return 0;
    }
    static int Run(string[] args)
    {
        string outDirectory = Path.Combine(args[0], "artifacts", "video-jitter");
        Directory.CreateDirectory(outDirectory);
        using (var form = new Form1())
        using (var session = new PlaybackSession(new PlaybackTimeline(new PlaybackNote[0], 144.9, 10000), new string[1], args[0], new PlaybackSampleCache(), 0))
        {
            var panel = (Panel)Get(form, "PMainIn");
            Set(form, "spMain", new[] { (Panel)Get(form, "PMainInL"), panel, (Panel)Get(form, "PMainInR") });
            Call(form, "InitializeNewBMS");
            panel.Dock = DockStyle.None;
            panel.Size = new Size(400, 720);
            Set(form, "gxHeight", 3.75f);
            Set(form, "gxWidth", 1f);
            Set(form, "K", new[] { new Form1.Note(1, -1, 1449000, 0, false), new Form1.Note(4, 168, 10000, 0, false) });
            Set(form, "playback", session);
            foreach (string name in new[] { "gShowBG", "gShowV", "gShow", "gShowS", "gShowM", "gShowC", "gShowMB" }) Set(form, name, false);
            Set(form, "IsInitializing", false);
            int x = (int)Call(form, "nLeft", 4) + 1, width = (int)Call(form, "nLength", 4) - 2;
            var lines = new List<string> { "frame,ideal_offset,native_center,scaled_center,native_variance,scaled_variance,native_peak,scaled_peak" };
            double step = 144.9 * 48 / 60 * 3.75 / 60;
            double initial = 0, initialScaled = 0, maxNativeError = 0, maxScaledError = 0;
            using (var bitmap = new Bitmap(400, 720))
            using (var graphics = Graphics.FromImage(bitmap))
            using (var scaled = new Bitmap(600, 1080))
            using (var scaleGraphics = Graphics.FromImage(scaled))
            {
                scaleGraphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
                scaleGraphics.PixelOffsetMode = PixelOffsetMode.Half;
                for (int frame = 0; frame < 60; frame++)
                {
                    double offset = frame * step;
                    Call(form, "SetPlaybackViewport", 1, -offset / 3.75);
                    Call(form, "RefreshPanel", 1, new Rectangle(0, 0, 400, 720), graphics);
                    scaleGraphics.DrawImage(bitmap, new Rectangle(0, 0, 600, 1080), 0, 0, 400, 720, GraphicsUnit.Pixel);
                    int y = (int)Math.Round(89 + offset);
                    double[] native = Measure(bitmap, new Rectangle(x, y - 20, width, 27));
                    double[] bigger = Measure(scaled, new Rectangle((int)(x * 1.5), (int)((y - 20) * 1.5), (int)(width * 1.5), 41));
                    if (frame == 0) { initial = native[0]; initialScaled = bigger[0]; }
                    maxNativeError = Math.Max(maxNativeError, Math.Abs(native[0] - initial - offset));
                    maxScaledError = Math.Max(maxScaledError, Math.Abs(bigger[0] - initialScaled - offset * 1.5));
                    lines.Add(String.Format(System.Globalization.CultureInfo.InvariantCulture, "{0},{1:R},{2:R},{3:R},{4:R},{5:R},{6:R},{7:R}", frame, offset, native[0], bigger[0], native[1], bigger[1], native[2], bigger[2]));
                    if (frame < 8) bitmap.Save(Path.Combine(outDirectory, "raster-" + frame + ".png"));
                }
            }
            File.WriteAllLines(Path.Combine(outDirectory, "ideal-raster.csv"), lines);
            Console.WriteLine("Ideal step: {0:F6} logical pixels per frame", step);
            Console.WriteLine("Maximum native note-center error: {0:F6} pixels", maxNativeError);
            Console.WriteLine("Maximum note-center error after 150% bilinear scale: {0:F6} pixels", maxScaledError);
            Call(form, "ClearPlaybackScenes");
            Call(form, "ClearNoteHeads");
            Call(form, "ClearNoteLabels");
            Set(form, "playback", null);
        }
        // Isolate the production visual clock with perfectly uniform UI callbacks.
        // Driver-report intervals here are modeled inputs, not video telemetry.
        var clockLines = new List<string> { "modeled_device_report_ms,min_pixel_step,max_pixel_step,std_pixel_step" };
        foreach (double reportMs in new[] { 1.0, 20.0, 30.0, 40.0 })
        {
            var clock = new PlaybackVisualClock();
            clock.Reset(0, 0);
            double previous = 0;
            var steps = new List<double>();
            for (int i = 1; i <= 600; i++)
            {
                double time = i / 60.0;
                double driver = Math.Floor(time / (reportMs / 1000)) * reportMs / 1000;
                double position = clock.Update(driver, time, true, time + .06);
                if (i > 120) steps.Add((position - previous) * 10.71745319561435 * 60);
                previous = position;
            }
            double average = steps.Average();
            double deviation = Math.Sqrt(steps.Average(s => (s - average) * (s - average)));
            clockLines.Add(String.Format(System.Globalization.CultureInfo.InvariantCulture, "{0},{1:R},{2:R},{3:R}", reportMs, steps.Min(), steps.Max(), deviation));
            Console.WriteLine("Modeled {0:F0} ms driver reports at constant 60 Hz callbacks: step {1:F4}..{2:F4} px, std {3:F4} px", reportMs, steps.Min(), steps.Max(), deviation);
        }
        File.WriteAllLines(Path.Combine(outDirectory, "modeled-clock.csv"), clockLines);
        return 0;
    }
}
