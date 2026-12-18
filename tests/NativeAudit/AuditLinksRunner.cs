using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;

namespace IndependentAuditLinks
{
    public class Observation
    {
        public string Id,
            Expected,
            Actual,
            Outcome;
    }

    public class Duplicates : IDuplicateTypeNamesHandler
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
        Assembly product;
        string folder;
        UIApplication app;
        Document source;
        readonly List<Document> docs = new List<Document>();
        readonly List<Observation> results = new List<Observation>();
        double diameter;
        ElementId lastPipeType,
            lastSystem,
            lastLevel;
        string sourceA,
            sourceB,
            midFile;
        int sourceChangeEvents;
        int mode;

        public static string Start(string folder, string plugin)
        {
            Last = new Runner
            {
                folder = Path.GetFullPath(folder),
                product = Assembly.Load(File.ReadAllBytes(plugin)),
            };
            Directory.CreateDirectory(Last.folder);
            Last.Event = ExternalEvent.Create(Last);
            return Last.Event.Raise().ToString();
        }

        public static string StartFocus(string folder, string plugin)
        {
            Last = new Runner
            {
                folder = Path.GetFullPath(folder),
                product = Assembly.Load(File.ReadAllBytes(plugin)),
                mode = 1,
            };
            Directory.CreateDirectory(Last.folder);
            Last.sourceA = Path.Combine(Last.folder, "audit-source-A.rvt");
            Last.Event = ExternalEvent.Create(Last);
            return Last.Event.Raise().ToString();
        }

        public static string StartNetworks(string folder, string plugin)
        {
            Last = new Runner
            {
                folder = Path.GetFullPath(folder),
                product = Assembly.Load(File.ReadAllBytes(plugin)),
                mode = 2,
            };
            Directory.CreateDirectory(Last.folder);
            Last.Event = ExternalEvent.Create(Last);
            return Last.Event.Raise().ToString();
        }

        public static string StartZones(string folder, string plugin)
        {
            Last = new Runner
            {
                folder = Path.GetFullPath(folder),
                product = Assembly.Load(File.ReadAllBytes(plugin)),
                mode = 3,
            };
            Directory.CreateDirectory(Last.folder);
            Last.Event = ExternalEvent.Create(Last);
            return Last.Event.Raise().ToString();
        }

        void Dump(string name, object report)
        {
            File.WriteAllText(
                Path.Combine(folder, name),
                (string)
                    product
                        .GetType("SectionCheck.Json")
                        .GetMethod("Write")
                        .Invoke(null, new object[] { report })
            );
        }

        public string GetName()
        {
            return "Independent audit: isolated links, worksets and coordinate fixtures";
        }

        object New(string type)
        {
            return Activator.CreateInstance(product.GetType("SectionCheck." + type), true);
        }

        IList List(string type)
        {
            return (IList)
                Activator.CreateInstance(
                    typeof(List<>).MakeGenericType(product.GetType("SectionCheck." + type))
                );
        }

        object Get(object value, string field)
        {
            return value.GetType().GetField(field).GetValue(value);
        }

        void Set(object value, string field, object data)
        {
            value.GetType().GetField(field).SetValue(value, data);
        }

        string Model(Document doc)
        {
            return doc.ProjectInformation.UniqueId;
        }

        int Count(object r, string field)
        {
            return ((IList)Get(r, field)).Count;
        }

        void Record(string id, string expected, string actual)
        {
            results.Add(
                new Observation
                {
                    Id = id,
                    Expected = expected,
                    Actual = actual,
                    Outcome = expected == actual ? "PASS" : "FAIL",
                }
            );
            Flush(id);
        }

        void Block(string id, Exception ex)
        {
            results.Add(
                new Observation
                {
                    Id = id,
                    Expected = "Executed in isolated fixture",
                    Actual = ex.ToString(),
                    Outcome = "BLOCKED",
                }
            );
            Flush(id);
        }

        void Flush(string step)
        {
            File.WriteAllText(
                Path.Combine(folder, "links-progress.json"),
                new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(
                    new { Step = step, Results = results }
                )
            );
        }

