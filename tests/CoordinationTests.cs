using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using SectionCheck;

class CoordinationTests
{
    static int checks;

    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (sender, e) =>
        {
            string path = Path.Combine(args[0], new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
        Run();
    }

    static void Assert(bool condition, string name)
    {
        checks++;
        if (!condition)
            throw new Exception(name);
    }

    static Issue Pair(string a, string b)
    {
        return new Issue
        {
            Key = "pair",
            Kind = "Физическое пересечение",
            A = new ElementInfo { Group = a, Key = "a" },
            B = new ElementInfo { Group = b, Key = "b" },
        };
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        var settings = new Settings();
        Assert(SectionAxisNames.Number("1/11", settings) == "11", "Section number follows slash");
        Assert(
            SectionAxisNames.Number("1/11c", settings) == "11"
                && SectionAxisNames.Number("1/11с", settings) == "11",
            "Section suffix accepts Latin and Cyrillic c"
        );
        Assert(
            SectionAxisNames.Number("1/111", settings) == "111"
                && SectionAxisNames.Number("1/11A", settings) == null,
            "Section token is exact, unrelated suffix is rejected"
        );
        Assert(
            SectionAxisNames.Number("С11/1", settings) == null,
            "Legacy section prefixes cannot pollute after-slash bounds"
        );
        settings.SectionNumberAfterSlash = false;
        Assert(
            SectionAxisNames.Number("С11/А", settings) == "11",
            "Legacy section naming is configurable"
        );
        settings.SectionNumberAfterSlash = true;
        Assert(SystemPairs.All.Length == 20, "20 supported pairs");
        Assert(SystemPairs.All.Distinct().Count() == 20, "No duplicate pairs");
        Assert(SystemPairs.Group("Кабельные лотки", "Кабельные лотки") != null, "Tray self-check");
        Assert(SystemPairs.Group("Воздуховоды", "Воздуховоды") != null, "Duct self-check");
        foreach (var zone in new[] { "Пути эвакуации" })
        foreach (
            var group in new[]
            {
                "Водопровод",
                "Канализация",
                "Отопление",
                "Воздуховоды",
                "Кабельные лотки",
            }
        )
            Assert(
                SystemPairs.Group(zone, group) != null,
                "Engineering versus zone " + zone + group
            );
        settings.EnabledPairs = new List<string> { "Канализация — Канализация" };
        Assert(
            SystemPairs.Selected(settings).Length == 1
                && SystemPairs.GroupsIn(settings).SequenceEqual(new[] { "Канализация" }),
            "Explicit pair selection and required groups"
        );
        settings.EnabledPairs = new List<string>();
        Assert(SystemPairs.Selected(settings).Length == 0, "Empty selection is not all pairs");
        settings.EnabledPairs = null;
        Assert(
            SystemPairs.Selected(settings).Length == 20,
            "Legacy settings select all supported pairs"
        );
        var shared = Pair("Водопровод", "Отопление");
        Assert(
            Specialists.Includes(shared, "ВК")
                && Specialists.Includes(shared, "ОВ")
                && !Specialists.Includes(shared, "ЭО"),
            "Shared clash reaches both disciplines only"
        );
        Assert(
            Specialists.Includes(Pair("Кабельные лотки", "Воздуховоды"), "ЭО"),
            "Electrical specialist sees own tray"
        );
        var report = new CheckReport
        {
            Section = "1",
            Model = "model",
            ScopeConfirmed = true,
        };
        Assert(
            ResultLabels.State(null, 0, 0, true) == "Проверка не выполнена",
            "Not run is not no clashes"
        );
        Assert(
            ResultLabels.State(report, 0, 0, true) == "Пересечений нет",
            "Verified clear result"
        );
        Assert(
            ResultLabels.State(report, 0, 0, false) != "Пересечений нет",
            "Disabled pairs are not verified clear"
        );
        report.Limitations.Add("Missing link");
        Assert(
            ResultLabels.State(report, 0, 0, true) != "Пересечений нет",
            "Missing link prevents verified clear"
        );
        report.Limitations.Clear();
        report.ScopeConfirmed = false;
        Assert(
            ResultLabels.State(report, 0, 0, true) != "Пересечений нет",
            "Missing scope prevents verified clear"
        );
        report.ScopeConfirmed = true;
        Assert(
            ResultLabels.State(report, 0, 1, true) != "Пересечений нет",
            "Unverified pair prevents verified clear"
        );
        report.Remaining.Add(shared);
        settings.CollisionNotes.Add(
            new CollisionNote
            {
                Model = "model",
                Key = "pair",
                Status = "Устранена",
                Assignee = "ВК",
                Comment = "Согласовано исправление",
            }
        );
        CollisionNotes.Apply(report, settings);
        Assert(
            report.Remaining.Count == 1
                && shared.WorkflowStatus == "Устранена"
                && shared.Comment.Contains("Согласовано"),
            "Manual workflow cannot remove a geometric clash"
        );
        var repeated = new CheckReport
        {
            Model = "model",
            Remaining = new List<Issue> { Pair("Водопровод", "Отопление") },
        };
        CollisionNotes.Apply(repeated, settings);
        Assert(
            repeated.Remaining[0].Assignee == "ВК"
                && repeated.Remaining[0].WorkflowStatus == "Устранена",
            "Notes survive a fresh check"
        );
        repeated.Model = "another-model";
        CollisionNotes.Apply(repeated, settings);
        Assert(repeated.Remaining[0].WorkflowStatus == "Новая", "Notes are isolated by model");
        var diagnostic = new CheckReport
        {
            ScopeConfirmed = true,
            CheckedPairs = new[] { "Водопровод — Водопровод" },
            Unverified = new List<Issue>
            {
                new Issue
                {
                    A = new ElementInfo { Group = "Не определено" },
                    Kind = "Не проверено",
                },
            },
        };
        var category = typeof(ResultLabels).GetMethod(
            "Category",
            BindingFlags.NonPublic | BindingFlags.Static
        );
        Assert(
            !((string)category.Invoke(null, new object[] { diagnostic, 9, "Все" })).Contains(
                "пары отключены"
            ),
            "Unclassified geometry diagnostics are not mislabeled as disabled pairs"
        );
        var restored = Json.Read<Settings>(Json.Write(settings));
        Assert(
            restored.CollisionNotes[0].Comment == "Согласовано исправление"
                && !restored.CheckInsulation
                && restored.MinimumClearanceMm == 0,
            "Config preserves Cyrillic and safe optional defaults"
        );
        Console.WriteLine(
            "Coordination business checks passed: "
                + checks
                + ". Native Solid checks require Revit."
        );
    }
}
