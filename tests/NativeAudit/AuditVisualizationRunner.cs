using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;

namespace IndependentVisualAudit
{
    public class Duplicate : IDuplicateTypeNamesHandler
    {
        public DuplicateTypeAction OnDuplicateTypeNamesFound(DuplicateTypeNamesHandlerArgs a)
        {
            return DuplicateTypeAction.UseDestinationTypes;
        }
    }

    public class Runner : IExternalEventHandler
    {
        Action finishAction;
        public static Runner Last;
        public ExternalEvent Event;
        string folder;
        Assembly product;
        readonly List<object> results = new List<object>();

        public static string Start(string folder, string dll)
        {
            Directory.CreateDirectory(folder);
            Last = new Runner { folder = folder, product = Assembly.Load(File.ReadAllBytes(dll)) };
            Last.Event = ExternalEvent.Create(Last);
            return Last.Event.Raise().ToString();
        }

        public string GetName()
        {
            return "Isolated visualization and persistence safety regression";
        }

        object Get(object value, string name)
        {
            return value.GetType().GetField(name).GetValue(value);
        }

        void Set(object value, string name, object data)
        {
            value.GetType().GetField(name).SetValue(value, data);
        }

        void Check(string id, bool ok, object actual)
        {
            results.Add(
                new
                {
                    Id = id,
                    Outcome = ok ? "PASS" : "FAIL",
                    Actual = actual,
                }
            );
        }

        void Dump()
        {
            File.WriteAllText(
                Path.Combine(folder, "visual-results.json"),
                new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(results)
            );
        }

