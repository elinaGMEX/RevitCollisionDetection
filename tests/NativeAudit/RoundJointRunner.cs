using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;

namespace IndependentRoundJoints
{
    public class Duplicates : IDuplicateTypeNamesHandler
    {
        public DuplicateTypeAction OnDuplicateTypeNamesFound(DuplicateTypeNamesHandlerArgs args)
        {
            return DuplicateTypeAction.UseDestinationTypes;
        }
    }

    public class Reload : IFamilyLoadOptions
    {
        public bool OnFamilyFound(bool used, out bool overwrite)
        {
            overwrite = true;
            return true;
        }

        public bool OnSharedFamilyFound(
            Family family,
            bool used,
            out FamilySource source,
            out bool overwrite
        )
        {
            source = FamilySource.Family;
            overwrite = true;
            return true;
        }
    }

    public class Runner : IExternalEventHandler
    {
        public static Runner Last;
        public ExternalEvent Event;
        string folder;
        Assembly product;
        int[][] seeds;
        readonly List<object> results = new List<object>();
        readonly List<Document> docs = new List<Document>();
        int changes;
        Document source;

        public static string Start(string folder, string dll, int[][] seeds)
        {
            Directory.CreateDirectory(folder);
            Last = new Runner
            {
                folder = folder,
                product = Assembly.Load(File.ReadAllBytes(dll)),
                seeds = seeds,
            };
            Last.Event = ExternalEvent.Create(Last);
            return Last.Event.Raise().ToString();
        }

        public string GetName()
        {
            return "Isolated generic round joint regression";
        }

        void Dump(string name, object data)
        {
            File.WriteAllText(
                Path.Combine(folder, name),
                new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(data)
            );
        }

        void Check(string id, bool value, object actual)
        {
            results.Add(
                new
                {
                    Id = id,
                    Outcome = value ? "PASS" : "FAIL",
                    Actual = actual,
                }
            );
            Dump("results.json", results);
        }

        void Block(string id, Exception ex)
        {
            results.Add(
                new
                {
                    Id = id,
                    Outcome = "BLOCKED",
                    Actual = ex.ToString(),
                }
            );
            Dump("results.json", results);
        }

        int Count(object result, string name)
        {
            return (int)result.GetType().GetProperty(name).GetValue(result, null);
        }

        List<Solid> Parts(Element e)
        {
            var parts = new List<Solid>();
            Action<GeometryElement> walk = null;
            walk = g =>
            {
                foreach (GeometryObject o in g)
                {
                    var s = o as Solid;
                    if (s != null && s.Volume > 0)
                        parts.Add(s);
                    var i = o as GeometryInstance;
                    if (i != null)
                        walk(i.GetInstanceGeometry());
                }
            };
            walk(
                e.get_Geometry(
                    new Options
                    {
                        DetailLevel = ViewDetailLevel.Fine,
                        IncludeNonVisibleObjects = true,
                    }
                )
            );
            return parts;
        }

        bool Actual(Element a, Element b)
        {
            foreach (var x in Parts(a))
            foreach (var y in Parts(b))
                try
                {
                    if (
                        BooleanOperationsUtils
                            .ExecuteBooleanOperation(x, y, BooleanOperationsType.Intersect)
                            .Volume
                        > 0.01 / Math.Pow(304.8, 3)
                    )
                        return true;
                }
                catch { }
            return false;
        }

        double Volume(Element a, Element b)
        {
            return Parts(a)
                .Sum(x =>
                    Parts(b)
                        .Sum(y =>
                            BooleanOperationsUtils
                                .ExecuteBooleanOperation(x, y, BooleanOperationsType.Intersect)
                                .Volume * Math.Pow(304.8, 3)
                        )
                );
        }

        XYZ OverlapPoint(Element a, Element b)
        {
            foreach (var x in Parts(a))
            foreach (var y in Parts(b))
                try
                {
                    var cut = BooleanOperationsUtils.ExecuteBooleanOperation(
                        x,
                        y,
                        BooleanOperationsType.Intersect
                    );
                    if (cut.Volume > 0.01 / Math.Pow(304.8, 3))
                        return cut.ComputeCentroid();
                }
                catch { }
            throw new InvalidOperationException(
                "No positive reference intersection for the near-joint negative control."
            );
        }

