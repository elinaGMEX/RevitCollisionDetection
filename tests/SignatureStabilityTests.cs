using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using SectionCheck;

class SignatureStabilityTests
{
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            var p = Path.Combine(args[0], new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(p) ? Assembly.LoadFrom(p) : null;
        };
        Run(args[1]);
    }

    static readonly List<object> results = new List<object>();

    static void Check(string id, bool value)
    {
        results.Add(
            new
            {
                Id = id,
                Expected = true,
                Actual = value,
                Outcome = value ? "PASS" : "FAIL",
            }
        );
        if (!value)
            Environment.ExitCode = 1;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run(string folder)
    {
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "minimal-rule.json");
        File.WriteAllText(
            file,
            "{\"GridBoundaryRules\":[{\"Model\":\"test\",\"Section\":\"11\",\"BoundaryAxes\":[\"1/11\",\"В/11\",\"А/11\",\"2/11\",\"Б/11\"]}]}"
        );
        var settings = Settings.Load(file);
        var method = typeof(Engine)
            .Assembly.GetType("SectionCheck.CheckSignature")
            .GetMethod("For");
        Func<Settings, string> signature = s => (string)method.Invoke(null, new object[] { s });
        var first = signature(settings);
        bool stable = true;
        for (int i = 0; i < 200; i++)
            stable &= signature(settings) == first;
        Check("unchanged_loaded_grid_rules_have_stable_signature", stable);
        Check("fresh_load_has_identical_signature", signature(Settings.Load(file)) == first);
        File.WriteAllText(file, Json.Write(settings));
        Check(
            "settings_roundtrip_has_identical_signature",
            signature(Settings.Load(file)) == first
        );
        var canonical = typeof(Engine)
            .Assembly.GetType("SectionCheck.CanonicalJson")
            .GetMethod("Write");
        Func<object, string> write = v => (string)canonical.Invoke(null, new[] { v });
        Check(
            "object_key_order_is_canonical",
            write(Json.Read<object>("{\"z\":{\"b\":2,\"a\":1},\"a\":[3,2,1]}"))
                == write(Json.Read<object>("{\"a\":[3,2,1],\"z\":{\"a\":1,\"b\":2}}"))
        );
        Check("array_order_is_preserved", write(new[] { 1, 2, 3 }) != write(new[] { 3, 2, 1 }));
        settings.GridBoundaryRules[0].BoundaryAxes[0] = "99/11";
        Check("actual_axis_rule_change_changes_signature", signature(settings) != first);
        var json = Json.Write(results);
        File.WriteAllText(Path.Combine(folder, "signature-stability-results.json"), json);
        Console.WriteLine(json);
    }
}
