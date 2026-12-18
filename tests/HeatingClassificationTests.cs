using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;

class HeatingClassificationTests
{
    static int checks;

    static void Check(bool value, string message)
    {
        checks++;
        if (!value)
            throw new Exception(message);
    }

    static void Main(string[] args)
    {
        if (Environment.GetEnvironmentVariable("SECTIONCHECK_REFERENCE_ONLY") == "1")
        {
            RunPortable(args[0]);
            return;
        }
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            var path = Path.Combine(args[0], new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
        Run();
    }

    static void RunPortable(string path)
    {
        var api = Assembly.ReflectionOnlyLoadFrom(Path.Combine(path, "RevitAPI.dll"));
        var group = typeof(SectionCheck.Engine)
            .Assembly.GetType("SectionCheck.Groups")
            .GetMethod("Piping");
        foreach (
            var item in new[]
            {
                new[]
                {
                    "Autodesk.Revit.DB.MEPSystemClassification",
                    "SupplyHydronic",
                    "Отопление",
                },
                new[]
                {
                    "Autodesk.Revit.DB.MEPSystemClassification",
                    "ReturnHydronic",
                    "Отопление",
                },
                new[]
                {
                    "Autodesk.Revit.DB.Plumbing.PipeSystemType",
                    "SupplyHydronic",
                    "Отопление",
                },
                new[]
                {
                    "Autodesk.Revit.DB.Plumbing.PipeSystemType",
                    "ReturnHydronic",
                    "Отопление",
                },
                new[]
                {
                    "Autodesk.Revit.DB.MEPSystemClassification",
                    "DomesticColdWater",
                    "Водопровод",
                },
                new[]
                {
                    "Autodesk.Revit.DB.MEPSystemClassification",
                    "DomesticHotWater",
                    "Водопровод",
                },
                new[] { "Autodesk.Revit.DB.MEPSystemClassification", "Sanitary", "Канализация" },
                new[] { "Autodesk.Revit.DB.MEPSystemClassification", "Storm", "Канализация" },
            }
        )
        {
            var field = api.GetType(item[0], true).GetField(item[1]);
            Check(
                field != null && (string)group.Invoke(null, new object[] { field.Name }) == item[2],
                "Pinned API enum classification: " + item[1]
            );
        }
        Check(
            (string)group.Invoke(null, new object[] { "HydronicSupply" }) == "Отопление"
                && (string)group.Invoke(null, new object[] { "HydronicReturn" }) == "Отопление",
            "Legacy classifications"
        );
        Check(
            (string)group.Invoke(null, new object[] { "Other" }) == "Не определено"
                && (string)group.Invoke(null, new object[] { null }) == "Не определено",
            "Unknown classification"
        );
        Console.WriteLine(
            "Heating metadata checks passed: "
                + checks
                + ". The 8 API-bound ownership checks require native Revit; no runtime API is loaded in reference-only CI."
        );
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        var group = typeof(SectionCheck.Engine)
            .Assembly.GetType("SectionCheck.Groups")
            .GetMethod("Piping");
        Func<string, string> classify = value => (string)group.Invoke(null, new object[] { value });
        Check(
            classify(MEPSystemClassification.SupplyHydronic.ToString()) == "Отопление",
            "Actual Revit supply classification"
        );
        Check(
            classify(MEPSystemClassification.ReturnHydronic.ToString()) == "Отопление",
            "Actual Revit return classification"
        );
        Check(
            classify(PipeSystemType.SupplyHydronic.ToString()) == "Отопление",
            "Actual supply connector classification"
        );
        Check(
            classify(PipeSystemType.ReturnHydronic.ToString()) == "Отопление",
            "Actual return connector classification"
        );
        Check(
            classify(MEPSystemClassification.DomesticColdWater.ToString()) == "Водопровод",
            "Cold water unchanged"
        );
        Check(
            classify(MEPSystemClassification.DomesticHotWater.ToString()) == "Водопровод",
            "Hot water unchanged"
        );
        Check(
            classify(MEPSystemClassification.Sanitary.ToString()) == "Канализация",
            "Sanitary unchanged"
        );
        Check(
            classify(MEPSystemClassification.Storm.ToString()) == "Канализация",
            "Storm unchanged"
        );
        Check(
            classify("HydronicSupply") == "Отопление" && classify("HydronicReturn") == "Отопление",
            "Legacy strings retained"
        );
        Check(
            classify("Other") == "Не определено" && classify(null) == "Не определено",
            "Unknown classification remains unverified"
        );
        Check(
            SectionCheck.AssemblyMembership.PipingGroup(
                0,
                new[] { Domain.DomainPiping, Domain.DomainPiping },
                new[] { "Отопление", "Отопление" }
            ) == "Отопление",
            "Connectorless radiator component inherits the unambiguous piping owner group"
        );
        Check(
            SectionCheck.AssemblyMembership.PipingGroup(
                1,
                new[] { Domain.DomainPiping },
                new[] { "Отопление" }
            ) == null,
            "Own physical ports prevent blind parent reclassification"
        );
        Check(
            SectionCheck.AssemblyMembership.PipingGroup(0, new Domain[0], new[] { "Отопление" })
                == null,
            "No parent ports is not evidence of heating"
        );
        Check(
            SectionCheck.AssemblyMembership.PipingGroup(
                0,
                new[] { Domain.DomainPiping, Domain.DomainHvac },
                new[] { "Отопление" }
            ) == null,
            "Mixed air and water equipment does not reclassify air components as heating"
        );
        Check(
            SectionCheck.AssemblyMembership.PipingGroup(
                0,
                new[] { Domain.DomainPiping },
                new[] { "Отопление", "Водопровод" }
            ) == null,
            "Ambiguous parent systems remain separate"
        );
        Check(
            SectionCheck.AssemblyMembership.PipingGroup(
                0,
                new[] { Domain.DomainHvac },
                new[] { "Отопление" }
            ) == null,
            "HVAC-only parent cannot imply heating"
        );
        Check(
            SectionCheck.AssemblyMembership.PipingGroup(
                0,
                new[] { Domain.DomainPiping },
                new[] { "Не определено" }
            ) == null,
            "Unknown parent classification stays unknown"
        );
        Check(
            SectionCheck.AssemblyMembership.Root(null) == null
                && !SectionCheck.AssemblyMembership.CanContainMepAssembly(null)
                && !SectionCheck.AssemblyMembership.CanOwnInterface(null),
            "Missing owner cannot create an assembly relationship"
        );
        Console.WriteLine("Heating classification checks passed: " + checks);
    }
}