        public void Execute(UIApplication app)
        {
            if (finishAction != null)
            {
                var action = finishAction;
                finishAction = null;
                action();
                return;
            }
            var source = app.ActiveUIDocument.Document;
            string sourcePath = source.PathName;
            var sourceView = source.ActiveView.Id;
            Document fixture = null;
            int sourceEvents = 0;
            EventHandler<Autodesk.Revit.DB.Events.DocumentChangedEventArgs> changed = (s, e) =>
            {
                if (e.GetDocument().Equals(source))
                    sourceEvents++;
            };
            app.Application.DocumentChanged += changed;
            bool deferred = false;
            Action complete = () =>
            {
                try
                {
                    product
                        .GetType("SectionCheck.Visualization")
                        .GetMethod("ClearAll")
                        .Invoke(null, null);
                    if (
                        app.ActiveUIDocument == null
                        || !app.ActiveUIDocument.Document.Equals(source)
                    )
                        app.OpenAndActivateDocument(sourcePath);
                    app.ActiveUIDocument.ActiveView = source.GetElement(sourceView) as View;
                    if (fixture != null && fixture.IsValidObject && !fixture.Equals(source))
                        fixture.Close(false);
                }
                catch (Exception ex)
                {
                    results.Add(
                        new
                        {
                            Id = "restore_original_document",
                            Outcome = "BLOCKED",
                            Actual = ex.Message,
                        }
                    );
                }
                app.Application.DocumentChanged -= changed;
                Check("working_document_change_events", sourceEvents == 0, sourceEvents);
                Dump();
            };
            try
            {
                if (String.IsNullOrEmpty(sourcePath))
                    throw new InvalidOperationException(
                        "Cannot restore an unsaved source document automatically."
                    );
                fixture = app.Application.NewProjectDocument(UnitSystem.Metric);
                var seed = new FilteredElementCollector(source)
                    .OfClass(typeof(Pipe))
                    .Cast<Pipe>()
                    .First();
                using (var tx = new Transaction(fixture, "Independent visualization fixture"))
                {
                    tx.Start();
                    var options = new CopyPasteOptions();
                    options.SetDuplicateTypeNamesHandler(new Duplicate());
                    var copied = ElementTransformUtils.CopyElements(
                        source,
                        new[] { seed.Id },
                        fixture,
                        Transform.Identity,
                        options
                    );
                    var copy = copied.Select(fixture.GetElement).OfType<Pipe>().First();
                    var pipeType = copy.GetTypeId();
                    fixture.Delete(copy.Id);
                    var level = Level.Create(fixture, -10);
                    level.Name = "AUDIT Подвал";
                    Level.Create(fixture, 0).Name = "AUDIT Этаж 1";
                    var system = PipingSystemType.Create(
                        fixture,
                        MEPSystemClassification.DomesticColdWater,
                        "AUDIT Water"
                    );
                    Pipe.Create(
                        fixture,
                        system.Id,
                        pipeType,
                        level.Id,
                        new XYZ(-3, 0, -5),
                        new XYZ(3, 0, -5)
                    );
                    Pipe.Create(
                        fixture,
                        system.Id,
                        pipeType,
                        level.Id,
                        new XYZ(0, -3, -5),
                        new XYZ(0, 3, -5)
                    );
                    var family = new FilteredElementCollector(fixture)
                        .OfClass(typeof(ViewFamilyType))
                        .Cast<ViewFamilyType>()
                        .First(t => t.ViewFamily == ViewFamily.FloorPlan);
                    ViewPlan.Create(fixture, family.Id, level.Id).Name = "AUDIT сводный подвал";
                    tx.Commit();
                }
                string file = Path.Combine(folder, "visual-only.rvt");
                fixture.SaveAs(file, new SaveAsOptions { OverwriteExistingFile = true });
                fixture.Close(false);
                fixture = app.OpenAndActivateDocument(file).Document;
                var settings = Activator.CreateInstance(product.GetType("SectionCheck.Settings"));
                Set(settings, "RequireSourceManifest", false);
                Set(settings, "RequiredGroups", new[] { "Водопровод" });
                Set(settings, "EnabledPairs", new List<string> { "Водопровод — Водопровод" });
                Set(settings, "UseGridSectionBounds", false);
                var basement = new FilteredElementCollector(fixture)
                    .OfClass(typeof(Level))
                    .Cast<Level>()
                    .First(l => l.Name == "AUDIT Подвал");
                Set(settings, "SelectedLevelKeys", new List<string> { basement.UniqueId });
                var scope = Activator.CreateInstance(product.GetType("SectionCheck.ScopeOverride"));
                Set(scope, "Model", fixture.ProjectInformation.UniqueId);
                Set(scope, "Section", "11");
                Set(scope, "LevelKey", basement.UniqueId);
                Set(
                    scope,
                    "PolygonMm",
                    new[]
                    {
                        new[] { -3048d, -3048d },
                        new[] { 3048d, -3048d },
                        new[] { 3048d, 3048d },
                        new[] { -3048d, 3048d },
                    }
                );
                Set(scope, "MinZMm", -3048d);
                Set(scope, "MaxZMm", 0d);
                ((IList)Get(settings, "Scopes")).Add(scope);
                var report = product
                    .GetType("SectionCheck.Engine")
                    .GetMethod("Run")
                    .Invoke(null, new object[] { fixture, "11", settings, null, null });
                var issues = (IList)Get(report, "Remaining");
                Check("visual_fixture_known_collision", issues.Count == 1, issues.Count);
                if (issues.Count != 1)
                    throw new InvalidOperationException("Fixture collision missing");
                var visualization = product.GetType("SectionCheck.Visualization");
                int before = new FilteredElementCollector(fixture).GetElementCount();
                bool modified = fixture.IsModified;
                var issue = issues[0];
                bool shown = (bool)
                    visualization
                        .GetMethod("Show")
                        .Invoke(null, new[] { (object)app, issue, report, settings });
                Check("show_returns_success", shown, shown);
                Check(
                    "show_adds_no_model_elements",
                    before == new FilteredElementCollector(fixture).GetElementCount(),
                    new FilteredElementCollector(fixture).GetElementCount()
                );
                Check(
                    "show_does_not_modify_document",
                    fixture.IsModified == modified,
                    fixture.IsModified
                );
                var states = (IDictionary)
                    visualization
                        .GetField("states", BindingFlags.NonPublic | BindingFlags.Static)
                        .GetValue(null);
                var state = states[fixture];
                var overlay = state.GetType().GetField("Overlay").GetValue(state);
                var pixels = (IList)
                    overlay
                        .GetType()
                        .GetField("pixels", BindingFlags.NonPublic | BindingFlags.Instance)
                        .GetValue(overlay);
                EventHandler<Autodesk.Revit.UI.Events.IdlingEventArgs> finish = null;
                int ticks = 0;
                finish = (sender, args) =>
                {
                    if (++ticks < 2)
                        return;
                    app.Idling -= finish;
                    finishAction = () =>
                    {
                        try
                        {
                            overlay
                                .GetType()
                                .GetMethod(
                                    "RefreshProjection",
                                    BindingFlags.Instance | BindingFlags.NonPublic
                                )
                                .Invoke(overlay, null);
                            Check(
                                "overlay_contains_projected_geometry",
                                pixels.Count > 0,
                                pixels.Count
                            );
                            fixture.Save();
                            visualization.GetMethod("Clear").Invoke(null, new object[] { fixture });
                            Check(
                                "clear_removes_display",
                                !(bool)visualization.GetProperty("HasDisplay").GetValue(null, null),
                                visualization.GetProperty("HasDisplay").GetValue(null, null)
                            );
                            Check(
                                "clear_adds_no_model_elements",
                                before == new FilteredElementCollector(fixture).GetElementCount(),
                                new FilteredElementCollector(fixture).GetElementCount()
                            );
                            app.OpenAndActivateDocument(sourcePath);
                            fixture.Close(false);
                            fixture = app.OpenAndActivateDocument(file).Document;
                            Check(
                                "save_reopen_has_no_detail_curves",
                                !new FilteredElementCollector(fixture)
                                    .OfClass(typeof(CurveElement))
                                    .Cast<CurveElement>()
                                    .Any(c => c is DetailCurve),
                                new FilteredElementCollector(fixture)
                                    .OfClass(typeof(CurveElement))
                                    .GetElementCount()
                            );
                            Check(
                                "save_reopen_element_count_unchanged",
                                before == new FilteredElementCollector(fixture).GetElementCount(),
                                new FilteredElementCollector(fixture).GetElementCount()
                            );
                        }
                        catch (Exception ex)
                        {
                            results.Add(
                                new
                                {
                                    Id = "visual_after_idle",
                                    Outcome = "BLOCKED",
                                    Actual = ex.ToString(),
                                }
                            );
                        }
                        finally
                        {
                            complete();
                        }
                    };
                    Event.Raise();
                };
                app.Idling += finish;
                deferred = true;
            }
            catch (Exception ex)
            {
                results.Add(
                    new
                    {
                        Id = "visual_fixture_execution",
                        Outcome = "BLOCKED",
                        Actual = ex.ToString(),
                    }
                );
            }
            finally
            {
                if (!deferred)
                    complete();
            }
        }
    }
}