        void Save(Document doc, string name)
        {
            if (doc.Equals(source))
                throw new InvalidOperationException(
                    "Source document is never saved by audit tests."
                );
            var path = Path.GetFullPath(Path.Combine(folder, name));
            if (
                !path.StartsWith(
                    folder + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase
                )
            )
                throw new InvalidOperationException("Fixture path escapes audit directory");
            doc.SaveAs(
                path,
                new SaveAsOptions { OverwriteExistingFile = true, MaximumBackups = 1 }
            );
        }

        Document Blank(bool seed)
        {
            var doc = app.Application.NewProjectDocument(UnitSystem.Metric);
            docs.Add(doc);
            using (var tx = new Transaction(doc, "Audit fixture setup"))
            {
                tx.Start();
                if (seed)
                {
                    var original = new FilteredElementCollector(source)
                        .OfClass(typeof(Pipe))
                        .Cast<Pipe>()
                        .First(p => p.Diameter > 10 / 304.8 && p.Diameter < 80 / 304.8);
                    diameter = original.Diameter;
                    var options = new CopyPasteOptions();
                    options.SetDuplicateTypeNamesHandler(new Duplicates());
                    var copied = ElementTransformUtils.CopyElements(
                        source,
                        new List<ElementId> { original.Id },
                        doc,
                        Transform.Identity,
                        options
                    );
                    var pipe = copied.Select(doc.GetElement).OfType<Pipe>().First();
                    lastPipeType = pipe.GetTypeId();
                    doc.Delete(pipe.Id);
                    lastSystem = PipingSystemType
                        .Create(doc, MEPSystemClassification.DomesticColdWater, "AUDIT Water")
                        .Id;
                }
                var level = Level.Create(doc, -10);
                level.Name = "AUDIT Подвал";
                lastLevel = level.Id;
                Level.Create(doc, 0).Name = "AUDIT Этаж 1";
                tx.Commit();
            }
            return doc;
        }

