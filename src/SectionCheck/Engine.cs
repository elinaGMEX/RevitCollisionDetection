using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;

namespace SectionCheck
{
    public static partial class Engine
    {
        public static CheckReport Run(
            Document document,
            string section,
            Settings settings,
            CheckReport previous,
            Func<bool> cancelled
        )
        {
            try
            {
                Validation.Settings(settings);
                ProjectExclusions.Apply(document, settings);
            }
            catch (Exception ex)
            {
                var invalid = new CheckReport
                {
                    Section = section,
                    Model = Identity.Model(document),
                };
                Coverage.Add(
                    invalid,
                    "settings_invalid",
                    "Проверка не выполнена: не удалось прочитать настройки или общие исключения проекта.",
                    "Исправьте конфигурацию или проверьте хранилище исключений в модели.",
                    ex.Message
                );
                Finish(invalid);
                return invalid;
            }
            var requestedCancel = cancelled;
            List<FloorChoice> selected;
            try
            {
                selected = Floors.Selected(document, settings);
            }
            catch (Exception ex)
            {
                var failed = new CheckReport
                {
                    Section = section,
                    Model = Identity.Model(document),
                    StartedUtc = DateTime.UtcNow.ToString("o"),
                };
                Coverage.Add(
                    failed,
                    "floor_missing",
                    "Этажи проверки не определены.",
                    "Выберите доступные этажи в списке.",
                    ex.Message
                );
                Finish(failed);
                return failed;
            }
            var runs = new List<CheckReport>();
            foreach (var floor in selected)
            {
                if (cancelled != null && cancelled())
                    break;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                bool timedOut = false;
                Func<bool> floorCancel = () =>
                {
                    if (requestedCancel != null && requestedCancel())
                        return true;
                    timedOut = clock.Elapsed.TotalSeconds > settings.MaxRunSeconds;
                    return timedOut;
                };
                var run = RunFloor(
                    document,
                    section,
                    settings,
                    PreviousFloor(previous, floor),
                    floorCancel,
                    floor
                );
                if (timedOut)
                {
                    Coverage.Add(
                        run,
                        "timeout",
                        "Этаж «"
                            + floor.Name
                            + "»: превышен лимит "
                            + settings.MaxRunSeconds
                            + " с.",
                        "Увеличьте MaxRunSeconds в настройках и повторите проверку.",
                        null
                    );
                    run.Status = "Прервано: превышен лимит времени";
                    foreach (var result in run.FloorResults)
                        result.Status = run.Status;
                }
                runs.Add(run);
                if (runs.Last().Cancelled)
                    break;
            }
            if (runs.Count == 1 && selected.Count == 1)
                return runs[0];
            var combined = new CheckReport
            {
                InsulationChecked = settings.CheckInsulation,
                MinimumClearanceMm = settings.MinimumClearanceMm,
                CheckedPairs = SystemPairs.Selected(settings),
                CheckMode = CheckSignature.For(settings),
                Section = section.Trim(),
                Model = Identity.Model(document),
                StartedUtc = runs.Count == 0 ? DateTime.UtcNow.ToString("o") : runs[0].StartedUtc,
                SelectedFloors = selected,
                ScopeSource = "Отдельные объёмы выбранных этажей",
                ScopeConfirmed = runs.Count == selected.Count && runs.All(r => r.ScopeConfirmed),
                Cancelled = runs.Count < selected.Count || runs.Any(r => r.Cancelled),
            };
            combined.ModelComparisons =
                runs.Count == 0 ? new List<ModelComparisonRule>() : runs[0].ModelComparisons;
            combined.SourceContext = runs.FirstOrDefault() == null ? null : runs[0].SourceContext;
            foreach (var run in runs)
            {
                combined.Unlocated.AddRange(run.Unlocated);
                combined.Unsupported.AddRange(run.Unsupported);
                combined.ConnectionEvidence.AddRange(run.ConnectionEvidence);
                combined.FloorResults.AddRange(run.FloorResults);
                combined.Limitations.AddRange(run.Limitations);
                combined.CoverageIssues.AddRange(run.CoverageIssues);
                combined.Remaining.AddRange(run.Remaining);
                combined.Unverified.AddRange(run.Unverified);
                combined.Touches.AddRange(run.Touches);
                combined.Resolved.AddRange(run.Resolved);
                combined.RecheckPending.AddRange(run.RecheckPending);
                combined.Inventory.AddRange(run.Inventory);
                combined.Links.AddRange(run.Links);
                combined.StandardPairs.AddRange(run.StandardPairs);
                combined.CollectionNotes.AddRange(run.CollectionNotes);
                combined.CandidatePairs += run.CandidatePairs;
                combined.TestedPairs += run.TestedPairs;
                combined.ConnectionZones += run.ConnectionZones;
                combined.Excluded += run.Excluded;
            }
            combined.Remaining = MergeIssues(combined.Remaining);
            combined.Unverified = MergeIssues(combined.Unverified);
            combined.Touches = MergeIssues(combined.Touches);
            combined.Resolved = MergeIssues(combined.Resolved);
            var activeKeys = new HashSet<string>(
                combined.Remaining.Concat(combined.Unverified).Select(i => i.Key)
            );
            combined.Resolved.RemoveAll(i => activeKeys.Contains(i.Key));
            combined.ResolvedKeys = combined.Resolved.Select(i => i.Key).ToList();
            combined.Inventory = combined
                .Inventory.GroupBy(i => i.Key)
                .Select(g => g.First())
                .ToList();
            combined.AvailableSourceRoles = runs.SelectMany(r => r.AvailableSourceRoles)
                .Distinct()
                .ToList();
            combined.Links = combined.Links.GroupBy(i => i.Path).Select(g => g.First()).ToList();
            combined.Limitations = combined.Limitations.Distinct().ToList();
            combined.CoverageIssues = combined
                .CoverageIssues.GroupBy(i => i.Description)
                .Select(g => g.First())
                .ToList();
            combined.CollectionNotes = combined.CollectionNotes.Distinct().ToList();
            combined.StandardPairs = combined.StandardPairs.Distinct().ToList();
            foreach (
                var floor in selected.Where(f => !combined.FloorResults.Any(r => r.Key == f.Key))
            )
                combined.FloorResults.Add(
                    new FloorResult
                    {
                        Key = floor.Key,
                        Name = floor.Name,
                        Status = "Не проверено: проверка прервана",
                    }
                );
            Finish(combined);
            return combined;
        }

