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
