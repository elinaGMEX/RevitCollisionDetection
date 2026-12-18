using System;
using System.IO;
using System.Linq;
using SectionCheck;

class ReviewRegressionTests
{
    static int checks;

    static void Check(bool value, string name)
    {
        checks++;
        if (!value)
            throw new Exception(name);
    }

    static double[][] Triangle(double z)
    {
        return new[] { new[] { 0.0, 0, z }, new[] { 2.0, 0, z }, new[] { 0.0, 2, z } };
    }

    static void Main(string[] args)
    {
        double[] a,
            b;
        Check(
            Math.Abs(TriangleDistance.Minimum(Triangle(0), Triangle(3), out a, out b) - 3) < 1e-10,
            "Parallel face distance"
        );
        Check(
            TriangleDistance.Minimum(Triangle(0), Triangle(0), out a, out b) < 1e-10,
            "Coplanar overlap"
        );
        var piercing = new[]
        {
            new[] { .25, .25, -1 },
            new[] { .25, .25, 1 },
            new[] { .75, .25, 1 },
        };
        Check(
            TriangleDistance.Minimum(Triangle(0), piercing, out a, out b) < 1e-10,
            "Edge piercing interior of triangle"
        );
        var shifted = Triangle(0).Select(p => new[] { p[0] + 4, p[1], p[2] }).ToArray();
        Check(
            Math.Abs(TriangleDistance.Minimum(Triangle(0), shifted, out a, out b) - 2) < 1e-10,
            "Separated coplanar triangles"
        );
        double gap;
        double[] radialA,
            radialB;
        Check(
            ParallelAnnuli.Minimum(5, 0, 1, 0, 2, out gap, out radialA, out radialB)
                && Math.Abs(gap - 2) < 1e-10,
            "Separated parallel circular routes"
        );
        Check(
            ParallelAnnuli.Minimum(0, 2, 3, 0, 1, out gap, out radialA, out radialB)
                && Math.Abs(gap - 1) < 1e-10,
            "Cylinder inside hollow pipe remains separated"
        );
        Check(
            ParallelAnnuli.Minimum(2, 1, 2, 1, 2, out gap, out radialA, out radialB) && gap == 0,
            "Offset annuli intersect"
        );
        Check(
            ParallelAnnuli.Minimum(0, 1, 2, 1.5, 3, out gap, out radialA, out radialB) && gap == 0,
            "Concentric annuli overlap"
        );
        var random = new Random(42);
        for (int i = 0; i < 100; i++)
        {
            double offset = random.NextDouble() * 100 + .01;
            double distance = TriangleDistance.Minimum(Triangle(0), Triangle(offset), out a, out b);
            Check(Math.Abs(distance - offset) < 1e-9, "Translated parallel surface distance " + i);
        }
        Check(
            Identity.ModelKey("same", "C:/Models/A.rvt")
                != Identity.ModelKey("same", "C:/Models/B.rvt"),
            "Save As models have distinct identities"
        );
        Check(
            Identity.ModelKey("same", "C:/Models/A.rvt")
                == Identity.ModelKey("same", @"c:\models\a.rvt"),
            "Windows path casing and separators do not change identity"
        );
        var old = new ProjectExclusionState { Model = "old" };
        old.Decisions.Add(
            new ProjectExclusionDecision
            {
                Excluded = true,
                Pair = new Exclusion
                {
                    Model = "old",
                    A = "old|host|a",
                    B = "old|host|b",
                    Reason = "reason",
                },
            }
        );
        var moved = ProjectExclusionData.Rebase(old, "old", "new");
        Check(
            moved.Model == "new" && moved.Decisions[0].Pair.A == "new|host|a" && old.Model == "old",
            "Legacy identity migration copies and rebases host keys"
        );
        string folder = args[0];
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "my-report.json"), "keep");
        for (int i = 0; i < 4; i++)
        {
            var report = new CheckReport { Section = "1" };
            string file = Path.Combine(folder, "section-1-" + report.RunId + ".json");
            File.WriteAllText(file, Json.Write(report));
            File.WriteAllText(Path.ChangeExtension(file, ".html"), "generated");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-i));
        }
        Check(
            ReportRetention.Cleanup(folder, 2, 30, "") == 2,
            "Retention limits only generated runs"
        );
        Check(
            File.Exists(Path.Combine(folder, "my-report.json"))
                && Directory.GetFiles(folder, "*.html").Length == 2,
            "Retention preserves unrelated files and removes matching HTML"
        );
        Console.WriteLine("Review regression checks passed: " + checks);
    }
}