        static List<Issue> MergeIssues(List<Issue> issues)
        {
            return issues
                .GroupBy(i =>
                    (i.Key ?? (i.A == null ? "?" : i.A.Key))
                    + "|"
                    + i.Kind
                    + "|"
                    + (i.B == null ? i.Reason : "")
                )
                .Select(g =>
                {
                    var first = g.First();
                    first.Floors = g.SelectMany(i => i.Floors ?? new string[0])
                        .Distinct()
                        .ToArray();
                    return first;
                })
                .ToList();
        }

        static CheckReport PreviousFloor(CheckReport previous, FloorChoice floor)
        {
            if (previous == null)
                return null;
            var scope = previous.FloorResults.FirstOrDefault(f => f.Key == floor.Key);
            if (scope == null)
                return null;
            return new CheckReport
            {
                CheckedPairs = previous.CheckedPairs,
                CheckMode = previous.CheckMode,
                Section = previous.Section,
                Model = previous.Model,
                ScopeConfirmed = scope.ScopeConfirmed,
                ScopeMinMm = scope.MinMm,
                ScopeMaxMm = scope.MaxMm,
                ScopePolygonMm = scope.PolygonMm,
                SourceContext = previous.SourceContext,
                MinimumClearanceMm = previous.MinimumClearanceMm,
                InsulationChecked = previous.InsulationChecked,
                Remaining = previous
                    .Remaining.Where(i => i.Floors != null && i.Floors.Contains(floor.Name))
                    .ToList(),
                Resolved = previous
                    .Resolved.Where(i => i.Floors != null && i.Floors.Contains(floor.Name))
                    .ToList(),
                RecheckPending = previous
                    .RecheckPending.Where(i => i.Floors != null && i.Floors.Contains(floor.Name))
                    .ToList(),
            };
        }

