using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using SectionCheck;

class PresentationTests
{
    static int checks;

    static void Assert(bool ok, string label)
    {
        checks++;
        if (!ok)
            throw new Exception(label);
    }

    static Issue Pair(string a, string b)
    {
        return new Issue
        {
            Key = Identity.Pair("a", "b"),
            A = new ElementInfo { Key = "a", Group = a },
            B = new ElementInfo { Key = "b", Group = b },
            Kind = "Физическое пересечение",
            Sections = new[] { "11" },
            Floors = new[] { "Подвал" },
        };
    }

    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            var file = Path.Combine(args[0], new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(file) ? Assembly.LoadFrom(file) : null;
        };
        Run();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        foreach (
            var test in new[]
            {
                new[] { "Канализация", "Воздуховоды", "ОВ" },
                new[] { "Канализация", "Кабельные лотки", "ЭО" },
                new[] { "Водопровод", "Кабельные лотки", "ВК" },
                new[] { "Водопровод", "Канализация", "ВК" },
                new[] { "Водопровод", "Воздуховоды", "ВК" },
                new[] { "Отопление", "Воздуховоды", "ОВ" },
                new[] { "Отопление", "Кабельные лотки", "ОВ" },
                new[] { "Водопровод", "Отопление", "" },
                new[] { "Канализация", "Канализация", "ВК" },
                new[] { "Водопровод", "Водопровод", "ВК" },
                new[] { "Отопление", "Отопление", "ОВ" },
                new[] { "Воздуховоды", "Воздуховоды", "ОВ" },
                new[] { "Кабельные лотки", "Кабельные лотки", "ЭО" },
            }
        )
        {
            Assert(
                CollisionPresentation.DefaultAssignee(Pair(test[0], test[1])) == test[2],
                "Default " + test[0] + test[1]
            );
            Assert(
                CollisionPresentation.DefaultAssignee(Pair(test[1], test[0])) == test[2],
                "Reverse default"
            );
        }
        var report = new CheckReport { Model = "test" };
        var first = Pair("Водопровод", "Кабельные лотки");
        report.Remaining.Add(first);
        var reverse = Pair("Кабельные лотки", "Водопровод");
        reverse.A.Key = "b";
        reverse.B.Key = "a";
        reverse.Kind = "Пересечение изоляции";
        reverse.Sections = new[] { "12" };
        report.Remaining.Add(reverse);
        report.Unverified.Add(Pair("Водопровод", "Кабельные лотки"));
        var rows = CollisionPresentation.Rows(report, "ЭО");
        Assert(rows.Count == 1, "One row for reversed duplicate pair and diagnostic");
        Assert(
            rows[0].Result == "Коллизия" && rows[0].HasUnverified,
            "Do not hide incomplete verification"
        );
        Assert(rows[0].Issue.Kind.Contains("изоляции"), "Keep all collision kinds");
        Assert(
            rows[0].Issue.Sections.SequenceEqual(new[] { "11", "12" }),
            "Keep all section memberships"
        );
        Assert(first.Sections.Length == 1, "Presentation does not mutate source evidence");
        Assert(
            CollisionPresentation.Rows(report, "ВК").Count == 1
                && CollisionPresentation.Rows(report, "ОВ").Count == 0,
            "Only relevant specialist tabs"
        );
        report.Remaining.Add(
            new Issue
            {
                Key = "third",
                A = new ElementInfo { Key = "c", Group = "Водопровод" },
                B = new ElementInfo { Key = "d", Group = "Канализация" },
            }
        );
        Assert(
            CollisionPresentation.Rows(report, "ЭО").Count == 1,
            "EO excludes unrelated water sewer"
        );
        Assert(
            CollisionPresentation.CategoryName(4, "ЭО") == "Водопровод — лотки ЭО",
            "EO water category is specific"
        );
        Assert(
            CollisionPresentation.CategoryName(5, "ВК").Contains("канализация"),
            "VK heating category is specific"
        );
        var settings = new Settings();
        CollisionNotes.Apply(report, settings);
        Assert(first.Assignee == "ВК", "Default applied on new run");
        settings.CollisionNotes.Add(
            new CollisionNote
            {
                Model = "test",
                Key = first.Key,
                Assignee = "ЭО",
            }
        );
        CollisionNotes.Apply(report, settings);
        Assert(
            report.Remaining.Take(2).All(i => i.Assignee == "ЭО")
                && report.Unverified[0].Assignee == "ЭО",
            "One assignment reaches all copies"
        );
        settings.CollisionNotes[0].Assignee = "";
        CollisionNotes.Apply(report, settings);
        Assert(first.Assignee == "", "Manual blank remains blank");
        Assert(SystemPairs.All.Length == 20, "Only engineering and evacuation pairs");
        Assert(
            !SystemPairs.All.Any(p => p.Contains("дверей") || p.Contains("обслуживания")),
            "Removed zone types are not checked"
        );
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(
                file,
                "{\"EnabledPairs\":[\"Водопровод — Зоны открывания дверей\",\"Водопровод — Пути эвакуации\"],\"ZoneFamilies\":[{\"Family\":\"old\",\"Group\":\"Зоны обслуживания\"}]}"
            );
            var migrated = Settings.Load(file);
            Assert(
                SystemPairs.Selected(migrated).SequenceEqual(SystemPairs.All)
                    && migrated.ZoneFamilies.Count == 0,
                "Legacy pair selection is ignored; removed zones migrate safely"
            );
        }
        finally
        {
            File.Delete(file);
        }
        Assert(
            CollisionPresentation.Categories("Все").SequenceEqual(Enumerable.Range(0, 10)),
            "All categories remain present without results"
        );
        Assert(
            CollisionPresentation.Categories("ВК").SequenceEqual(new[] { 0, 1, 2, 4, 5, 8, 9 }),
            "VK includes all relevant empty categories"
        );
        Assert(
            CollisionPresentation.Categories("ОВ").SequenceEqual(new[] { 2, 3, 4, 5, 7, 8, 9 }),
            "OV includes all relevant empty categories"
        );
        Assert(
            CollisionPresentation.Categories("ЭО").SequenceEqual(new[] { 1, 3, 4, 5, 6, 8, 9 }),
            "EO includes all relevant empty categories"
        );
        foreach (var tab in Specialists.Names)
        {
            Assert(
                CollisionPresentation.Categories(tab).Contains(8),
                "Evacuation always visible " + tab
            );
            Assert(
                CollisionPresentation.Rows(new CheckReport(), tab).Count == 0
                    && CollisionPresentation.Categories(tab).Length > 0,
                "Empty result retains headers " + tab
            );
        }
        CollisionNotes.Assign(report, settings, first, "ОВ");
        Assert(
            report.Remaining.Take(2).All(i => i.Assignee == "ОВ")
                && report.Unverified[0].Assignee == "ОВ",
            "Editable assignee reaches original report and duplicates"
        );
        var folder = Path.Combine(
            Path.GetTempPath(),
            "gmex-readable-report-" + Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(folder);
        try
        {
            var config = Path.Combine(folder, "settings.json");
            File.WriteAllText(config, Json.Write(settings));
            var restored = Settings.Load(config);
            CollisionNotes.Apply(report, restored);
            Assert(first.Assignee == "ОВ", "Assignment survives settings reload");
            first.A.System = "Т21 <отопление>";
            first.B.System = "ЭО & лотки";
            report.Section = "11";
            var path = Reporting.Save(report, folder);
            var html = File.ReadAllText(path);
            Assert(
                html.Contains("Кто исправляет") && html.Contains("<strong>ОВ</strong>"),
                "HTML shows selected department"
            );
            Assert(
                html.Contains("Т21 &lt;отопление&gt;") && html.Contains("ЭО &amp; лотки"),
                "HTML shows escaped system names"
            );
            Assert(
                html.Contains("ID " + first.A.Id)
                    && !html.Contains("<th>Координаты, мм</th>")
                    && !html.Contains("<th>Глубина, мм</th>"),
                "Compact collision columns retain IDs"
            );
            Assert(first.Reason == null, "Report rendering does not modify evidence");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
        var numbered = new CheckReport { Model = "numbers" };
        var unrelated = Pair("Канализация", "Канализация");
        unrelated.A.Key = "sewer1";
        unrelated.B.Key = "sewer2";
        numbered.Remaining.Add(unrelated);
        var shared = Pair("Отопление", "Водопровод");
        numbered.Remaining.Add(shared);
        var mirrored = Json.Read<Issue>(Json.Write(shared));
        mirrored.A = shared.B;
        mirrored.B = shared.A;
        numbered.Remaining.Add(mirrored);
        var all = CollisionPresentation.Rows(numbered, "Все");
        int sharedNumber = all.Single(r => r.Issue.A.Key == shared.A.Key).Issue.Number;
        Assert(
            all.Count == 2 && all.Select(r => r.Issue.Number).Distinct().Count() == 2,
            "One unique number per unordered collision pair"
        );
        Assert(
            CollisionPresentation
                .Rows(numbered, "ВК")
                .Single(r => r.Issue.A.Key == shared.A.Key)
                .Issue.Number == sharedNumber
                && CollisionPresentation.Rows(numbered, "ОВ").Single().Issue.Number == sharedNumber,
            "Same collision number across specialist tabs"
        );
        var filtered = UxResults.ExportView(
            numbered,
            CollisionPresentation.Rows(numbered, "ОВ"),
            "ОВ"
        );
        Assert(
            CollisionPresentation.Rows(filtered, "Все").Single().Issue.Number == sharedNumber,
            "Filtered export preserves original number instead of restarting at one"
        );
        Assert(sharedNumber == 2, "Fixture verifies non-first collision number");
        var restoredNumbers = Json.Read<CheckReport>(Json.Write(filtered));
        Assert(
            CollisionPresentation.Rows(restoredNumbers, "Все").Single().Issue.Number
                == sharedNumber,
            "Saved report retains collision number"
        );
        Console.WriteLine("Presentation checks passed: " + checks);
    }
}