        void Positive(UIApplication app, int[] seed, int index)
        {
            var doc = app.Application.NewProjectDocument(UnitSystem.Metric);
            docs.Add(doc);
            FamilyInstance fitting;
            Pipe pipe;
            using (var tx = new Transaction(doc, "Copy independent round joint fixture"))
            {
                tx.Start();
                var original = source.GetElement(new ElementId(seed[0]));
                var box = original.get_BoundingBox(null);
                var shift = Transform.CreateTranslation(-(box.Min + box.Max) / 2);
                var options = new CopyPasteOptions();
                options.SetDuplicateTypeNamesHandler(new Duplicates());
                var copied = ElementTransformUtils.CopyElements(
                    source,
                    seed.Select(id => new ElementId(id)).ToArray(),
                    doc,
                    shift,
                    options
                );
                fitting = copied.Select(doc.GetElement).OfType<FamilyInstance>().Single();
                pipe = copied.Select(doc.GetElement).OfType<Pipe>().Single();
                tx.Commit();
            }
            string label = "case_" + index + "_" + fitting.Symbol.FamilyName;
            var baseline = JointProbe.Pair(
                doc,
                fitting.Id.IntegerValue,
                pipe.Id.IntegerValue,
                product
            );
            Dump("case-" + index + "-baseline.json", baseline);
            Check(
                label + "_standard_joint_no_collision",
                Count(baseline, "Remaining") == 0,
                Count(baseline, "Remaining")
            );
            Check(
                label + "_standard_joint_fully_verified",
                Count(baseline, "Unverified") == 0,
                Count(baseline, "Unverified")
            );
            var transform = Transform
                .CreateTranslation(new XYZ(7, 4, 3))
                .Multiply(Transform.CreateRotation(XYZ.BasisZ, Math.PI / 5));
            var linked = JointProbe.Pair(
                doc,
                fitting.Id.IntegerValue,
                pipe.Id.IntegerValue,
                product,
                transform
            );
            Check(
                label + "_transformed_context_preserves_result",
                Count(linked, "Remaining") == 0 && Count(linked, "Unverified") == 0,
                new
                {
                    Remaining = Count(linked, "Remaining"),
                    Unverified = Count(linked, "Unverified"),
                }
            );
            using (var tx = new Transaction(doc, "Rotate and move copied joint"))
            {
                tx.Start();
                var ids = new[] { fitting.Id, pipe.Id };
                ElementTransformUtils.RotateElements(
                    doc,
                    ids,
                    Line.CreateBound(XYZ.Zero, XYZ.BasisZ),
                    Math.PI / 3
                );
                ElementTransformUtils.MoveElements(doc, ids, new XYZ(5, 3, 2));
                tx.Commit();
            }
            var moved = JointProbe.Pair(
                doc,
                fitting.Id.IntegerValue,
                pipe.Id.IntegerValue,
                product
            );
            Check(
                label + "_rotated_translated_joint_preserves_result",
                Count(moved, "Remaining") == 0 && Count(moved, "Unverified") == 0,
                new
                {
                    Remaining = Count(moved, "Remaining"),
                    Unverified = Count(moved, "Unverified"),
                }
            );
            Pipe foreign;
            var location = (LocationCurve)pipe.Location;
            var point = Parts(pipe).OrderByDescending(s => s.Volume).First().ComputeCentroid();
            var direction = ((Line)location.Curve).Direction;
            var cross = direction
                .CrossProduct(Math.Abs(direction.Z) < .9 ? XYZ.BasisZ : XYZ.BasisX)
                .Normalize();
            using (var tx = new Transaction(doc, "Unconnected crossing pipe near joint"))
            {
                tx.Start();
                var system = PipingSystemType.Create(
                    doc,
                    MEPSystemClassification.Sanitary,
                    "Control sewer"
                );
                var level = new FilteredElementCollector(doc)
                    .OfClass(typeof(Level))
                    .Cast<Level>()
                    .First();
                foreign = Pipe.Create(
                    doc,
                    system.Id,
                    pipe.GetTypeId(),
                    level.Id,
                    point - cross,
                    point + cross
                );
                foreign.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).Set(pipe.Diameter);
                tx.Commit();
            }
            Check(
                label + "_foreign_pipe_has_actual_overlap",
                Actual(foreign, pipe),
                foreign.Id.IntegerValue
            );
            var foreignReport = JointProbe.Pair(
                doc,
                foreign.Id.IntegerValue,
                pipe.Id.IntegerValue,
                product
            );
            Check(
                label + "_unconnected_same_system_crossing_retained",
                Count(foreignReport, "Remaining") > 0,
                Count(foreignReport, "Remaining")
            );
            using (var tx = new Transaction(doc, "Remove own foreign control"))
            {
                tx.Start();
                doc.Delete(foreign.Id);
                tx.Commit();
            }
            // Since 0.1.14 the user explicitly excludes the whole directly connected pair.
            if (index == seeds.Length - 1)
                ExtraBody(doc, fitting, pipe, label);
            else
            {
                Pipe duplicate;
                using (
                    var tx = new Transaction(
                        doc,
                        "Create an unconnected pipe deliberately extending into the fitting"
                    )
                )
                {
                    tx.Start();
                    var level = new FilteredElementCollector(doc)
                        .OfClass(typeof(Level))
                        .Cast<Level>()
                        .First();
                    var system = new FilteredElementCollector(doc)
                        .OfClass(typeof(PipingSystemType))
                        .Cast<PipingSystemType>()
                        .First(t => t.SystemClassification == MEPSystemClassification.Sanitary);
                    double insertion = 100 / 304.8;
                    duplicate = Pipe.Create(
                        doc,
                        system.Id,
                        pipe.GetTypeId(),
                        level.Id,
                        location.Curve.GetEndPoint(0) - direction * insertion,
                        location.Curve.GetEndPoint(1) + direction * insertion
                    );
                    duplicate
                        .get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM)
                        .Set(pipe.Diameter);
                    tx.Commit();
                }
                bool unconnected = !duplicate
                    .ConnectorManager.Connectors.Cast<Connector>()
                    .Any(c => c.IsConnected);
                Check(label + "_duplicate_pipe_has_no_connections", unconnected, unconnected);
                bool overlap = Actual(fitting, duplicate);
                Check(label + "_disconnected_geometry_still_overlaps", overlap, overlap);
                var disconnected = JointProbe.Pair(
                    doc,
                    fitting.Id.IntegerValue,
                    duplicate.Id.IntegerValue,
                    product
                );
                Check(
                    label + "_disconnected_overlap_not_exempt",
                    Count(disconnected, "Remaining") > 0,
                    Count(disconnected, "Remaining")
                );
            }
            doc.Close(false);
        }

        void ExtraBody(Document doc, FamilyInstance fitting, Pipe pipe, string label)
        {
            double before = Volume(fitting, pipe);
            var curve = ((LocationCurve)pipe.Location).Curve;
            var center = curve.Evaluate(.5, true);
            var local = fitting.GetTransform().Inverse.OfPoint(center);
            double half = 5 / 304.8;
            var family = doc.EditFamily(fitting.Symbol.Family);
            docs.Add(family);
            using (
                var tx = new Transaction(
                    family,
                    "Add an independently measured collision outside the sleeve"
                )
            )
            {
                tx.Start();
                var manager = family.FamilyManager;
                manager.CurrentType = manager
                    .Types.Cast<FamilyType>()
                    .First(t => t.Name == fitting.Symbol.Name);
                foreach (FamilyParameter p in manager.Parameters)
                {
                    if (
                        p.StorageType != StorageType.Double
                        || p.IsReadOnly
                        || p.IsDeterminedByFormula
                    )
                        continue;
                    var value = fitting.LookupParameter(p.Definition.Name)
                        ?? fitting.Symbol.LookupParameter(p.Definition.Name);
                    if (value != null && value.StorageType == StorageType.Double)
                        manager.Set(p, value.AsDouble());
                }
                family.Regenerate();
                var plane = SketchPlane.Create(
                    family,
                    Plane.CreateByNormalAndOrigin(XYZ.BasisZ, local - XYZ.BasisZ * half)
                );
                var points = new[]
                {
                    local + new XYZ(-half, -half, -half),
                    local + new XYZ(half, -half, -half),
                    local + new XYZ(half, half, -half),
                    local + new XYZ(-half, half, -half),
                };
                var outline = new CurveArray();
                for (int i = 0; i < 4; i++)
                    outline.Append(Line.CreateBound(points[i], points[(i + 1) % 4]));
                var loops = new CurveArrArray();
                loops.Append(outline);
                family.FamilyCreate.NewExtrusion(true, loops, plane, 2 * half);
                tx.Commit();
            }
            family.LoadFamily(doc, new Reload());
            family.Close(false);
            double after = Volume(fitting, pipe);
            Dump("added-solid-volume.json", new { Before = before, After = after });
            Check(
                label + "_extra_solid_actually_increases_overlap",
                after > before + 1,
                new { Before = before, After = after }
            );
            var changed = JointProbe.Pair(
                doc,
                fitting.Id.IntegerValue,
                pipe.Id.IntegerValue,
                product
            );
            Dump("same-connected-pair-extra-body.json", changed);
            Check(
                label + "_same_connected_pair_excluded_by_explicit_policy",
                Count(changed, "Remaining") == 0 && Count(changed, "Unverified") == 0,
                Count(changed, "Remaining")
            );
        }

        void Changed(object sender, Autodesk.Revit.DB.Events.DocumentChangedEventArgs e)
        {
            if (e.GetDocument().Equals(source))
                changes++;
        }

        public void Execute(UIApplication app)
        {
            source = app.ActiveUIDocument.Document;
            int count = new FilteredElementCollector(source).GetElementCount();
            bool modified = source.IsModified;
            app.Application.DocumentChanged += Changed;
            try
            {
                for (int i = 0; i < seeds.Length; i++)
                    try
                    {
                        Positive(app, seeds[i], i);
                    }
                    catch (Exception ex)
                    {
                        Block("fixture_" + i, ex);
                    }
            }
            finally
            {
                foreach (var d in docs.AsEnumerable().Reverse())
                    try
                    {
                        if (d.IsValidObject && !d.Equals(source))
                            d.Close(false);
                    }
                    catch (Exception ex)
                    {
                        Block("cleanup", ex);
                    }
                app.Application.DocumentChanged -= Changed;
                Check("working_document_change_events", changes == 0, changes);
                Check(
                    "working_document_element_count_unchanged",
                    count == new FilteredElementCollector(source).GetElementCount(),
                    new FilteredElementCollector(source).GetElementCount()
                );
                Check(
                    "working_document_modified_state_unchanged",
                    modified == source.IsModified,
                    source.IsModified
                );
            }
        }
    }
}
