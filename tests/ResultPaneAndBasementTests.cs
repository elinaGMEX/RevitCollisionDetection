using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using SectionCheck;

class ResultPaneAndBasementTests
{
    static int checks;

    static void Check(bool pass, string name)
    {
        checks++;
        if (!pass)
            throw new Exception(name);
    }

    static void Reject(Action action, string name)
    {
        bool rejected = false;
        try
        {
            action();
        }
        catch (InvalidOperationException)
        {
            rejected = true;
        }
        Check(rejected, name);
    }

    [STAThread]
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            var path = Path.Combine(args[0], new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
        Run();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        using (var split = new SplitContainer { Panel1MinSize = 0, Panel2MinSize = 0 })
        {
            foreach (
                var size in new[]
                {
                    new Size(1280, 900),
                    new Size(1920, 1080),
                    new Size(680, 430),
                    new Size(300, 210),
                    new Size(202, 100),
                    new Size(6, 6),
                    new Size(1, 1),
                    new Size(2560, 1800),
                }
            )
            foreach (bool stacked in new[] { false, true })
            foreach (var border in new[] { BorderStyle.None, BorderStyle.Fixed3D })
            {
                split.BorderStyle = border;
                split.Size = size;
                ResultPaneLayout.Apply(split, stacked);
                int span =
                    split.Orientation == Orientation.Horizontal
                        ? split.ClientSize.Height
                        : split.ClientSize.Width;
                Check(
                    span <= split.SplitterWidth
                        || split.SplitterDistance >= split.Panel1MinSize
                            && split.SplitterDistance
                                <= span - split.SplitterWidth - split.Panel2MinSize,
                    "Legal splitter across shrinking, border and orientation: "
                        + size
                        + " / "
                        + stacked
                        + " / "
                        + border
                );
            }
            split.Size = new Size(680, 430);
            split.Panel2Collapsed = true;
            ResultPaneLayout.Apply(split, true);
            Check(split.Panel2Collapsed, "Hidden card remains hidden during resize");
            split.Panel2Collapsed = false;
            ResultPaneLayout.Apply(split, true);
            Check(split.Orientation == Orientation.Horizontal, "Card can reopen in stacked layout");
            for (int i = 0; i < 20; i++)
            {
                split.Size = new Size(680, 430);
                ResultPaneLayout.Apply(split, true);
                split.Size = new Size(2560, 1800);
                ResultPaneLayout.Apply(split, false);
            }
            Check(
                split.Orientation == Orientation.Vertical,
                "Repeated small/large screen transitions do not crash"
            );
        }
        Check(
            FloorHeights.Upper(-3050, 0, true, 300) == -300,
            "Basement ends at slab underside -0.300 m"
        );
        Check(
            FloorHeights.Upper(0, 3300, false, 300) == 3300,
            "Other floors keep their full story height"
        );
        Check(
            FloorHeights.Upper(-6100, -3050, true, 300) == -3350,
            "Lower basement follows its own next floor"
        );
        Check(
            !FloorHeights.Upper(-3050, null, true, 300).HasValue,
            "Missing upper level is not silently invented"
        );
        Reject(
            () => FloorHeights.Upper(-200, 0, true, 300),
            "Ceiling below basement level is rejected"
        );
        var floor = new FloorChoice
        {
            IsBasement = true,
            MinZMm = -3050,
            MaxZMm = -300,
        };
        var clipped = FloorHeights.ClipManual(-5000, 0, floor);
        Check(
            clipped.SequenceEqual(new[] { -3050d, -300d }),
            "Manual contour cannot bypass basement height limits"
        );
        Check(
            FloorHeights.ClipManual(-2500, -500, floor).SequenceEqual(new[] { -2500d, -500d }),
            "Smaller manual volume remains smaller"
        );
        Reject(
            () => FloorHeights.ClipManual(-200, 0, floor),
            "Manual scope entirely above the ceiling is rejected"
        );
        floor.IsBasement = false;
        Check(
            FloorHeights.ClipManual(-5000, 0, floor).SequenceEqual(new[] { -5000d, 0d }),
            "Other manual floor scopes remain unchanged"
        );
        var settings = Json.Read<Settings>("{}");
        Check(
            settings.BasementCeilingOffsetMm == 300,
            "Old settings receive the new 300 mm default"
        );
        var signature = typeof(Engine)
            .Assembly.GetType("SectionCheck.CheckSignature")
            .GetMethod("For");
        string first = (string)signature.Invoke(null, new object[] { settings });
        settings.BasementCeilingOffsetMm = 400;
        Check(
            (string)signature.Invoke(null, new object[] { settings }) != first,
            "Changed ceiling invalidates previous calculation signature"
        );
        Console.WriteLine("Result pane and basement checks passed: " + checks);
    }
}
