using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using iBMSC;

static class ComboTests
{
    static readonly BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static int checks;
    static void Check(bool passed, string name) { checks++; if (!passed) throw new Exception(name); }
    static object Get(object form, string name)
    {
        var field = form.GetType().GetField(name, Flags);
        return field != null ? field.GetValue(form) : form.GetType().GetProperty(name, Flags).GetValue(form, null);
    }
    static void Set(object form, string name, object value) { form.GetType().GetField(name, Flags).SetValue(form, value); }
    static object Call(object form, string name, params object[] args) { return form.GetType().GetMethod(name, Flags).Invoke(form, args); }
    static Form1.Note Note(int column, double position, double length = 0, bool hidden = false, int value = 10000)
    {
        return new Form1.Note(column, position, value, length, hidden);
    }
    static void Install(Form1 form, Form1.Note[] notes, bool nt)
    {
        Set(form, "K", notes);
        Set(form, "NTInput", nt);
        Call(form, "SortByVPositionInsertion");
        Call(form, "UpdatePairing");
        Call(form, "CalculateTotalNotes");
        Call(form, "EnsureChartIndex");
    }
    static ChartComboIndex Index(Form1 form) { Call(form, "EnsureChartIndex"); return (ChartComboIndex)Get(form, "chartComboIndex"); }
    static void Prefix()
    {
        var positions = new[] { 36.0, 12, 24, 24, 48, 42 };
        var index = new ChartComboIndex(positions);
        positions[1] = 100;
        Check(index.Before(12) == 0 && index.Before(12.001) == 1, "only notes strictly before the judgment line count");
        Check(index.Before(24) == 1 && index.Before(24.001) == 3, "simultaneous notes count independently after crossing");
        Check(index.Before(36) == 3 && index.Before(36.001) == 4, "long-note tail has its own scoring position");
        Check(index.Before(-1) == 0 && index.Before(100) == 6, "prefix clamps naturally before and after the chart");
        Check(new ChartComboIndex(new double[0]).Before(100) == 0, "empty chart combo is zero");
    }
    static void Rules(Form1 form)
    {
        Set(form, "LnObj", 99);
        Install(form, new[] {
            Note(Form1.niBPM, -1, 0, false, 1200000),
            Note(Form1.niA1, 12, 24), Note(Form1.niA2, 24), Note(Form1.niA3, 24, 0, true),
            Note(Form1.niA4, 42), Note(Form1.niA4, 48, 0, false, 990000),
            Note(Form1.niD1, 6), Note(Form1.niB, 10), Note(Form1.niSTOP, 8)
        }, true);
        var index = Index(form);
        Check(index.Before(24) == 1 && index.Before(24.001) == 3, "NT head is one combo and hidden notes match original statistics");
        Check(index.Before(36) == 3 && index.Before(36.001) == 4, "NT tail increments combo only when passed");
        Check(index.Before(48) == 5 && index.Before(48.001) == 6, "LNOBJ endpoints are counted once each");
        var statistics = (ToolStripButton)Get(form, "TBStatistics");
        Check(statistics.Text == "6" && index.Before(100) == 6, "combo total equals original iBMSC statistics, excluding its noncounted columns");
        Set(form, "NTInput", false);
        Check(Index(form).Before(100) == 5, "switching input mode refreshes the combo index");

        var head = Note(Form1.niA1, 12);
        var tail = Note(Form1.niA1, 36);
        head.LongNote = tail.LongNote = true;
        Install(form, new[] { Note(Form1.niBPM, -1, 0, false, 1200000), head, tail, Note(Form1.niA2, 24) }, false);
        Check(Index(form).Before(36) == 2 && Index(form).Before(36.001) == 3, "BMSE long-note endpoints follow original counting rules");
        Check(statistics.Text == "3", "BMSE original total is preserved");

        var notes = new[] { Note(Form1.niBPM, -1, 0, false, 1200000), Note(Form1.niA1, 12, 24) };
        Install(form, notes, true);
        Check(Index(form).Before(40) == 2, "original NT tail position");
        notes[1].Length = 48;
        Call(form, "UpdatePairing");
        Check(Index(form).Before(40) == 1 && Index(form).Before(61) == 2, "editing long-note length invalidates the cached tail");
        var snapshot = Index(form);
        for (int i = 0; i < 1000; i++) snapshot.Before(i / 10.0);
        Check(Object.ReferenceEquals(snapshot, Index(form)), "scrolling and seeking reuse the sorted prefix index");
    }
    static double Scroll(Form1 form, double position, int height)
    {
        double y = Math.Max(0, height * .78 - 1);
        return (height - 1 - y) / Convert.ToDouble(Get(form, "gxHeight")) - position;
    }
    static void Drawing(Form1 form, string root)
    {
        var notes = Enumerable.Range(1, 123).Select(i => Note(Form1.niA1, i)).ToList();
        notes.Insert(0, Note(Form1.niBPM, -1, 0, false, 1200000));
        Install(form, notes.ToArray(), true);
        Set(form, "gxHeight", 3.75f);
        int height = 500;
        double scroll = Scroll(form, 200, height);
        Check((int)Call(form, "ComboAtJudgmentLine", scroll, height) == 123, "combo resolves fractional zoom and judgment-line geometry");
        using (var image = new Bitmap(1000, height))
        using (var graphics = Graphics.FromImage(image))
        {
            graphics.Clear(Color.Black);
            Call(form, "DrawPlaybackLine", graphics, scroll, height, image.Width);
            int first = image.Width, count = 0;
            for (int y = 0; y < 375; y++)
            for (int x = 0; x < image.Width; x++)
            {
                var pixel = image.GetPixel(x, y);
                if (pixel.G > 100 && pixel.G > pixel.R * 1.5) { first = Math.Min(first, x); count++; }
            }
            Check(first >= 700 && first < 706 && count > 200, "Combo:123 glyphs render at the 700px anchor above the judgment line");
            Check((int)Get(form, "judgmentComboValue") == 123, "displayed value matches current prefix count");
            var cached = Get(form, "judgmentComboImage");
            Call(form, "DrawPlaybackLine", graphics, scroll, height, image.Width);
            Check(Object.ReferenceEquals(cached, Get(form, "judgmentComboImage")), "unchanged combo reuses its bitmap");
            Call(form, "DrawPlaybackLine", graphics, Scroll(form, 50.5, height), height, image.Width);
            Check((int)Get(form, "judgmentComboValue") == 50, "rewinding the viewport updates the visible count");
            graphics.Clear(Color.Black);
            Call(form, "DrawPlaybackLine", graphics, scroll, height, image.Width);
            image.Save(Path.Combine(root, "artifacts", "judgment-combo.png"));
        }
        using (var image = new Bitmap(776, height))
        using (var graphics = Graphics.FromImage(image))
        {
            graphics.Clear(Color.Black);
            Call(form, "DrawPlaybackLine", graphics, scroll, height, image.Width);
            Check((int)Get(form, "judgmentComboValue") == 123, "default-width viewport retains the count");
            image.Save(Path.Combine(root, "artifacts", "judgment-combo-narrow.png"));
        }
        Set(form, "gxHeight", 2.0f);
        Check((int)Call(form, "ComboAtJudgmentLine", Scroll(form, 70.5, height), height) == 70, "zoom changes resolve the new judgment-line position");
    }
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            Directory.CreateDirectory(Path.Combine(args[0], "artifacts"));
            Prefix();
            using (var form = new Form1())
            {
                Set(form, "spMain", new[] { (Panel)Get(form, "PMainInL"), (Panel)Get(form, "PMainIn"), (Panel)Get(form, "PMainInR") });
                Call(form, "InitializeNewBMS");
                Rules(form);
                Drawing(form, args[0]);
            }
            Console.WriteLine("PASS: " + checks + " judgment-line combo assertions");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
