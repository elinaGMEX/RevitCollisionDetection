using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;

namespace IndependentAudit
{
    public class Result
    {
        public string Id,
            Expected,
            Actual,
            Outcome;
    }

    public class DuplicateHandler : IDuplicateTypeNamesHandler
    {
        public DuplicateTypeAction OnDuplicateTypeNamesFound(DuplicateTypeNamesHandlerArgs args)
        {
            return DuplicateTypeAction.UseDestinationTypes;
        }
    }

    public class Runner : IExternalEventHandler
    {
        public static Runner Last;
        public ExternalEvent Event;
        string folder;
        Assembly product;
        readonly List<Result> results = new List<Result>();
        readonly List<Document> isolated = new List<Document>();
        Document source;
        UIApplication app;
        ElementId pipeType,
            waterType,
            level,
            upperLevel;
        double seededDiameter;
        Document fixture;

        public static string Start(string directory, string dll)
        {
            Directory.CreateDirectory(directory);
            Last = new Runner
            {
                folder = directory,
                product = Assembly.Load(File.ReadAllBytes(dll)),
            };
            Last.Event = ExternalEvent.Create(Last);
            return Last.Event.Raise().ToString();
        }

        public string GetName()
        {
            return "Independent read-only source audit; isolated fixture documents";
        }

        object Get(object value, string name)
        {
            return value.GetType().GetField(name).GetValue(value);
        }

        void Set(object value, string name, object data)
        {
            value.GetType().GetField(name).SetValue(value, data);
        }

        object New(string name)
        {
            return Activator.CreateInstance(product.GetType("SectionCheck." + name), true);
        }

        IList List(string name)
        {
            return (IList)
                Activator.CreateInstance(
                    typeof(List<>).MakeGenericType(product.GetType("SectionCheck." + name))
                );
        }

        void Record(string id, string expected, string actual)
        {
            results.Add(
                new Result
                {
                    Id = id,
                    Expected = expected,
                    Actual = actual,
                    Outcome = actual == expected ? "PASS" : "FAIL",
                }
            );
            Flush(id);
        }

        void Block(string id, Exception ex)
        {
            results.Add(
                new Result
                {
                    Id = id,
                    Expected = "Executed on isolated Revit model",
                    Actual = ex.ToString(),
                    Outcome = "BLOCKED",
                }
            );
            Flush(id);
        }

        void Flush(string step)
        {
            File.WriteAllText(
                Path.Combine(folder, "native-progress.json"),
                new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(
                    new { Step = step, Results = results }
                )
            );
        }

        string Identity(Document doc)
        {
            return doc.ProjectInformation.UniqueId;
        }

        object Settings(Document doc, bool grids = false, double gap = 0)
        {
            var s = New("Settings");
            Set(s, "RequireSourceManifest", false);
            Set(s, "RequiredGroups", new[] { "Водопровод" });
            Set(s, "EnabledPairs", new List<string> { "Водопровод — Водопровод" });
            Set(s, "SelectedLevelKeys", new List<string> { doc.GetElement(level).UniqueId });
            Set(s, "UseGridSectionBounds", grids);
            Set(s, "MinimumClearanceMm", gap);
            if (!grids)
            {
                var scopes = List("ScopeOverride");
                var scope = New("ScopeOverride");
                Set(scope, "Model", Identity(doc));
                Set(scope, "Section", "11");
                Set(scope, "LevelKey", doc.GetElement(level).UniqueId);
                Set(
                    scope,
                    "PolygonMm",
                    new[]
                    {
                        new[] { -3048d, -3048d },
                        new[] { 9144d, -3048d },
                        new[] { 9144d, 9144d },
                        new[] { -3048d, 9144d },
                    }
                );
                Set(scope, "MinZMm", -3048d);
                Set(scope, "MaxZMm", 0d);
                scopes.Add(scope);
                Set(s, "Scopes", scopes);
            }
            return s;
        }

        object Run(Document doc, object settings, object previous = null)
        {
            return product
                .GetType("SectionCheck.Engine")
                .GetMethod("Run")
                .Invoke(null, new object[] { doc, "11", settings, previous, null });
        }

        int Count(object report, string field)
        {
            return ((IList)Get(report, field)).Count;
        }

        Pipe PipeAt(XYZ a, XYZ b)
        {
            var pipe = Pipe.Create(fixture, waterType, pipeType, level, a, b);
            pipe.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).Set(seededDiameter);
            return pipe;
        }