        Pipe AddPipe(Document doc, XYZ start, XYZ end)
        {
            var pipe = Pipe.Create(doc, lastSystem, lastPipeType, lastLevel, start, end);
            pipe.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).Set(diameter);
            return pipe;
        }

        ElementId LinkType(Document doc, string file)
        {
            return RevitLinkType
                .Create(
                    doc,
                    ModelPathUtils.ConvertUserVisiblePathToModelPath(file),
                    new RevitLinkOptions(false)
                )
                .ElementId;
        }

        RevitLinkInstance AddLink(
            Document doc,
            string file,
            double rotation,
            XYZ translation,
            bool attach = false
        )
        {
            var typeId = LinkType(doc, file);
            if (attach)
                ((RevitLinkType)doc.GetElement(typeId)).AttachmentType = AttachmentType.Attachment;
            var link = RevitLinkInstance.Create(doc, typeId);
            if (rotation != 0)
                ElementTransformUtils.RotateElement(
                    doc,
                    link.Id,
                    Line.CreateBound(XYZ.Zero, XYZ.BasisZ),
                    rotation
                );
            if (translation.GetLength() > 0)
                ElementTransformUtils.MoveElement(doc, link.Id, translation);
            return link;
        }

        object Settings(Document doc)
        {
            var level = new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .First(l => l.Name == "AUDIT Подвал");
            var settings = New("Settings");
            Set(settings, "RequireSourceManifest", false);
            Set(settings, "RequiredGroups", new[] { "Водопровод" });
            Set(settings, "EnabledPairs", new List<string> { "Водопровод — Водопровод" });
            Set(settings, "SelectedLevelKeys", new List<string> { level.UniqueId });
            Set(settings, "UseGridSectionBounds", false);
            var scope = New("ScopeOverride");
            Set(scope, "Model", Model(doc));
            Set(scope, "Section", "11");
            Set(scope, "LevelKey", level.UniqueId);
            Set(
                scope,
                "PolygonMm",
                new[]
                {
                    new[] { -6096d, -6096d },
                    new[] { 9144d, -6096d },
                    new[] { 9144d, 9144d },
                    new[] { -6096d, 9144d },
                }
            );
            Set(scope, "MinZMm", -3048d);
            Set(scope, "MaxZMm", 0d);
            var list = List("ScopeOverride");
            list.Add(scope);
            Set(settings, "Scopes", list);
            return settings;
        }

        object Run(Document doc, object settings = null)
        {
            return product
                .GetType("SectionCheck.Engine")
                .GetMethod("Run")
                .Invoke(null, new object[] { doc, "11", settings ?? Settings(doc), null, null });
        }

        void Sources()
        {
            var doc = Blank(true);
            using (var tx = new Transaction(doc, "Audit source pipe"))
            {
                tx.Start();
                AddPipe(doc, new XYZ(-3, 0, -5), new XYZ(3, 0, -5));
                tx.Commit();
            }
            sourceA = Path.Combine(folder, "audit-source-A.rvt");
            sourceB = Path.Combine(folder, "audit-source-B.rvt");
            Save(doc, "audit-source-A.rvt");
            Save(doc, "audit-source-B.rvt");
            doc.Close(false);
        }

        void DirectLinks()
        {
            var host = Blank(false);
            RevitLinkInstance first,
                second;
            using (var tx = new Transaction(host, "Audit two independent linked files"))
            {
                tx.Start();
                first = AddLink(host, sourceA, 0, XYZ.Zero);
                second = AddLink(host, sourceB, Math.PI / 2, XYZ.Zero);
                tx.Commit();
            }
            var report = Run(host);
            Record(
                "two_linked_files_are_both_collected",
                "2",
                Count(report, "Inventory").ToString()
            );
            Record(
                "two_linked_files_crossing_is_detected",
                "1",
                Count(report, "Remaining").ToString()
            );
            Record(
                "two_linked_files_geometry_is_verified",
                "0",
                Count(report, "Unverified").ToString()
            );
            var repeated = Blank(false);
            using (var tx = new Transaction(repeated, "Audit repeated link instances"))
            {
                tx.Start();
                var id = LinkType(repeated, sourceA);
                RevitLinkInstance.Create(repeated, id);
                var other = RevitLinkInstance.Create(repeated, id);
                ElementTransformUtils.RotateElement(
                    repeated,
                    other.Id,
                    Line.CreateBound(XYZ.Zero, XYZ.BasisZ),
                    Math.PI / 2
                );
                tx.Commit();
            }
            var repeat = Run(repeated);
            Record(
                "repeated_instances_keep_distinct_inventory_keys",
                "2",
                Count(repeat, "Inventory").ToString()
            );
            Record(
                "repeated_instances_have_one_collision_pair",
                "1",
                Count(repeat, "Remaining").ToString()
            );
            var all = new List<string>();
            foreach (
                var name in new[] { "audit-head-VK.rvt", "audit-head-OV.rvt", "audit-head-EO.rvt" }
            )
            {
                var root = Blank(false);
                using (var tx = new Transaction(root, "Audit equivalent model composition"))
                {
                    tx.Start();
                    AddLink(root, sourceA, 0, XYZ.Zero);
                    AddLink(root, sourceB, Math.PI / 2, XYZ.Zero);
                    tx.Commit();
                }
                Save(root, name);
                var result = Run(root);
                all.Add(
                    Count(result, "Inventory")
                        + "/"
                        + Count(result, "Remaining")
                        + "/"
                        + Count(result, "Unverified")
                );
            }
            Record(
                "equivalent_VK_OV_EO_fixture_compositions_match",
                "1",
                all.Distinct().Count().ToString()
            );
            ((RevitLinkType)host.GetElement(first.GetTypeId())).Unload(null);
            var unloaded = Run(host);
            Record(
                "unloaded_required_link_prevents_complete_result",
                "False",
                (((string)Get(unloaded, "Status")) == "Проверка выполнена").ToString()
            );
            Record(
                "unloaded_required_link_has_a_diagnostic",
                "True",
                (((IEnumerable)Get(unloaded, "Limitations")).Cast<object>().Any()).ToString()
            );
        }

        void Nested()
        {
            var mid = Blank(false);
            using (var tx = new Transaction(mid, "Audit nested attachment"))
            {
                tx.Start();
                AddLink(mid, sourceA, 0, new XYZ(5, 0, 0), true);
                tx.Commit();
            }
            midFile = Path.Combine(folder, "audit-middle.rvt");
            Save(mid, "audit-middle.rvt");
            mid.Close(false);
            var root = Blank(true);
            using (var tx = new Transaction(root, "Audit transformed nested attachment"))
            {
                tx.Start();
                AddLink(root, midFile, Math.PI / 2, new XYZ(0, 5, 0));
                AddPipe(root, new XYZ(-2, 10, -5), new XYZ(2, 10, -5));
                tx.Commit();
            }
            var report = Run(root);
            Dump("nested-report.json", report);
            File.WriteAllText(
                Path.Combine(folder, "nested-root-links.json"),
                new JavaScriptSerializer().Serialize(
                    new FilteredElementCollector(root)
                        .OfClass(typeof(RevitLinkInstance))
                        .Cast<RevitLinkInstance>()
                        .Select(link => new
                        {
                            Name = link.Name,
                            Owner = link.Document.Title,
                            Nested = (
                                (RevitLinkType)root.GetElement(link.GetTypeId())
                            ).IsNestedLink,
                            Linked = link.GetLinkDocument() == null
                                ? null
                                : link.GetLinkDocument().Title,
                            UID = link.UniqueId,
                        })
                        .ToArray()
                )
            );
            Record(
                "nested_required_links_have_no_false_missing_diagnostic",
                "0",
                Count(report, "Limitations").ToString()
            );
            Record(
                "nested_attachment_and_host_pipe_collected",
                "2",
                Count(report, "Inventory").ToString()
            );
            Record(
                "nested_attachment_transformed_collision_detected",
                "1",
                Count(report, "Remaining").ToString()
            );
            object linked = null;
            foreach (var info in (IEnumerable)Get(report, "Inventory"))
                if ((string)Get(info, "InstancePath") != "host")
                    linked = info;
            if (linked == null)
                Record("nested_bbox_center_matches_composed_transform", "0,3048,-1524", "missing");
            else
            {
                var min = (double[])Get(linked, "MinMm");
                var max = (double[])Get(linked, "MaxMm");
                var center = min.Zip(max, (a, b) => (a + b) / 2)
                    .Select(v => Math.Round(v, 2))
                    .ToArray();
                Record(
                    "nested_bbox_center_matches_composed_transform",
                    "0,3048,-1524",
                    String.Join(
                        ",",
                        center.Select(v =>
                            v.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        )
                    )
                );
            }
            var repeat = Blank(false);
            using (var tx = new Transaction(repeat, "Audit repeated nested link instances"))
            {
                tx.Start();
                var id = LinkType(repeat, midFile);
                RevitLinkInstance.Create(repeat, id);
                var other = RevitLinkInstance.Create(repeat, id);
                ElementTransformUtils.RotateElement(
                    repeat,
                    other.Id,
                    Line.CreateBound(XYZ.Zero, XYZ.BasisZ),
                    Math.PI / 2
                );
                ElementTransformUtils.MoveElement(repeat, other.Id, new XYZ(5, -5, 0));
                tx.Commit();
            }
            var rr = Run(repeat);
            Record(
                "repeated_nested_instances_are_distinct",
                "2",
                Count(rr, "Inventory").ToString()
            );
            Record(
                "repeated_nested_instances_crossing_detected",
                "1",
                Count(rr, "Remaining").ToString()
            );
            var overlay = Blank(false);
            using (var tx = new Transaction(overlay, "Audit nested overlay"))
            {
                tx.Start();
                AddLink(overlay, sourceA, 0, new XYZ(5, 0, 0), false);
                tx.Commit();
            }
            var overlayFile = Path.Combine(folder, "audit-overlay-middle.rvt");
            Save(overlay, "audit-overlay-middle.rvt");
            overlay.Close(false);
            var overlayRoot = Blank(true);
            using (var tx = new Transaction(overlayRoot, "Audit effective overlay scope"))
            {
                tx.Start();
                AddLink(overlayRoot, overlayFile, Math.PI / 2, new XYZ(0, 5, 0));
                AddPipe(overlayRoot, new XYZ(-2, 10, -5), new XYZ(2, 10, -5));
                tx.Commit();
            }
            var omitted = Run(overlayRoot);
            Record(
                "nested_overlay_is_excluded_by_default",
                "1",
                Count(omitted, "Inventory").ToString()
            );
        }

        void Worksets()
        {
            var doc = Blank(true);
            doc.EnableWorksharing("AUDIT Shared Levels", "AUDIT Open");
            WorksetId closed;
            using (var tx = new Transaction(doc, "Audit workset visibility"))
            {
                tx.Start();
                var table = doc.GetWorksetTable();
                var open = table.GetActiveWorksetId();
                var first = AddPipe(doc, new XYZ(-3, 0, -5), new XYZ(3, 0, -5));
                first.get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM).Set(open.IntegerValue);
                var ws = Workset.Create(doc, "AUDIT Closed");
                closed = ws.Id;
                var second = AddPipe(doc, new XYZ(0, -3, -5), new XYZ(0, 3, -5));
                second
                    .get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM)
                    .Set(closed.IntegerValue);
                tx.Commit();
            }
            var path = Path.Combine(folder, "audit-worksets.rvt");
            var options = new SaveAsOptions { OverwriteExistingFile = true, MaximumBackups = 1 };
            options.SetWorksharingOptions(new WorksharingSaveAsOptions { SaveAsCentral = true });
            doc.SaveAs(path, options);
            doc.Close(false);
            var preview = WorksharingUtils.GetUserWorksetInfo(
                ModelPathUtils.ConvertUserVisiblePathToModelPath(path)
            );
            var closedId = preview.First(w => w.Name == "AUDIT Closed").Id;
            var config = new WorksetConfiguration(WorksetConfigurationOption.OpenAllWorksets);
            config.Close(new List<WorksetId> { closedId });
            var openOptions = new OpenOptions
            {
                DetachFromCentralOption = DetachFromCentralOption.DetachAndPreserveWorksets,
            };
            openOptions.SetOpenWorksetsConfiguration(config);
            var reopened = app.Application.OpenDocumentFile(
                ModelPathUtils.ConvertUserVisiblePathToModelPath(path),
                openOptions
            );
            docs.Add(reopened);
            var closedWorkset = new FilteredWorksetCollector(reopened)
                .OfKind(WorksetKind.UserWorkset)
                .First(w => w.Name == "AUDIT Closed");
            Record("fixture_workset_is_actually_closed", "False", closedWorkset.IsOpen.ToString());
            if (closedWorkset.IsOpen)
                throw new InvalidOperationException(
                    "Revit did not apply the requested closed workset state."
                );
            var report = Run(reopened);
            Dump("closed-workset-report.json", report);
            Record(
                "closed_workset_cannot_produce_a_clean_result",
                "False",
                (
                    ((string)Get(report, "Status")) == "Проверка выполнена"
                    && Count(report, "Remaining") == 0
                ).ToString()
            );
        }

        void Networks()
        {
            foreach (bool tray in new[] { false, true })
            {
                string label = tray ? "tray" : "duct";
                try
                {
                    var seed = app
                        .Application.Documents.Cast<Document>()
                        .SelectMany(d =>
                            new FilteredElementCollector(d)
                                .OfClass(tray ? typeof(CableTray) : typeof(Duct))
                                .Cast<Element>()
                        )
                        .FirstOrDefault();
                    if (seed == null)
                        throw new InvalidOperationException(
                            "No source type of " + label + " is loaded."
                        );
                    var doc = Blank(false);
                    ElementId typeId;
                    using (var tx = new Transaction(doc, "Audit " + label + " type setup"))
                    {
                        tx.Start();
                        var options = new CopyPasteOptions();
                        options.SetDuplicateTypeNamesHandler(new Duplicates());
                        var copied = ElementTransformUtils.CopyElements(
                            seed.Document,
                            new List<ElementId> { seed.Id },
                            doc,
                            Transform.Identity,
                            options
                        );
                        var curve = copied.Select(doc.GetElement).OfType<MEPCurve>().First();
                        typeId = curve.GetTypeId();
                        doc.Delete(curve.Id);
                        tx.Commit();
                    }
                    ElementId systemId = null;
                    if (!tray)
                        using (var tx = new Transaction(doc, "Audit air system"))
                        {
                            tx.Start();
                            systemId = MechanicalSystemType
                                .Create(doc, MEPSystemClassification.SupplyAir, "AUDIT Supply Air")
                                .Id;
                            tx.Commit();
                        }
                    var size = tray
                        ? new[]
                        {
                            BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM,
                            BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM,
                        }
                        : new[]
                        {
                            BuiltInParameter.RBS_CURVE_DIAMETER_PARAM,
                            BuiltInParameter.RBS_CURVE_WIDTH_PARAM,
                            BuiltInParameter.RBS_CURVE_HEIGHT_PARAM,
                        };
                    Func<XYZ, XYZ, MEPCurve> create = (a, b) =>
                    {
                        MEPCurve curve = tray
                            ? (MEPCurve)CableTray.Create(doc, typeId, a, b, lastLevel)
                            : (MEPCurve)Duct.Create(doc, systemId, typeId, lastLevel, a, b);
                        foreach (var parameter in size)
                        {
                            var from = seed.get_Parameter(parameter);
                            var to = curve.get_Parameter(parameter);
                            if (
                                from != null
                                && to != null
                                && !to.IsReadOnly
                                && from.StorageType == StorageType.Double
                            )
                                to.Set(from.AsDouble());
                        }
                        return curve;
                    };
                    using (var tx = new Transaction(doc, "Audit unconnected crossing " + label))
                    {
                        tx.Start();
                        create(new XYZ(-3, 0, -5), new XYZ(3, 0, -5));
                        create(new XYZ(0, -3, -5), new XYZ(0, 3, -5));
                        tx.Commit();
                    }
                    var settings = Settings(doc);
                    string group = tray ? "Кабельные лотки" : "Воздуховоды";
                    Set(settings, "RequiredGroups", new[] { group });
                    Set(settings, "EnabledPairs", new List<string> { group + " — " + group });
                    var crossing = Run(doc, settings);
                    Dump(label + "-crossing-report.json", crossing);
                    Record(
                        label + "_self_crossing_is_detected",
                        "1",
                        Count(crossing, "Remaining").ToString()
                    );
                    Record(
                        label + "_self_crossing_is_verified",
                        "0",
                        Count(crossing, "Unverified").ToString()
                    );
                    using (
                        var tx = new Transaction(
                            doc,
                            "Audit physically connected " + label + " elbow"
                        )
                    )
                    {
                        tx.Start();
                        doc.Delete(
                            new FilteredElementCollector(doc)
                                .OfClass(tray ? typeof(CableTray) : typeof(Duct))
                                .ToElementIds()
                        );
                        var a = create(new XYZ(-4, 0, -5), new XYZ(0, 0, -5));
                        var b = create(new XYZ(0, 0, -5), new XYZ(0, 4, -5));
                        doc.Regenerate();
                        var point = new XYZ(0, 0, -5);
                        var ca = a
                            .ConnectorManager.Connectors.Cast<Connector>()
                            .OrderBy(c => c.Origin.DistanceTo(point))
                            .First();
                        var cb = b
                            .ConnectorManager.Connectors.Cast<Connector>()
                            .OrderBy(c => c.Origin.DistanceTo(point))
                            .First();
                        doc.Create.NewElbowFitting(ca, cb);
                        tx.Commit();
                    }
                    var joined = Run(doc, settings);
                    Dump(label + "-joint-report.json", joined);
                    Record(
                        label + "_standard_elbow_has_no_false_clash",
                        "0",
                        Count(joined, "Remaining").ToString()
                    );
                    Record(
                        label + "_standard_elbow_is_verified",
                        "0",
                        Count(joined, "Unverified").ToString()
                    );
                }
                catch (Exception ex)
                {
                    Block(label + "_fixture", ex);
                }
            }
        }

        List<Solid> ElementSolids(Element element)
        {
            var output = new List<Solid>();
            Action<GeometryElement> walk = null;
            walk = g =>
            {
                if (g == null)
                    return;
                foreach (GeometryObject item in g)
                {
                    var solid = item as Solid;
                    if (solid != null && solid.Volume > 0)
                        output.Add(solid);
                    var instance = item as GeometryInstance;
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
            return output;
        }

        bool ActualIntersection(Element a, Element b)
        {
            return ElementSolids(a)
                .Any(x =>
                    ElementSolids(b)
                        .Any(y =>
                            BooleanOperationsUtils
                                .ExecuteBooleanOperation(x, y, BooleanOperationsType.Intersect)
                                .Volume
                            > 0.01 / Math.Pow(304.8, 3)
                        )
                );
        }

        void FreeZones()
        {
            try
            {
                var seed = app
                    .Application.Documents.Cast<Document>()
                    .SelectMany(d =>
                        new FilteredElementCollector(d)
                            .OfCategory(BuiltInCategory.OST_GenericModel)
                            .OfClass(typeof(FamilyInstance))
                            .Cast<FamilyInstance>()
                    )
                    .FirstOrDefault(f => f.Symbol.FamilyName == "Обобщенные модели 1");
                if (seed == null)
                    throw new InvalidOperationException(
                        "The confirmed evacuation family is not loaded."
                    );
                var doc = Blank(true);
                FamilyInstance cube;
                Pipe pipe;
                using (var tx = new Transaction(doc, "Audit evacuation volume fixture"))
                {
                    tx.Start();
                    var options = new CopyPasteOptions();
                    options.SetDuplicateTypeNamesHandler(new Duplicates());
                    var copied = ElementTransformUtils.CopyElements(
                        seed.Document,
                        new List<ElementId> { seed.Id },
                        doc,
                        Transform.Identity,
                        options
                    );
                    cube = copied
                        .Select(doc.GetElement)
                        .OfType<FamilyInstance>()
                        .First(f => f.Symbol.FamilyName.StartsWith("Обобщенные модели"));
                    doc.Regenerate();
                    var solid = ElementSolids(cube).First();
                    var vertex = solid.Edges.Cast<Edge>().First().AsCurve().GetEndPoint(0);
                    var box = cube.get_BoundingBox(null);
                    var point = new XYZ(vertex.X, vertex.Y, (box.Min.Z + box.Max.Z) / 2);
                    pipe = AddPipe(doc, point - XYZ.BasisX, point + XYZ.BasisX);
                    tx.Commit();
                }
                var bbox = cube.get_BoundingBox(null);
                var settings = Settings(doc);
                Set(settings, "EnabledPairs", new List<string> { "Водопровод — Пути эвакуации" });
                var rule = New("ZoneFamilyRule");
                Set(rule, "HostModel", Model(doc));
                Set(rule, "SourceModel", Model(doc));
                Set(rule, "Family", cube.Symbol.FamilyName);
                Set(rule, "Type", cube.Symbol.Name);
                Set(rule, "Group", "Пути эвакуации");
                var rules = List("ZoneFamilyRule");
                rules.Add(rule);
                Set(settings, "ZoneFamilies", rules);
                var scope = ((IList)Get(settings, "Scopes"))[0];
                Set(
                    scope,
                    "PolygonMm",
                    new[]
                    {
                        new[] { (bbox.Min.X - 2) * 304.8, (bbox.Min.Y - 2) * 304.8 },
                        new[] { (bbox.Max.X + 2) * 304.8, (bbox.Min.Y - 2) * 304.8 },
                        new[] { (bbox.Max.X + 2) * 304.8, (bbox.Max.Y + 2) * 304.8 },
                        new[] { (bbox.Min.X - 2) * 304.8, (bbox.Max.Y + 2) * 304.8 },
                    }
                );
                Set(scope, "MinZMm", (bbox.Min.Z - 2) * 304.8);
                Set(scope, "MaxZMm", (bbox.Max.Z + 2) * 304.8);
                bool actual = ActualIntersection(pipe, cube);
                if (!actual)
                    throw new InvalidOperationException(
                        "The first boundary vertex did not produce a positive-volume reference intersection."
                    );
                var hit = Run(doc, settings);
                Dump("evacuation-overlap-report.json", hit);
                Record(
                    "evacuation_volume_intersection_detected",
                    "1",
                    Count(hit, "Remaining").ToString()
                );
                Record(
                    "evacuation_volume_intersection_verified",
                    "0",
                    Count(hit, "Unverified").ToString()
                );
                bool empty = false;
                using (
                    var tx = new Transaction(
                        doc,
                        "Audit bbox overlap without evacuation-volume intersection"
                    )
                )
                {
                    tx.Start();
                    for (int x = 1; x < 10 && !empty; x++)
                    for (int y = 1; y < 10 && !empty; y++)
                    {
                        var point = new XYZ(
                            bbox.Min.X + (bbox.Max.X - bbox.Min.X) * x / 10,
                            bbox.Min.Y + (bbox.Max.Y - bbox.Min.Y) * y / 10,
                            (bbox.Min.Z + bbox.Max.Z) / 2
                        );
                        ((LocationCurve)pipe.Location).Curve = Line.CreateBound(
                            point - XYZ.BasisX * .5,
                            point + XYZ.BasisX * .5
                        );
                        doc.Regenerate();
                        if (!ActualIntersection(pipe, cube))
                            empty = true;
                    }
                    tx.Commit();
                }
                if (!empty)
                    throw new InvalidOperationException(
                        "No empty point inside the volume bounding box was available for this shape."
                    );
                var nohit = Run(doc, settings);
                Dump("evacuation-bbox-only-report.json", nohit);
                Record(
                    "bbox_overlap_alone_is_not_an_evacuation_clash",
                    "0",
                    Count(nohit, "Remaining").ToString()
                );
                Record("bbox_only_control_is_verified", "0", Count(nohit, "Unverified").ToString());
            }
            catch (Exception ex)
            {
                Block("evacuation_volume_fixture", ex);
            }
        }

        void SourceChanged(object sender, Autodesk.Revit.DB.Events.DocumentChangedEventArgs args)
        {
            if (args.GetDocument().Equals(source))
                sourceChangeEvents++;
        }

        public void Execute(UIApplication application)
        {
            app = application;
            source = app.ActiveUIDocument.Document;
            int sourceCount = new FilteredElementCollector(source).GetElementCount();
            app.Application.DocumentChanged += SourceChanged;
            try
            {
                Flush("isolated audit fixtures");
                if (mode == 3)
                {
                    FreeZones();
                }
                else if (mode == 2)
                {
                    Networks();
                }
                else
                {
                    if (mode == 0)
                        try
                        {
                            Sources();
                            DirectLinks();
                        }
                        catch (Exception ex)
                        {
                            Block("direct_links_fixture", ex);
                        }
                    try
                    {
                        if (sourceA != null)
                            Nested();
                    }
                    catch (Exception ex)
                    {
                        Block("nested_links_fixture", ex);
                    }
                    try
                    {
                        Worksets();
                    }
                    catch (Exception ex)
                    {
                        Block("closed_workset_fixture", ex);
                    }
                }
            }
            finally
            {
                foreach (var doc in docs.AsEnumerable().Reverse())
                    try
                    {
                        if (doc.IsValidObject && !doc.Equals(source))
                            doc.Close(false);
                    }
                    catch (Exception ex)
                    {
                        Block("close_fixture_document", ex);
                    }
                app.Application.DocumentChanged -= SourceChanged;
                Record("working_document_change_events", "0", sourceChangeEvents.ToString());
                Record(
                    "working_document_element_count_unchanged",
                    sourceCount.ToString(),
                    new FilteredElementCollector(source).GetElementCount().ToString()
                );
                File.WriteAllText(
                    Path.Combine(folder, "links-results.json"),
                    new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(results)
                );
            }
        }
    }
}
