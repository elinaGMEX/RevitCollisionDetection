using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using SectionCheck;

class UxReleaseTests
{
    static int count;

    static void Check(bool value, string name)
    {
        count++;
        if (!value)
            throw new Exception(name);
    }

    static Issue Pair(string key, int first, int second)
    {
        return new Issue
        {
            Key = Identity.Pair(key + "a", key + "b"),
            A = new ElementInfo
            {
                Key = key + "a",
                Id = first,
                Group = "Канализация",
                Name = "Труба ХЕМКОР",
                System = "К1",
                File = "VK.rvt",
            },
            B = new ElementInfo
            {
                Key = key + "b",
                Id = second,
                Group = "Кабельные лотки",
                Name = "Лоток",
                File = "EO.rvt",
            },
            Sections = new[] { "9" },
            Floors = new[] { "Подвал" },
            WorkflowStatus = "Новая",
            Assignee = "ЭО",
            Kind = "Физическое пересечение",
        };
    }

    static CheckReport Report()
    {
        return new CheckReport
        {
            Model = "model",
            Section = "9",
            SourceContext = "sources",
            ScopeConfirmed = true,
            CheckMode = "same",
            SelectedSections = new List<string> { "9" },
            SelectedFloors = new List<FloorChoice>
            {
                new FloorChoice { Key = "basement", Name = "Подвал" },
            },
            Status = "Проверка неполная",
        };
    }

    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            var p = Path.Combine(args[0], new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(p) ? Assembly.LoadFrom(p) : null;
        };
        Run();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        var current = Report();
        var pair = Pair("one", 100, 200);
        current.Remaining.Add(pair);
        var unknown = Json.Read<Issue>(Json.Write(pair));
        unknown.Kind = "Проверка зазора";
        unknown.Reason = "Не удалось однозначно вычислить расстояние";
        current.Unverified.Add(unknown);
        var resolved = Pair("fixed", 300, 400);
        current.Resolved.Add(resolved);
        var rows = CollisionPresentation.Rows(current, "Все");
        Check(rows.Count == 2, "Distinct active and resolved pairs visible");
        Check(
            rows[0].Result == "Коллизия" && rows[0].HasUnverified,
            "Confirmed evidence survives incomplete additional test"
        );
        Check(
            rows[0].Issue.Reason.Contains("часть условий"),
            "Mixed evidence explained explicitly"
        );
        Check(rows[1].Result == "Устранено проверкой", "Resolved is an automatic geometric result");
        Check(pair.Reason == null, "Presentation never mutates calculation evidence");
        Check(
            UxResults.Matches(rows[0], "100 ХЕМКОР", "Все результаты", "Все ответственные"),
            "Search combines id and Cyrillic name"
        );
        Check(
            !UxResults.Matches(rows[0], "100 absent", "Все результаты", "Все ответственные"),
            "All search tokens required"
        );
        Check(
            UxResults.Matches(rows[0], "eo.RVT", "Не проверено", "ЭО"),
            "Filename search is case insensitive; unknown filter includes mixed pair"
        );
        Check(
            !UxResults.Matches(rows[1], "", "Не проверено", "Все ответственные"),
            "Resolved pair is not unverified"
        );
        Check(
            !UxResults.Matches(rows[0], "", "Устранено проверкой", "Все ответственные"),
            "Clash cannot be filtered as resolved"
        );
        Check(!UxResults.Matches(rows[0], "", "Все результаты", "ВК"), "Owner filter applied");
        pair.WorkflowStatus = "Устранена";
        rows = CollisionPresentation.Rows(current, "Все");
        Check(
            UxResults.Matches(rows[0], "", "Коллизия", "Все ответственные"),
            "Manual declaration remains a geometric clash"
        );
        Check(current.Remaining.Count == 1, "Workflow never removes geometry");
        pair.Assignee = "";
        rows = CollisionPresentation.Rows(current, "Все");
        Check(UxResults.Matches(rows[0], "", "Все результаты", "Не назначен"), "Unassigned filter");
        var export = UxResults.ExportView(
            current,
            rows.Where(r => r.Result == "Устранено проверкой"),
            "Текущий список ЭО"
        );
        Check(
            export.Remaining.Count == 0
                && export.Unverified.Count == 0
                && export.Resolved.Count == 1,
            "Export follows selected list"
        );
        Check(
            current.Remaining.Count == 1 && current.Unverified.Count == 1,
            "Export does not mutate source"
        );
        Check(export.DisplayScope.Contains("всей проверке"), "Export states full coverage scope");
        Check(export.RunId != current.RunId, "Filtered export cannot overwrite full run");
        Check(
            export.ScopeConfirmed == current.ScopeConfirmed && export.Status == current.Status,
            "Export cannot improve completeness"
        );
        var before = Report();
        before.Remaining.Add(Json.Read<Issue>(Json.Write(pair)));
        var summary = UxResults.Comparison(before, current);
        Check(
            summary.Contains("новых подтверждённых пар 0, сохранилось 1"),
            "Unchanged run comparison"
        );
        Check(summary.Contains("Устранено проверкой: 1"), "Only engine-confirmed resolved count");
        current.Resolved.Clear();
        current.Remaining.Clear();
        summary = UxResults.Comparison(before, current);
        Check(summary.Contains("Устранено проверкой: 0"), "Disappearing row is not a fix");
        current.SourceContext = "changed";
        Check(
            UxResults.Comparison(before, current).Contains("недоступно"),
            "Changed sources block comparison"
        );
        current.SourceContext = "sources";
        current.Cancelled = true;
        Check(
            UxResults.Comparison(before, current).Contains("недоступно"),
            "Cancellation blocks comparison"
        );
        Check(
            UxResults.Comparison(null, current).Contains("Первый запуск"),
            "No fabricated previous run"
        );
        var settings = new Settings();
        var context = Report();
        int initial = settings.Exclusions.Count;
        try
        {
            UxExclusions.Add(settings, context, pair, "  ");
            Check(false, "Blank reason must fail");
        }
        catch (ArgumentException)
        {
            Check(settings.Exclusions.Count == initial, "Blank reason cannot persist an exclusion");
        }
        var added = UxExclusions.Add(settings, context, pair, " Согласовано инженером ");
        Check(added.Count == 1 && settings.Exclusions.Count == 1, "Explicit exclusion recorded");
        Check(
            added[0].Reason == "Согласовано инженером"
                && !String.IsNullOrEmpty(added[0].CreatedUtc),
            "Reason and timestamp retained"
        );
        Check(
            UxExclusions.Add(settings, context, pair, "same").Count == 0,
            "No duplicate exclusions"
        );
        var unrelated = Pair("other", 500, 600);
        UxExclusions.Add(settings, context, unrelated, "other");
        Check(
            UxExclusions.Undo(settings, added) == 1 && settings.Exclusions.Count == 1,
            "Undo removes only exclusions created by this action"
        );
        Check(UxExclusions.Undo(settings, added) == 0, "Undo is idempotent");
        Check(
            UxExclusions.ElementId("key|host|guid-000c9f91") == "827281",
            "Legacy exclusion keys have a readable Revit id"
        );
        var roundtrip = Json.Read<Settings>(Json.Write(settings));
        Check(roundtrip.Exclusions[0].Reason == "other", "Existing settings roundtrip");
        current = Report();
        current.Remaining.Add(pair);
        current.Unverified.Add(unknown);
        current.Resolved.Add(Json.Read<Issue>(Json.Write(pair)));
        Check(
            CollisionPresentation.Rows(current, "Все").Count == 1,
            "Stale resolved entry cannot mask current clash"
        );
        var output = Path.Combine(
            Path.GetTempPath(),
            "sectioncheck-ux-" + Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(output);
        var htmlFile = Reporting.Save(
            UxResults.ExportView(
                current,
                CollisionPresentation.Rows(current, "Все"),
                "Текущий список ЭО"
            ),
            output
        );
        var html = File.ReadAllText(htmlFile);
        Check(
            html.Contains("Область экспорта") && html.Contains("Текущий список ЭО"),
            "HTML labels export scope"
        );
        Check(
            !html.Contains("Заявлено об исправлении") && !html.Contains("Статус работы"),
            "Manual status feature is absent from HTML"
        );
        Check(html.Contains("часть условий"), "HTML retains mixed evidence warning");
        var legacyFile = Path.Combine(output, "legacy-settings.json");
        File.WriteAllText(legacyFile, "{\"EnabledPairs\":[\"Канализация — Канализация\"]}");
        var migrated = Settings.Load(legacyFile);
        Check(
            SystemPairs.Selected(migrated).SequenceEqual(SystemPairs.All),
            "Old pair selection cannot silently disable comparisons"
        );
        Check(
            !Json.Write(migrated).Contains("EnabledPairs"),
            "Removed option is not emitted to new settings"
        );
        Check(
            typeof(Engine).Assembly.GetType("SectionCheck.PairSelectionForm") == null
                && typeof(Engine).Assembly.GetType("SectionCheck.CollisionNoteForm") == null,
            "Removed feature dialogs are not shipped"
        );
        var evacuation = new CheckReport();
        int escapeId = 0;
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
        {
            var escapePair = Pair("escape" + (escapeId++), 1, 2);
            escapePair.A.Group = "Пути эвакуации";
            escapePair.B.Group = group;
            escapePair.Assignee = "ЭО";
            evacuation.Remaining.Add(escapePair);
        }
        Check(
            CollisionPresentation.Rows(evacuation, "Все").Count == 5,
            "All evacuation conflicts in All tab"
        );
        Check(
            CollisionPresentation.Rows(evacuation, "ВК").Count == 2,
            "Only water and sewer evacuation conflicts in VK"
        );
        Check(
            CollisionPresentation.Rows(evacuation, "ОВ").Count == 2,
            "Only heating and duct evacuation conflicts in OV"
        );
        Check(
            CollisionPresentation.Rows(evacuation, "ЭО").Count == 1,
            "Only tray evacuation conflicts in EO"
        );
        foreach (var item in evacuation.Remaining)
        {
            var swap = item.A;
            item.A = item.B;
            item.B = swap;
        }
        Check(
            CollisionPresentation.Rows(evacuation, "ВК").Count == 2
                && CollisionPresentation.Rows(evacuation, "ОВ").Count == 2
                && CollisionPresentation.Rows(evacuation, "ЭО").Count == 1,
            "Evacuation filtering is independent of pair order and assignee"
        );
        foreach (var tab in new[] { "Все", "ВК", "ОВ", "ЭО" })
            Check(
                CollisionPresentation.CategoryName(8, tab).Contains("Пути эвакуации")
                    && (tab == "Все" || CollisionPresentation.CategoryName(8, tab).Contains(tab)),
                "Clear evacuation heading for " + tab
            );
        var legacyPlanFile = Path.Combine(output, "legacy-plan-settings.json");
        File.WriteAllText(
            legacyPlanFile,
            "{\"BasementSummaryPlanPattern\":\"сводн|общий|общего|summary|overall|coordination\"}"
        );
        var planSettings = Settings.Load(legacyPlanFile);
        Check(
            !System.Text.RegularExpressions.Regex.IsMatch(
                "Общий план подвала",
                planSettings.BasementSummaryPlanPattern,
                System.Text.RegularExpressions.RegexOptions.IgnoreCase
            ),
            "Old broad summary pattern migrates without accepting General"
        );
        Check(
            System.Text.RegularExpressions.Regex.IsMatch(
                "Сводный план подвала",
                planSettings.BasementSummaryPlanPattern,
                System.Text.RegularExpressions.RegexOptions.IgnoreCase
            ),
            "Migration still recognizes actual Summary"
        );
        var signatureMethod = typeof(Engine)
            .Assembly.GetType("SectionCheck.CheckSignature")
            .GetMethod("For");
        var originalMode = (string)signatureMethod.Invoke(null, new object[] { planSettings });
        planSettings.SummaryPlans["model|level"] = "view-unique-id";
        Check(
            originalMode == (string)signatureMethod.Invoke(null, new object[] { planSettings }),
            "Remembering navigation view does not invalidate geometric recheck"
        );
        Check(
            Json.Read<Settings>(Json.Write(planSettings)).SummaryPlans["model|level"]
                == "view-unique-id",
            "Remembered summary plan persists in settings"
        );
        Console.WriteLine(
            "UX release checks passed: "
                + count
                + ". Revit lifecycle and DPI require native acceptance."
        );
    }
}