        List<Solid> Solids(Element element)
        {
            var list = new List<Solid>();
            Action<GeometryElement> walk = null;
            walk = g =>
            {
                if (g == null)
                    return;
                foreach (GeometryObject obj in g)
                {
                    var s = obj as Solid;
                    if (s != null && s.Faces.Size > 0 && s.Volume > 0)
                        list.Add(s);
                    var instance = obj as GeometryInstance;
                    if (instance != null)
                        walk(instance.GetInstanceGeometry());
                }
            };
            walk(
                element.get_Geometry(
                    new Options
                    {
                        DetailLevel = ViewDetailLevel.Fine,
                        IncludeNonVisibleObjects = true,
                    }
                )
            );
            return list;
        }

        HashSet<string> Reference(Document doc, Solid scope, out int unknown)
        {
            unknown = 0;
            var hits = new HashSet<string>();
            var pipes = new FilteredElementCollector(doc)
                .OfClass(typeof(Pipe))
                .Cast<Pipe>()
                .ToList();
            for (int i = 0; i < pipes.Count; i++)
            for (int j = i + 1; j < pipes.Count; j++)
            {
                bool intersects = false,
                    failed = false;
                foreach (var a in Solids(pipes[i]))
                foreach (var b in Solids(pipes[j]))
                    try
                    {
                        var cut = BooleanOperationsUtils.ExecuteBooleanOperation(
                            a,
                            b,
                            BooleanOperationsType.Intersect
                        );
                        if (cut.Volume <= 0.01 / Math.Pow(304.8, 3))
                            continue;
                        cut = BooleanOperationsUtils.ExecuteBooleanOperation(
                            cut,
                            scope,
                            BooleanOperationsType.Intersect
                        );
                        if (cut.Volume > 0.01 / Math.Pow(304.8, 3))
                            intersects = true;
                    }
                    catch
                    {
                        failed = true;
                    }
                if (failed)
                    unknown++;
                if (intersects)
                    hits.Add(Pair(pipes[i].UniqueId, pipes[j].UniqueId));
            }
            return hits;
        }

        string Pair(string a, string b)
        {
            return String.CompareOrdinal(a, b) < 0 ? a + " <> " + b : b + " <> " + a;
        }

        HashSet<string> ProductPairs(object report)
        {
            var set = new HashSet<string>();
            foreach (var issue in (IEnumerable)Get(report, "Remaining"))
            {
                var a = Get(issue, "A");
                var b = Get(issue, "B");
                if (a != null && b != null)
                    set.Add(Pair((string)Get(a, "UniqueId"), (string)Get(b, "UniqueId")));
            }
            return set;
        }

        Solid ScopeSolid()
        {
            var points = new[]
            {
                new XYZ(-10, -10, -10),
                new XYZ(30, -10, -10),
                new XYZ(30, 30, -10),
                new XYZ(-10, 30, -10),
            };
            var loop = new CurveLoop();
            for (int i = 0; i < 4; i++)
                loop.Append(Line.CreateBound(points[i], points[(i + 1) % 4]));
            return GeometryCreationUtilities.CreateExtrusionGeometry(
                new List<CurveLoop> { loop },
                XYZ.BasisZ,
                10
            );
        }

        void Setup()
        {
            fixture = app.Application.NewProjectDocument(UnitSystem.Metric);
            isolated.Add(fixture);
            var seed = new FilteredElementCollector(source)
                .OfClass(typeof(Pipe))
                .Cast<Pipe>()
                .Where(p => p.Diameter > 10 / 304.8 && p.Diameter < 80 / 304.8)
                .FirstOrDefault();
            if (seed == null)
                throw new InvalidOperationException(
                    "No pipe type is available to seed the isolated fixture."
                );
            seededDiameter = seed.Diameter;
            using (
                var tx = new Transaction(
                    fixture,
                    "Audit fixture: copy type definitions and create independent pipes"
                )
            )
            {
                tx.Start();
                var opts = new CopyPasteOptions();
                opts.SetDuplicateTypeNamesHandler(new DuplicateHandler());
                var copied = ElementTransformUtils.CopyElements(
                    source,
                    new List<ElementId> { seed.Id },
                    fixture,
                    Transform.Identity,
                    opts
                );
                var seedCopy = copied.Select(fixture.GetElement).OfType<Pipe>().First();
                pipeType = seedCopy.GetTypeId();
                fixture.Delete(seedCopy.Id);
                var basement = Level.Create(fixture, -10);
                basement.Name = "AUDIT Подвал";
                level = basement.Id;
                var upper = Level.Create(fixture, 0);
                upper.Name = "AUDIT Этаж 1";
                upperLevel = upper.Id;
                waterType = PipingSystemType
                    .Create(fixture, MEPSystemClassification.DomesticColdWater, "AUDIT Water")
                    .Id;
                PipeAt(new XYZ(0, 0, -5), new XYZ(5, 0, -5));
                PipeAt(new XYZ(2, -2, -5), new XYZ(2, 2, -5));
                PipeAt(new XYZ(0, 5, -5), new XYZ(4, 9, -5));
                PipeAt(new XYZ(0, 6, -5), new XYZ(4, 10, -5));
                PipeAt(new XYZ(8, 0, -8), new XYZ(8, 0, -2));
                PipeAt(new XYZ(7, 0, -5), new XYZ(9, 0, -5));
                PipeAt(new XYZ(12, 0, -8), new XYZ(16, 4, -2));
                PipeAt(new XYZ(12, 4, -8), new XYZ(16, 0, -2));
                tx.Commit();
            }
        }

