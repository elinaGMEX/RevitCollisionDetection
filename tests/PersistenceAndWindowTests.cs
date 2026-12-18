using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using SectionCheck;

class PersistenceAndWindowTests
{
    static int checks;

    static void Check(bool pass, string name)
    {
        checks++;
        if (!pass)
            throw new Exception(name);
    }

    static Issue Pair()
    {
        return new Issue
        {
            Key = Identity.Pair("model|host|element-a", "link-model|host/link-uid|element-b"),
            A = new ElementInfo { Key = "model|host|element-a" },
            B = new ElementInfo { Key = "link-model|host/link-uid|element-b" },
            Sections = new[] { "11" },
            Group = "Водопровод — Канализация",
        };
    }

    static CheckReport Report(string context)
    {
        var r = new CheckReport
        {
            Model = "host-model",
            Section = "11",
            SourceContext = context,
        };
        r.Remaining.Add(Pair());
        return r;
    }

    static void ProgressThread()
    {
        var type = typeof(Settings).Assembly.GetType("SectionCheck.CheckProgress");
        var progress = Activator.CreateInstance(
            type,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null,
            new object[] { new Rectangle(0, 0, 1280, 720) },
            null
        );
        try
        {
            var worker = (System.Threading.Thread)
                type.GetField("thread", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(progress);
            Check(
                worker.ManagedThreadId != System.Threading.Thread.CurrentThread.ManagedThreadId
                    && worker.GetApartmentState() == System.Threading.ApartmentState.STA,
                "Progress owns an independent STA message loop"
            );
            var form = (System.Windows.Forms.Form)
                type.GetField("form", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(progress);
            form.Invoke(
                new Action(() =>
                    form.Controls.OfType<System.Windows.Forms.Button>().Single().PerformClick()
                )
            );
            Check(
                (bool)type.GetProperty("Cancelled").GetValue(progress, null),
                "Progress cancellation crosses thread boundary"
            );
        }
        finally
        {
            ((IDisposable)progress).Dispose();
        }
    }

    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            string path = Path.Combine(args[0], new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
        ProgressThread();
        Run(args);
    }

    static void Run(string[] args)
    {
        if (args.Length == 3)
        {
            var settings = Settings.Load(args[2]);
            var report = Report("different-session-local-file-and-links");
            Check(
                UxExclusions.Rows(report, settings.Exclusions).Count == 0,
                "Fresh process restores exclusion after context change"
            );
            Check(
                settings.Exclusions.Single().Reason == "Согласовано",
                "Fresh process retains reason"
            );
            Console.WriteLine("CHILD PASS");
            return;
        }
        string folder = Path.Combine(args[1], Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "settings.json");
        var settingsBefore = new Settings();
        UxExclusions.Add(settingsBefore, Report("original-session"), Pair(), "Согласовано");
        StateStore.SaveSettings(file, settingsBefore);
        var start = new ProcessStartInfo(
            Assembly.GetExecutingAssembly().Location,
            "\"" + args[0] + "\" --child \"" + file + "\""
        )
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using (var child = Process.Start(start))
        {
            string output = child.StandardOutput.ReadToEnd(),
                error = child.StandardError.ReadToEnd();
            child.WaitForExit();
            Check(
                child.ExitCode == 0 && output.Contains("CHILD PASS"),
                "Exclusion survives actual process restart: " + error
            );
        }
        var preferred = new Size(1280, 900);
        var small = new Rectangle(0, 0, 1366, 728);
        var large = new Rectangle(0, 0, 5120, 2784);
        var left = new Rectangle(-1920, -200, 1920, 1040);
        foreach (float dpi in new[] { 96F, 120F, 144F, 192F, 288F })
        foreach (var area in new[] { small, large, left })
        {
            float scale = WindowGeometry.Scale(dpi);
            var fit = WindowGeometry.Fit(preferred, area, scale, new Point(9000, 9000), false);
            Check(area.Contains(fit), "Window fits the active screen at " + dpi + " dpi");
        }
        var clipped = WindowGeometry.Fit(preferred, small, 1F, Point.Empty, true);
        var restored = WindowGeometry.Fit(preferred, large, 2F, Point.Empty, true);
        Check(clipped.Height < preferred.Height, "Small screen clamps window");
        Check(
            restored.Size == new Size(2560, 1800),
            "Large screen restores logical preferred size at 200 percent"
        );
        Check(preferred == new Size(1280, 900), "Small screen did not overwrite preferred size");
        foreach (float dpi in new[] { 96F, 120F, 144F, 192F })
        {
            float scale = WindowGeometry.Scale(dpi);
            Check(
                WindowGeometry.Logical(
                    WindowGeometry.Fit(preferred, large, scale, Point.Empty, true).Size,
                    scale
                ) == preferred,
                "DPI scaling roundtrip has no cumulative shrinkage: " + dpi
            );
        }
        Check(
            WindowGeometry.Scale(Single.NaN) == 1F && WindowGeometry.Scale(0) == 1F,
            "Invalid DPI falls back safely"
        );
        Console.WriteLine("Persistence and window geometry checks passed: " + checks);
    }
}