        static CheckReport RunFloor(
            Document document,
            string section,
            Settings settings,
            CheckReport previous,
            Func<bool> cancelled,
            FloorChoice floor
        )
        {
            if (document.Application.VersionNumber != "2023")
                throw new InvalidOperationException("Эта сборка предназначена для Revit 2023.");

            if (String.IsNullOrWhiteSpace(section))
                throw new ArgumentException("Укажите номер секции");
            var report = new CheckReport
            {
                InsulationChecked = settings.CheckInsulation,
                MinimumClearanceMm = settings.MinimumClearanceMm,
                CheckedPairs = SystemPairs.Selected(settings),
                CheckMode = CheckSignature.For(settings),
                SelectedFloors = new List<FloorChoice> { floor },
                Section = section.Trim(),
                Model = Identity.Model(document),
                StartedUtc = DateTime.UtcNow.ToString("o"),
            };
            if (floor.IsBasement && settings.BasementCeilingOffsetMm > 0)
                Coverage.Add(
                    report,
                    "basement_ceiling_gap",
                    "Слой "
                        + settings.BasementCeilingOffsetMm
                        + " мм над верхней границей подвала не входит в проверку этажей.",
                    "Для включения слоя задайте BasementCeilingOffsetMm = 0 и повторите проверку.",
                    floor.Name
                );
            var contexts = Links.Collect(document, report, settings);
            Coverage.CheckSourceContexts(contexts, settings, report);
            report.SourceContext = SourceContext.For(contexts, settings);
            Scope scope;
            try
            {
                scope = Boundaries.Resolve(
                    document,
                    contexts,
                    report.Section,
                    settings,
                    report,
                    floor
                );
            }
            catch (Exception ex)
            {
                Coverage.Add(
                    report,
                    "scope_missing",
                    "Этаж «" + floor.Name + "»: границы секции не определены.",
                    settings.UseGridSectionBounds
                        ? "Проверьте названия и согласованность секционных осей. Для сложного контура укажите их порядок в GridBoundaryRules."
                        : "Проверьте уровни и задайте контур этого этажа в настройках.",
                    ex.Message
                );
                report.FloorResults.Add(
                    new FloorResult
                    {
                        Key = floor.Key,
                        Name = floor.Name,
                        Status = "Не проверено",
                    }
                );
                Finish(report);
                return report;
            }
            report.ScopeConfirmed = scope.Confirmed;
            report.ScopeSource = scope.Source;
            report.ScopeMinMm = Geometry.Mm(scope.Min);
            report.ScopeMaxMm = Geometry.Mm(scope.Max);
            report.ScopePolygonMm = scope.Polygon.Select(Geometry.Mm).ToArray();
            List<Node> nodes;
            try
            {
                nodes = Collection.Collect(contexts, scope, settings, report, cancelled);
            }
            catch (OperationCanceledException)
            {
                report.Cancelled = true;
                report.FloorResults.Add(
                    new FloorResult
                    {
                        Key = floor.Key,
                        Name = floor.Name,
                        MinMm = report.ScopeMinMm,
                        MaxMm = report.ScopeMaxMm,
                        PolygonMm = report.ScopePolygonMm,
                        ScopeConfirmed = scope.Confirmed,
                    }
                );
                Finish(report);
                return report;
            }
            Coverage.CheckGroups(contexts, nodes, settings, report);
            var verifiedPairs = Collisions.Check(nodes, scope, settings, report, cancelled);
            Recheck.Apply(previous, report, nodes, settings, verifiedPairs);
            CollisionNotes.Apply(report, settings);
            foreach (
                var issue in report
                    .Remaining.Concat(report.Unverified)
                    .Concat(report.Touches)
                    .Concat(report.Resolved)
                    .Concat(report.RecheckPending)
            )
            {
                issue.LevelKey = floor.Key;
                issue.Floors = new[] { floor.Name };
            }
            report.FloorResults.Add(
                new FloorResult
                {
                    Key = floor.Key,
                    Name = floor.Name,
                    MinMm = report.ScopeMinMm,
                    MaxMm = report.ScopeMaxMm,
                    PolygonMm = report.ScopePolygonMm,
                    ScopeConfirmed = scope.Confirmed,
                    ScopeSource = scope.Source,
                }
            );
            Finish(report);
            return report;
        }

