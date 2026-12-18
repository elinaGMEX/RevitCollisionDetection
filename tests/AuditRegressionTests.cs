using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using SectionCheck;

class AuditRegressionTests
{
    static int count;
    static string folder;

    static void Check(bool ok, string label)
    {
        count++;
        if (!ok)
            throw new Exception(label);
    }

    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            var p = Path.Combine(args[0], new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(p) ? Assembly.LoadFrom(p) : null;
        };
        folder = args[1];
        Directory.CreateDirectory(folder);
        Run();
    }

    static bool Reject(string text)
    {
        var p = Path.Combine(folder, "invalid.json");
        File.WriteAllText(p, text);
        try
        {
            Settings.Load(p);
            return false;
        }
        catch
        {
            return true;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        foreach (
            var field in typeof(Settings).GetFields().Where(f => f.FieldType == typeof(double))
        )
        foreach (var value in new[] { "NaN", "Infinity", "-Infinity" })
            Check(Reject("{\"" + field.Name + "\":\"" + value + "\"}"), field.Name + value);
        Check(Reject("{\"SchemaVersion\":2}"), "Unsupported schema");
        Check(Reject("{\"TrayJointProfiles\":null}"), "Null joint profiles");
        Check(Reject("{\"TrayJointProfiles\":[{}]}"), "Incomplete joint profile");
        foreach (var bounds in new[] { "[10,10,\"NaN\"]", "[10,10,6000]", "[10,10,0]" })
            Check(
                Reject(
                    "{\"TrayJointProfiles\":[{\"Key\":\"test\",\"GeometryHash\":\"test\",\"Evidence\":\"test\",\"Ports\":[{\"PortKey\":\"test\",\"MinMm\":[0,0,0],\"MaxMm\":"
                        + bounds
                        + ",\"Alignment\":[1,-1,-1]}]}]}"
                ),
                "Invalid profile bounds " + bounds
            );
        Check(Reject("{\"ExpectedLinks\":[\" \"]}"), "Blank source manifest entry");
        Check(Reject("{\"SourceRoleFiles\":null}"), "Null role assignments");
        Check(
            Reject("{\"SourceRoleFiles\":{\"ОВ10\":\"model.rvt\"}}"),
            "Unknown source role rejected"
        );
        Check(Reject("{\"SourceRoleFiles\":{\"ОВ1\":null}}"), "Null source filename rejected");
        foreach (
            var name in new[]
            {
                "Scopes",
                "Exclusions",
                "ZoneFamilies",
                "CollisionNotes",
                "RequiredGroups",
                "ExpectedLinks",
            }
        )
            Check(Reject("{\"" + name + "\":null}"), name + " null");
        Check(
            Reject(
                "{\"Scopes\":[{\"MinZMm\":0,\"MaxZMm\":10,\"PolygonMm\":[[0,0],[1,0],[1,\"NaN\"]]}]}"
            ),
            "Polygon NaN"
        );
        var type = typeof(Engine).Assembly.GetType("SectionCheck.Validation");
        var method = type.GetMethod("SamePolygon");
        var square = new[]
        {
            new[] { 0d, 0d },
            new[] { 1d, 0d },
            new[] { 1d, 1d },
            new[] { 0d, 1d },
        };
        Check(
            (bool)
                method.Invoke(
                    null,
                    new object[] { square, new[] { square[2], square[1], square[0], square[3] } }
                ),
            "Same polygon reversed and rotated"
        );
        Check(
            !(bool)
                method.Invoke(
                    null,
                    new object[]
                    {
                        square,
                        new[] { new[] { .1, 0d }, square[1], square[2], square[3] },
                    }
                ),
            "Same bbox is not same polygon"
        );
        var signature = typeof(Engine)
            .Assembly.GetType("SectionCheck.CheckSignature")
            .GetMethod("For");
        var settings = new Settings();
        var before = (string)signature.Invoke(null, new object[] { settings });
        settings.ContactToleranceMm *= 2;
        Check(
            before != (string)signature.Invoke(null, new object[] { settings }),
            "Tolerance affects signature"
        );
        string state = Path.Combine(folder, "atomic.json");
        StateStore.Write(state, "first");
        string fingerprint = StateStore.Fingerprint(state);
        StateStore.Write(state, "second", fingerprint, true);
        Check(
            File.ReadAllText(state) == "second" && File.ReadAllText(state + ".bak") == "first",
            "Atomic replacement preserves backup"
        );
        bool blocked = false;
        try
        {
            StateStore.Write(state, "stale", fingerprint, true);
        }
        catch (IOException)
        {
            blocked = true;
        }
        Check(blocked && File.ReadAllText(state) == "second", "Stale writer cannot overwrite");
        using (
            var held = new FileStream(
                state + ".lock",
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.None
            )
        )
        {
            blocked = false;
            try
            {
                StateStore.Write(state, "conflict");
            }
            catch (IOException)
            {
                blocked = true;
            }
            Check(
                blocked && File.ReadAllText(state) == "second",
                "Concurrent writer preserves current content"
            );
        }
        string config = Path.Combine(folder, "settings.json");
        File.WriteAllText(config, Json.Write(new Settings()));
        var left = Settings.Load(config);
        var right = Settings.Load(config);
        left.MinimumClearanceMm = 10;
        StateStore.SaveSettings(config, left);
        right.MinimumClearanceMm = 20;
        blocked = false;
        try
        {
            StateStore.SaveSettings(config, right);
        }
        catch (IOException)
        {
            blocked = true;
        }
        Check(
            blocked && Settings.Load(config).MinimumClearanceMm == 10,
            "Settings conflict is detected"
        );
        Check(
            !File.ReadAllText(config).Contains("LoadedFingerprint"),
            "Fingerprint is not serialized"
        );
        Console.WriteLine("Audit regression checks passed: " + count);
    }
}