        public void Execute(UIApplication application)
        {
            app = application;
            source = app.ActiveUIDocument.Document;
            bool before = source.IsModified;
            int beforeCount = new FilteredElementCollector(source).GetElementCount();
            try
            {
                Flush("setup isolated project");
                Setup();
                object settings = Settings(fixture);
                var report = Run(fixture, settings);
                int unknown;
                var expected = Reference(fixture, ScopeSolid(), out unknown);
                var actual = ProductPairs(report);
                Record("bruteforce_reference_has_no_boolean_failures", "0", unknown.ToString());
                Record(
                    "optimized_pairs_equal_unfiltered_independent_pairs",
                    "True",
                    actual.SetEquals(expected).ToString()
                );
                Record(
                    "isolated_fixture_has_expected_intersections",
                    "True",
                    (expected.Count >= 3).ToString()
                );
                var zero = Settings(fixture);
                Set(zero, "ContactToleranceMm", Double.NaN);
                var bad = Run(fixture, zero);
                Record(
                    "nan_tolerance_cannot_report_a_clean_result",
                    "False",
                    (
                        ((string)Get(bad, "Status")) == "Проверка выполнена"
                        && Count(bad, "Remaining") == 0
                    ).ToString()
                );

                try
                {
                    using (
                        var tx = new Transaction(fixture, "Audit fixture: two explicit floor plans")
                    )
                    {
                        tx.Start();
                        var type = new FilteredElementCollector(fixture)
                            .OfClass(typeof(ViewFamilyType))
                            .Cast<ViewFamilyType>()
                            .First(t => t.ViewFamily == ViewFamily.FloorPlan);
                        ViewPlan.Create(fixture, type.Id, upperLevel);
                        Level.Create(fixture, 10);
                        tx.Commit();
                    }
                    var allSettings = Settings(fixture);
                    Set(
                        allSettings,
                        "SelectedLevelKeys",
                        new List<string>
                        {
                            fixture.GetElement(level).UniqueId,
                            fixture.GetElement(upperLevel).UniqueId,
                        }
                    );
                    var extra = New("ScopeOverride");
                    Set(extra, "Model", Identity(fixture));
                    Set(extra, "Section", "11");
                    Set(extra, "LevelKey", fixture.GetElement(upperLevel).UniqueId);
                    Set(
                        extra,
                        "PolygonMm",
                        new[]
                        {
                            new[] { -3048d, -3048d },
                            new[] { 9144d, -3048d },
                            new[] { 9144d, 9144d },
                            new[] { -3048d, 9144d },
                        }
                    );
                    Set(extra, "MinZMm", 0d);
                    Set(extra, "MaxZMm", 3048d);
                    ((IList)Get(allSettings, "Scopes")).Add(extra);
                    var allBefore = Run(fixture, allSettings);
                    using (
                        var tx = new Transaction(
                            fixture,
                            "Audit fixture: remove intersections by moving existing pipe curves"
                        )
                    )
                    {
                        tx.Start();
                        int index = 0;
                        foreach (
                            Pipe pipe in new FilteredElementCollector(fixture).OfClass(typeof(Pipe))
                        )
                        {
                            ((LocationCurve)pipe.Location).Curve = Line.CreateBound(
                                new XYZ(index * 3, 0, -5),
                                new XYZ(index * 3 + 2, 0, -5)
                            );
                            index++;
                        }
                        tx.Commit();
                    }
                    int referenceUnknown;
                    var afterReference = Reference(fixture, ScopeSolid(), out referenceUnknown);
                    Record(
                        "moved_fixture_is_clear_by_unfiltered_reference",
                        "0",
                        afterReference.Count.ToString()
                    );
                    var allAfter = Run(fixture, allSettings, allBefore);
                    Record(
                        "multi_floor_recheck_recognizes_actual_repairs",
                        Count(allBefore, "Remaining").ToString(),
                        Count(allAfter, "Resolved").ToString()
                    );
                }
                catch (Exception ex)
                {
                    Block("multi_floor_history_fixture", ex);
                }
                using (
                    var tx = new Transaction(
                        fixture,
                        "Audit fixture: replace with a measured clearance pair"
                    )
                )
                {
                    tx.Start();
                    fixture.Delete(
                        new FilteredElementCollector(fixture).OfClass(typeof(Pipe)).ToElementIds()
                    );
                    var first = PipeAt(new XYZ(0, 0, -5), new XYZ(4, 0, -5));
                    fixture.Regenerate();
                    double diameter = first
                        .get_Parameter(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER)
                        .AsDouble();
                    PipeAt(
                        new XYZ(0, diameter + 5 / 304.8, -5),
                        new XYZ(4, diameter + 5 / 304.8, -5)
                    );
                    tx.Commit();
                }
                var gapSettings = Settings(fixture, false, 10);
                var gapReport = Run(fixture, gapSettings);
                Record(
                    "gap_fixture_detects_known_5mm_clearance_violation",
                    "True",
                    (Count(gapReport, "Remaining") > 0).ToString()
                );
                var offSettings = Settings(fixture, false, 0);
                var offReport = Run(fixture, offSettings, gapReport);
                Record(
                    "disabling_gap_check_does_not_claim_physical_repair",
                    "0",
                    Count(offReport, "Resolved").ToString()
                );
                var signature = (string)
                    product
                        .GetType("SectionCheck.CheckSignature")
                        .GetMethod("For")
                        .Invoke(null, new object[] { gapSettings });
                Record(
                    "single_floor_report_uses_configuration_signature",
                    signature,
                    (string)Get(gapReport, "CheckMode")
                );

                try
                {
                    using (
                        var tx = new Transaction(
                            fixture,
                            "Audit fixture: intermediate non-story level"
                        )
                    )
                    {
                        tx.Start();
                        PipeAt(new XYZ(2, -1, -5), new XYZ(2, 1, -5));
                        var marker = Level.Create(fixture, -9);
                        marker.Name = "AUDIT technical marker";
                        var story = marker.get_Parameter(BuiltInParameter.LEVEL_IS_BUILDING_STORY);
                        if (story != null && !story.IsReadOnly)
                            story.Set(0);
                        var boundaries = new[]
                        {
                            Line.CreateBound(new XYZ(-10, -50, 0), new XYZ(-10, 50, 0)),
                            Line.CreateBound(new XYZ(30, -50, 0), new XYZ(30, 50, 0)),
                            Line.CreateBound(new XYZ(-50, -10, 0), new XYZ(50, -10, 0)),
                            Line.CreateBound(new XYZ(-50, 30, 0), new XYZ(50, 30, 0)),
                        };
                        var names = new[] { "1/11", "2/11", "А/11", "Б/11" };
                        for (int i = 0; i < 4; i++)
                            Grid.Create(fixture, boundaries[i]).Name = names[i];
                        tx.Commit();
                    }
                    int referenceUnknown;
                    var fullBasement = Reference(fixture, ScopeSolid(), out referenceUnknown);
                    Record(
                        "full_basement_reference_contains_intersections",
                        "True",
                        (fullBasement.Count > 0).ToString()
                    );
                    var clipped = Run(fixture, Settings(fixture, true));
                    Record(
                        "technical_level_does_not_truncate_basement_to_a_clean_result",
                        "False",
                        (
                            ((string)Get(clipped, "Status")) == "Проверка выполнена"
                            && Count(clipped, "Remaining") == 0
                        ).ToString()
                    );
                    var max = (double[])Get(clipped, "ScopeMaxMm");
                    results.Add(
                        new Result
                        {
                            Id = "technical_level_observed_upper_bound_mm",
                            Expected = "0",
                            Actual =
                                max == null
                                    ? "none"
                                    : max[2]
                                        .ToString(
                                            System.Globalization.CultureInfo.InvariantCulture
                                        ),
                            Outcome = "OBSERVED",
                        }
                    );
                }
                catch (Exception ex)
                {
                    Block("technical_level_fixture", ex);
                }

                try
                {
                    ElementId diagonal;
                    Pipe cornerA,
                        cornerB;
                    using (
                        var tx = new Transaction(fixture, "Audit same bbox changed axis contour")
                    )
                    {
                        tx.Start();
                        cornerA = PipeAt(new XYZ(-9, -8, -5), new XYZ(-7, -8, -5));
                        cornerB = PipeAt(new XYZ(-8, -9, -5), new XYZ(-8, -7, -5));
                        var grid = Grid.Create(
                            fixture,
                            Line.CreateBound(new XYZ(-30, 11, 0), new XYZ(11, -30, 0))
                        );
                        grid.Name = "В/11";
                        diagonal = grid.Id;
                        tx.Commit();
                    }
                    var gridSettings = Settings(fixture, true);
                    var rule = New("GridBoundaryRule");
                    Set(rule, "Model", Identity(fixture));
                    Set(rule, "Section", "11");
                    Set(rule, "BoundaryAxes", new[] { "1/11", "В/11", "А/11", "2/11", "Б/11" });
                    ((IList)Get(gridSettings, "GridBoundaryRules")).Add(rule);
                    File.WriteAllText(
                        Path.Combine(folder, "axis-settings-before.json"),
                        (string)
                            product
                                .GetType("SectionCheck.Json")
                                .GetMethod("Write")
                                .Invoke(null, new object[] { gridSettings })
                    );
                    var beforeAxes = Run(fixture, gridSettings);
                    var cornerPair = Pair(cornerA.UniqueId, cornerB.UniqueId);
                    Record(
                        "axis_fixture_original_clash_is_present",
                        "True",
                        ProductPairs(beforeAxes).Contains(cornerPair).ToString()
                    );
                    var oldIssue = ((IEnumerable)Get(beforeAxes, "Remaining"))
                        .Cast<object>()
                        .First(i =>
                        {
                            var a = Get(i, "A");
                            var b = Get(i, "B");
                            return Pair((string)Get(a, "UniqueId"), (string)Get(b, "UniqueId"))
                                == cornerPair;
                        });
                    var oldKey = (string)Get(oldIssue, "Key");
                    using (
                        var tx = new Transaction(fixture, "Audit move existing diagonal axis only")
                    )
                    {
                        tx.Start();
                        ElementTransformUtils.MoveElement(fixture, diagonal, new XYZ(4.5, 4.5, 0));
                        tx.Commit();
                    }
                    File.WriteAllText(
                        Path.Combine(folder, "axis-settings-after.json"),
                        (string)
                            product
                                .GetType("SectionCheck.Json")
                                .GetMethod("Write")
                                .Invoke(null, new object[] { gridSettings })
                    );
                    var afterAxes = Run(fixture, gridSettings, beforeAxes);
                    File.WriteAllText(
                        Path.Combine(folder, "axis-reports.json"),
                        (string)
                            product
                                .GetType("SectionCheck.Json")
                                .GetMethod("Write")
                                .Invoke(
                                    null,
                                    new object[] { new { Before = beforeAxes, After = afterAxes } }
                                )
                    );
                    Record(
                        "axis_move_preserves_settings_signature",
                        "True",
                        (
                            (string)Get(beforeAxes, "CheckMode")
                            == (string)Get(afterAxes, "CheckMode")
                        ).ToString()
                    );
                    Record(
                        "axis_move_preserves_scope_bbox",
                        "True",
                        (
                            ((double[])Get(beforeAxes, "ScopeMinMm")).SequenceEqual(
                                (double[])Get(afterAxes, "ScopeMinMm")
                            )
                            && ((double[])Get(beforeAxes, "ScopeMaxMm")).SequenceEqual(
                                (double[])Get(afterAxes, "ScopeMaxMm")
                            )
                        ).ToString()
                    );
                    Record(
                        "axis_move_does_not_claim_a_repair",
                        "False",
                        ((IEnumerable)Get(afterAxes, "Resolved"))
                            .Cast<object>()
                            .Any(i => (string)Get(i, "Key") == oldKey)
                            .ToString()
                    );
                    Record(
                        "axis_changed_pair_is_preserved_as_unverified",
                        "True",
                        ((IEnumerable)Get(afterAxes, "Unverified"))
                            .Cast<object>()
                            .Any(i => (string)Get(i, "Key") == oldKey)
                            .ToString()
                    );
                }
                catch (Exception ex)
                {
                    Block("axis_scope_fixture", ex);
                }
                try
                {
                    var plan = new FilteredElementCollector(fixture)
                        .OfClass(typeof(ViewPlan))
                        .Cast<ViewPlan>()
                        .First(v => !v.IsTemplate);
                    using (var tx = new Transaction(fixture, "Audit hidden curves"))
                    {
                        tx.Start();
                        var ids = new FilteredElementCollector(fixture)
                            .OfClass(typeof(Pipe))
                            .WhereElementIsNotElementType()
                            .Where(p => p.CanBeHidden(plan))
                            .Select(p => p.Id)
                            .ToList();
                        plan.HideElements(ids);
                        tx.Commit();
                    }
                    int errors;
                    var expectedHidden = Reference(fixture, ScopeSolid(), out errors);
                    var hidden = Run(fixture, Settings(fixture));
                    Record(
                        "hidden_elements_remain_in_independent_pair_set",
                        "True",
                        ProductPairs(hidden).SetEquals(expectedHidden).ToString()
                    );
                }
                catch (Exception ex)
                {
                    Block("hidden_fixture", ex);
                }
                try
                {
                    int polls = 0;
                    Func<bool> stop = () => ++polls >= 2;
                    var cancelled = product
                        .GetType("SectionCheck.Engine")
                        .GetMethod("Run")
                        .Invoke(
                            null,
                            new object[] { fixture, "11", Settings(fixture), null, stop }
                        );
                    Record(
                        "cancelled_run_is_not_reported_complete",
                        "True",
                        Get(cancelled, "Cancelled").ToString()
                    );
                    Record(
                        "cancelled_run_has_interrupted_status",
                        "Прервано",
                        (string)Get(cancelled, "Status")
                    );
                }
                catch (Exception ex)
                {
                    Block("cancel_fixture", ex);
                }
                try
                {
                    var required = Settings(fixture);
                    Set(required, "RequireSourceManifest", true);
                    var noManifest = Run(fixture, required);
                    Record(
                        "unconfirmed_source_manifest_blocks_complete_result",
                        "False",
                        (((string)Get(noManifest, "Status")) == "Проверка выполнена").ToString()
                    );
                    Set(required, "ExpectedLinks", new[] { "AUDIT_MISSING_REQUIRED.rvt" });
                    var missing = Run(fixture, required);
                    Record(
                        "absent_expected_model_blocks_complete_result",
                        "False",
                        (((string)Get(missing, "Status")) == "Проверка выполнена").ToString()
                    );
                }
                catch (Exception ex)
                {
                    Block("manifest_fixture", ex);
                }
                try
                {
                    using (
                        var tx = new Transaction(fixture, "Audit unsupported equipment coverage")
                    )
                    {
                        tx.Start();
                        var equipment = DirectShape.CreateElement(
                            fixture,
                            new ElementId(BuiltInCategory.OST_MechanicalEquipment)
                        );
                        equipment.SetShape(new List<GeometryObject> { ScopeSolid() });
                        tx.Commit();
                    }
                    var equipmentReport = Run(fixture, Settings(fixture));
                    Record(
                        "unsupported_equipment_is_explicitly_registered",
                        "True",
                        (Count(equipmentReport, "Unsupported") > 0).ToString()
                    );
                    Record(
                        "unsupported_equipment_blocks_clean_full_result",
                        "False",
                        (
                            ((string)Get(equipmentReport, "Status")) == "Проверка выполнена"
                        ).ToString()
                    );
                }
                catch (Exception ex)
                {
                    Block("equipment_fixture", ex);
                }
            }
            catch (Exception ex)
            {
                Block("native_fixture_execution", ex);
            }
            finally
            {
                foreach (var doc in isolated.AsEnumerable().Reverse())
                    try
                    {
                        if (doc.IsValidObject && !doc.Equals(source))
                            doc.Close(false);
                    }
                    catch (Exception ex)
                    {
                        Block("fixture_cleanup", ex);
                    }
                Record(
                    "working_document_element_count_unchanged",
                    beforeCount.ToString(),
                    new FilteredElementCollector(source).GetElementCount().ToString()
                );
                Record(
                    "working_document_modified_flag_unchanged",
                    before.ToString(),
                    source.IsModified.ToString()
                );
                File.WriteAllText(
                    Path.Combine(folder, "native-results.json"),
                    new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(results)
                );
            }
        }
    }
}