        internal static void Finish(CheckReport r)
        {
            r.CollectionNotes.AddRange(DiagnosticLog.Drain());
            if (r.SelectedSections.Count == 0 && !String.IsNullOrWhiteSpace(r.Section))
                r.SelectedSections.Add(r.Section);
            foreach (
                var issue in r.Remaining.Concat(r.Unverified).Concat(r.Touches).Concat(r.Resolved)
            )
                if (issue.Sections == null)
                    issue.Sections = new[] { r.Section };
            foreach (var group in r.CheckedPairs ?? Collisions.Matrix)
            {
                var remaining = r
                    .Remaining.Where(x => x.Group == group)
                    .Select(x => x.Key)
                    .Distinct()
                    .Count();
                int unknown = r.Unverified.Count(x =>
                    x.Group == group || x.B == null && GroupContains(group, x.Group)
                );
                int fixedCount = r.Resolved.Count(x => x.Group == group);
                r.Summary.Add(
                    new Summary
                    {
                        Result = ResultLabels.State(r, remaining, unknown, true),
                        Group = group,
                        Found = remaining + fixedCount,
                        Fixed = fixedCount,
                        Remaining = remaining,
                        Unverified = unknown,
                    }
                );
            }
            int unassigned = r.Unverified.Count(x => x.Group == Groups.Unknown);
            if (unassigned > 0)
                r.Summary.Add(
                    new Summary { Group = "Система не определена", Unverified = unassigned }
                );
            r.Status =
                r.Cancelled ? "Прервано"
                : r.Limitations.Count > 0 || r.Unverified.Count > 0 || !r.ScopeConfirmed
                    ? "Проверка неполная"
                : "Проверка выполнена";
            r.FinishedUtc = DateTime.UtcNow.ToString("o");
            foreach (var floor in r.FloorResults)
                if (floor.Status == null)
                    floor.Status = r.Status;
        }

        static bool GroupContains(string pair, string group)
        {
            return pair.Split(new[] { " — " }, StringSplitOptions.None).Contains(group);
        }

        public static string RunJson(Document document, string section, string configPath)
        {
            return Json.Write(Run(document, section, Settings.Load(configPath), null, null));
        }

        public static string RunToFolder(
            Document document,
            string section,
            string configPath,
            string folder
        )
        {
            bool before = document.IsModified;
            var started = DateTime.UtcNow;
            var report = Run(document, section, Settings.Load(configPath), null, null);
            string path = Reporting.Save(report, folder);
            return Json.Write(
                new
                {
                    Probe = "SectionCheck-native-test",
                    Report = path,
                    Status = report.Status,
                    Elements = report.Inventory.Count,
                    BodyPairs = report.Remaining.Count,
                    Unverified = report.Unverified.Count,
                    Limitations = report.Limitations.Count,
                    Seconds = (DateTime.UtcNow - started).TotalSeconds,
                    ModifiedBefore = before,
                    ModifiedAfter = document.IsModified,
                    Summary = report.Summary,
                }
            );
        }

        public static string SelfTest()
        {
            var failures = new List<string>();
            int checks = 0;
            Action<bool, string> test = (ok, name) =>
            {
                checks++;
                if (!ok)
                    failures.Add(name);
            };
            var a = Geometry.Cylinder(XYZ.Zero, XYZ.BasisZ, 50 / 304.8, 100 / 304.8);
            var b = Geometry.Cylinder(
                new XYZ(80 / 304.8, 0, 0),
                XYZ.BasisZ,
                50 / 304.8,
                100 / 304.8
            );
            test(Geometry.Intersect(a, b).Volume > 0, "Solid intersection");
            var far = Geometry.Cylinder(
                new XYZ(110 / 304.8, 0, 0),
                XYZ.BasisZ,
                50 / 304.8,
                100 / 304.8
            );
            test(Geometry.Intersect(a, far).Volume < 1e-12, "Separate solids");
            var joint = Geometry.Cylinder(XYZ.Zero, XYZ.BasisZ, 60 / 304.8, 10 / 304.8);
            var socket = Geometry.Cylinder(
                new XYZ(0, 0, -1 / 304.8),
                XYZ.BasisZ,
                200 / 304.8,
                102 / 304.8
            );
            var localSocket = new SocketRegion(
                Transform.Identity,
                60 / 304.8,
                60 / 304.8,
                10 / 304.8,
                false
            );
            test(
                SocketRegion.Outside(a, localSocket.Planes, 1e-12).Sum(s => s.Volume) > 1e-12,
                "Remote collision survives socket subtraction"
            );
            var fullSocket = new SocketRegion(
                Transform.Identity,
                60 / 304.8,
                60 / 304.8,
                110 / 304.8,
                false
            );
            test(
                fullSocket.Contains(a)
                    && SocketRegion.Outside(a, fullSocket.Planes, 1e-12).Count == 0,
                "Actual solid wholly inside socket is excluded"
            );
            var looseRoundSocket = new SocketRegion(
                Transform.Identity,
                60 / 304.8,
                60 / 304.8,
                110 / 304.8,
                true
            );
            test(
                SocketRegion.Outside(a, looseRoundSocket.Planes, 1e-12).Count == 0,
                "Null empty half-space cut is an empty region, not a failed check"
            );
            var roundSocket = new SocketRegion(
                Transform.Identity,
                50 / 304.8,
                50 / 304.8,
                110 / 304.8,
                true
            );
            test(
                !roundSocket.Contains(new XYZ(49 / 304.8, 49 / 304.8, 0)),
                "Round socket does not exempt rectangle corners"
            );
            var moved = SolidUtils.CreateTransformed(
                a,
                Transform.CreateTranslation(new XYZ(1000 / 304.8, 0, 0))
            );
            test(
                Math.Abs(
                    (
                        moved.GetBoundingBox().Transform.OfPoint(moved.GetBoundingBox().Min).X
                        - a.GetBoundingBox().Transform.OfPoint(a.GetBoundingBox().Min).X
                    ) * 304.8
                        - 1000
                ) < 1e-6,
                "Linked coordinates"
            );
            var parent = Transform.CreateRotation(XYZ.BasisZ, Math.PI / 2);
            var child = Transform.CreateTranslation(new XYZ(2, 0, 0));
            test(
                parent.Multiply(child).OfPoint(XYZ.Zero).DistanceTo(new XYZ(0, 2, 0)) < 1e-9,
                "Nested transform composition"
            );
            test(Identity.Pair("a", "b") == Identity.Pair("b", "a"), "Pair deduplication");
            test(
                Identity.Pair("host|x", "link|x") != Identity.Pair("host|x", "link2|x"),
                "Instances distinct"
            );
            test(
                Collisions.Matrix.Length == 20
                    && Collisions.Group(Groups.Trays, Groups.Ducts)
                        == Groups.Ducts + " — " + Groups.Trays
                    && Collisions.Group(Groups.Water, Groups.Sewer)
                        == Groups.Water + " — " + Groups.Sewer,
                "Check matrix with heating"
            );
            test(
                typeof(Settings).GetField("MainInsulationMm") == null,
                "No implicit calculated insulation"
            );
            return Json.Write(
                new
                {
                    Checks = checks,
                    Passed = checks - failures.Count,
                    Failures = failures,
                }
            );
        }
    }
}
