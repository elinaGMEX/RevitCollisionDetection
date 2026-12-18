using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;

namespace SectionCheck
{
    internal static class Collection
    {
        static BuiltInCategory[] categories =
        {
            BuiltInCategory.OST_PipeCurves,
            BuiltInCategory.OST_FlexPipeCurves,
            BuiltInCategory.OST_PipeFitting,
            BuiltInCategory.OST_PipeAccessory,
            BuiltInCategory.OST_CableTray,
            BuiltInCategory.OST_CableTrayFitting,
            BuiltInCategory.OST_DuctCurves,
            BuiltInCategory.OST_FlexDuctCurves,
            BuiltInCategory.OST_DuctFitting,
            BuiltInCategory.OST_DuctAccessory,
            BuiltInCategory.OST_PipeInsulations,
            BuiltInCategory.OST_DuctInsulations,
            BuiltInCategory.OST_Conduit,
            BuiltInCategory.OST_ConduitFitting,
        };

        public static List<Node> Collect(
            List<Context> contexts,
            Scope scope,
            Settings settings,
            CheckReport report,
            Func<bool> cancelled = null
        )
        {
            var nodes = new List<Node>();
            var unlocated = new List<Node>();
            var nonVolume = new HashSet<string>();
            double pad = settings.ContactToleranceMm / 304.8;
            int collected = 0;
            foreach (var c in contexts)
            {
                if (!ComparisonSelection.IncludesModel(settings, SourceCatalog.Key(c.Doc)))
                    continue;
                var phases = c.Doc.Phases.Cast<Phase>().ToList();
                var phase = String.IsNullOrWhiteSpace(settings.CheckPhaseName)
                    ? phases.LastOrDefault()
                    : phases.FirstOrDefault(p => p.Name == settings.CheckPhaseName);
                if (phase == null && !String.IsNullOrWhiteSpace(settings.CheckPhaseName))
                {
                    Coverage.Add(
                        report,
                        "phase_missing",
                        "Не найдена стадия проверки в "
                            + c.Doc.Title
                            + ": "
                            + settings.CheckPhaseName,
                        "Назначьте доступную стадию и повторите проверку.",
                        c.Path
                    );
                    continue;
                }
                foreach (
                    var e in new FilteredElementCollector(c.Doc)
                        .WherePasses(
                            new LogicalOrFilter(
                                new ElementMulticategoryFilter(
                                    categories
                                        .Concat(
                                            new[]
                                            {
                                                BuiltInCategory.OST_MechanicalEquipment,
                                                BuiltInCategory.OST_ElectricalEquipment,
                                                BuiltInCategory.OST_PlumbingFixtures,
                                                BuiltInCategory.OST_DuctTerminal,
                                            }
                                        )
                                        .ToList()
                                ),
                                new ElementClassFilter(typeof(FamilyInstance))
                            )
                        )
                        .WhereElementIsNotElementType()
                )
                {
                    if ((collected++ % 32) == 0 && cancelled != null && cancelled())
                        throw new OperationCanceledException(
                            "Проверка отменена при сборе элементов."
                        );
                    if (e is InsulationLiningBase && !settings.CheckInsulation)
                        continue;
                    if (e.ViewSpecific)
                    {
                        report.CollectionNotes.Add(
                            "Аннотация вида не является объёмным элементом: "
                                + Identity.Key(c.Doc, c.Path, e)
                        );
                        continue;
                    }
                    if (phase != null)
                        try
                        {
                            string state = e.GetPhaseStatus(phase.Id).ToString();
                            if (state == "Past" || state == "Demolished" || state == "Future")
                            {
                                report.CollectionNotes.Add(
                                    "Элемент вне стадии "
                                        + phase.Name
                                        + ": "
                                        + Identity.Key(c.Doc, c.Path, e)
                                );
                                continue;
                            }
                        }
                        catch (Exception ex)
                        {
                            Coverage.Add(
                                report,
                                "phase_error",
                                "Не удалось проверить стадию элемента "
                                    + e.Id.IntegerValue
                                    + " в "
                                    + c.Doc.Title,
                                "Проверьте стадию и повторите запуск.",
                                ex.Message
                            );
                        }
                    if (e.DesignOption != null && !e.DesignOption.IsPrimary)
                    {
                        Coverage.Add(
                            report,
                            "design_option",
                            "Альтернативные варианты не входят в текущую проверку: " + c.Doc.Title,
                            "Выполните отдельную проверку выбранного варианта.",
                            e.DesignOption.UniqueId
                        );
                        continue;
                    }
                    var box = e.get_BoundingBox(null);
                    XYZ min = null,
                        max = null;
                    if (box != null)
                    {
                        Bounds(Geometry.Corners(box).Select(c.Transform.OfPoint), out min, out max);
                        if (!Geometry.Overlap(min, max, scope.Min, scope.Max, pad))
                            continue;
                    }
                    var zoneGroup = ZoneVolumes.Group(
                        e,
                        settings,
                        report.Model,
                        contexts[0].Doc.Title
                    );
                    if (
                        zoneGroup == null
                        && e.Category != null
                        && !categories.Contains((BuiltInCategory)e.Category.Id.IntegerValue)
                    )
                    {
                        if (Unsupported(e))
                        {
                            var description =
                                c.Doc.Title + ": " + e.Category.Name + "; ID " + e.Id.IntegerValue;
                            report.Unsupported.Add(description);
                            Coverage.Add(
                                report,
                                "category_unsupported",
                                "В объёме есть неподдерживаемые категории: " + e.Category.Name,
                                "Данный состав не может считаться полностью проверенным; выполните отдельную проверку этих объектов.",
                                c.Path + "|" + e.Category.Id.IntegerValue
                            );
                        }
                        continue;
                    }
                    if (
                        e.Category != null
                        && new[]
                        {
                            BuiltInCategory.OST_Conduit,
                            BuiltInCategory.OST_ConduitFitting,
                        }.Contains((BuiltInCategory)e.Category.Id.IntegerValue)
                    )
                    {
                        report.Unsupported.Add(
                            c.Doc.Title + ": " + e.Category.Name + "; ID " + e.Id.IntegerValue
                        );
                        Coverage.Add(
                            report,
                            "ss_unsupported",
                            "Электротрубы / СС не поддерживаются текущей матрицей.",
                            "Проверьте эти объекты отдельным средством.",
                            c.Path + "|" + e.Category.Id.IntegerValue
                        );
                        continue;
                    }
                    string system = "",
                        classificationProblem = null,
                        group = zoneGroup;
                    try
                    {
                        if (group == null)
                            group = Group(e, out system);
                    }
                    catch (Exception ex)
                    {
                        group = Groups.Unknown;
                        classificationProblem = ex.Message;
                    }
                    if (group != Groups.Unknown && !SystemPairs.GroupsIn(settings).Contains(group))
                        continue;
                    var n = new Node
                    {
                        Element = e,
                        Context = c,
                        Info = Info(e, c, group, system),
                    };
                    if (classificationProblem != null)
                        n.Errors.Add("Ошибка классификации: " + classificationProblem);
                    string source,
                        problem;
                    bool onlyNonVolume;
                    try
                    {
                        foreach (
                            var solid in Geometry.ExtractDetailed(
                                e,
                                c.Transform,
                                out source,
                                out problem,
                                out onlyNonVolume
                            )
                        )
                            n.Parts.Add(
                                new Part
                                {
                                    Solid = solid,
                                    Kind = e is InsulationLiningBase ? "Изоляция" : "Тело",
                                }
                            );
                        n.Info.GeometrySource = source;
                        if (!String.IsNullOrWhiteSpace(problem))
                            n.Errors.Add("Ошибка части геометрии: " + problem);
                        if (onlyNonVolume)
                            nonVolume.Add(n.Info.Key);
                    }
                    catch (Exception ex)
                    {
                        n.Errors.Add("Ошибка геометрии: " + ex.Message);
                    }
                    n.Info.HasBody = n.Parts.Count > 0;
                    if (box == null && n.Info.HasBody)
                    {
                        Bounds(
                            n.Parts.SelectMany(p => Geometry.Corners(p.Solid.GetBoundingBox())),
                            out min,
                            out max
                        );
                        if (!Geometry.Overlap(min, max, scope.Min, scope.Max, pad))
                            continue;
                    }
                    if (group == Groups.Unknown)
                        n.Errors.Add(
                            "Не определена система: нет однозначной классификации, физического подключения или системы родителя"
                        );
                    if (!n.Info.HasBody)
                        n.Errors.Add("Нет объёмной геометрии Solid. " + n.Info.GeometrySource);
                    if (min == null)
                    {
                        n.Errors.Add(
                            "Нет Bounding Box и геометрии для определения принадлежности объёму секции"
                        );
                        unlocated.Add(n);
                        continue;
                    }
                    n.Min = min - new XYZ(pad, pad, pad);
                    n.Max = max + new XYZ(pad, pad, pad);
                    n.Info.MinMm = Geometry.Mm(min);
                    n.Info.MaxMm = Geometry.Mm(max);
                    nodes.Add(n);
                }
            }
            var map = nodes.ToDictionary(n => n.Info.Key);
            var omit = new HashSet<string>();
            foreach (var child in nodes.Concat(unlocated))
            {
                if (!nonVolume.Contains(child.Info.Key) || child.Info.HasBody)
                    continue;
                var family = child.Element as FamilyInstance;
                if (family == null || family.SuperComponent == null)
                    continue;
                try
                {
                    if (Geometry.Connectors(child.Element).Count > 0)
                        continue;
                }
                catch
                {
                    continue;
                }
                Element parent = family.SuperComponent;
                var visited = new HashSet<int>();
                while (parent != null && visited.Add(parent.Id.IntegerValue))
                {
                    Node owner;
                    if (
                        map.TryGetValue(
                            Identity.Key(child.Context.Doc, child.Context.Path, parent),
                            out owner
                        ) && owner.Info.HasBody
                    )
                    {
                        omit.Add(child.Info.Key);
                        report.CollectionNotes.Add(
                            "Необъёмный вложенный элемент без коннекторов "
                                + child.Info.Id
                                + " («"
                                + child.Info.Name
                                + "») учтён в составе проверяемого родителя "
                                + owner.Info.Id
                                + "; "
                                + child.Info.Key
                        );
                        break;
                    }
                    var pf = parent as FamilyInstance;
                    parent = pf == null ? null : pf.SuperComponent;
                }
            }
            nodes.RemoveAll(n => omit.Contains(n.Info.Key));
            unlocated.RemoveAll(n => omit.Contains(n.Info.Key));
            StandardAssemblies.Prepare(nodes, settings);
            foreach (var n in nodes.Concat(unlocated))
            {
                report.Inventory.Add(n.Info);
                if (n.Min == null)
                    report.Unlocated.Add(n.Info);
                if (n.Errors.Count > 0)
                    report.Unverified.Add(
                        new Issue
                        {
                            Kind = n.Info.HasBody
                                ? "Система / геометрия"
                                : "Необъёмный или пустой экземпляр",
                            Reason = String.Join("; ", n.Errors.Distinct()),
                            A = n.Info,
                            Group = n.Info.Group,
                        }
                    );
            }
            return nodes;
        }

        static bool Unsupported(Element e)
        {
            var category = (BuiltInCategory)e.Category.Id.IntegerValue;
            return new[]
            {
                BuiltInCategory.OST_MechanicalEquipment,
                BuiltInCategory.OST_ElectricalEquipment,
                BuiltInCategory.OST_PlumbingFixtures,
                BuiltInCategory.OST_DuctTerminal,
                BuiltInCategory.OST_Conduit,
                BuiltInCategory.OST_ConduitFitting,
                BuiltInCategory.OST_ElectricalFixtures,
                BuiltInCategory.OST_CommunicationDevices,
                BuiltInCategory.OST_FireAlarmDevices,
                BuiltInCategory.OST_DataDevices,
                BuiltInCategory.OST_SecurityDevices,
            }.Contains(category);
        }

        static void Bounds(IEnumerable<XYZ> points, out XYZ min, out XYZ max)
        {
            var p = points.ToList();
            min = new XYZ(p.Min(v => v.X), p.Min(v => v.Y), p.Min(v => v.Z));
            max = new XYZ(p.Max(v => v.X), p.Max(v => v.Y), p.Max(v => v.Z));
        }

        static double? PipeDiameter(Element e)
        {
            if (!(e is Pipe) && !(e is FlexPipe))
                return null;
            var parameter = e.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM);
            if (
                parameter == null
                || !parameter.HasValue
                || parameter.StorageType != StorageType.Double
            )
                return null;
            double mm = parameter.AsDouble() * 304.8;
            return mm > 0 && !Double.IsNaN(mm) && !Double.IsInfinity(mm) ? (double?)mm : null;
        }

        static double[] PipeConnectorDiameters(Element e)
        {
            if (
                e.Category == null
                || e.Category.Id.IntegerValue != (int)BuiltInCategory.OST_PipeFitting
            )
                return null;
            try
            {
                return Geometry
                    .Connectors(e)
                    .Where(c =>
                        Geometry.Physical(c)
                        && c.Domain == Domain.DomainPiping
                        && c.Shape == ConnectorProfileType.Round
                    )
                    .Select(c => c.Radius * 2 * 304.8)
                    .Where(d => d > 0 && !Double.IsNaN(d) && !Double.IsInfinity(d))
                    .Distinct()
                    .ToArray();
            }
            catch (Exception fallbackError)
            {
                DiagnosticLog.Record("Collection path", fallbackError);
                return null;
            }
        }

        static ElementInfo Info(Element e, Context c, string group, string system)
        {
            return new ElementInfo
            {
                Key = Identity.Key(c.Doc, c.Path, e),
                UniqueId = e.UniqueId,
                Id = e.Id.IntegerValue,
                Model = Identity.Model(c.Doc),
                File = String.IsNullOrEmpty(c.Doc.PathName) ? c.Doc.Title : c.Doc.PathName,
                InstancePath = c.Path,
                Name = e.Name,
                Group = group,
                System = system,
                PipeDiameterMm = PipeDiameter(e),
                PipeConnectorDiametersMm = PipeConnectorDiameters(e),
            };
        }

        static string Group(Element e, out string system)
        {
            int cat = e.Category.Id.IntegerValue;
            system = "";
            var insulation = e as InsulationLiningBase;
            if (insulation != null)
            {
                var host = e.Document.GetElement(insulation.HostElementId);
                return host == null ? Groups.Unknown : Group(host, out system);
            }
            var nested = e as FamilyInstance;
            if (nested != null && nested.SuperComponent != null)
            {
                int ownPorts = Geometry.Connectors(e).Count(Geometry.Physical);
                if (ownPorts == 0)
                {
                    var owner = AssemblyMembership.Root(e);
                    if (owner.Id != e.Id)
                    {
                        var ownerPorts = Geometry
                            .Connectors(owner)
                            .Where(Geometry.Physical)
                            .ToList();
                        var ownerNames = new HashSet<string>();
                        var ownerGroups = DirectGroups(owner, ownerNames);
                        var inherited = AssemblyMembership.PipingGroup(
                            ownPorts,
                            ownerPorts.Select(p => p.Domain),
                            ownerGroups
                        );
                        if (inherited != null)
                        {
                            system = String.Join("; ", ownerNames);
                            return inherited;
                        }
                    }
                }
            }
            if (
                cat == (int)BuiltInCategory.OST_CableTray
                || cat == (int)BuiltInCategory.OST_CableTrayFitting
            )
            {
                system = Groups.Trays;
                return Groups.Trays;
            }
            if (
                cat == (int)BuiltInCategory.OST_DuctCurves
                || cat == (int)BuiltInCategory.OST_FlexDuctCurves
                || cat == (int)BuiltInCategory.OST_DuctFitting
                || cat == (int)BuiltInCategory.OST_DuctAccessory
            )
            {
                system = Groups.Ducts;
                return Groups.Ducts;
            }
            var names = new HashSet<string>();
            var direct = DirectGroups(e, names);
            if (direct.Count > 0)
            {
                system = String.Join("; ", names);
                return direct.Count == 1 ? direct.First() : Groups.Unknown;
            }
            var queue = new Queue<Tuple<Element, int>>();
            var visited = new HashSet<int>();
            queue.Enqueue(Tuple.Create(e, 0));
            var found = new HashSet<string>();
            while (queue.Count > 0)
            {
                var item = queue.Dequeue();
                if (!visited.Add(item.Item1.Id.IntegerValue) || item.Item2 > 16)
                    continue;
                var g = DirectGroups(item.Item1, names);
                foreach (var v in g)
                    found.Add(v);
                if (g.Count > 0)
                    continue;
                var family = item.Item1 as FamilyInstance;
                if (family != null && family.SuperComponent != null)
                    queue.Enqueue(Tuple.Create(family.SuperComponent, item.Item2 + 1));
                try
                {
                    foreach (var c in Geometry.Connectors(item.Item1))
                    {
                        if (!c.IsConnected)
                            continue;
                        foreach (Connector peer in c.AllRefs)
                        {
                            if (
                                peer.Owner.Id == item.Item1.Id
                                || peer.ConnectorType == ConnectorType.Logical
                                || !(peer.Owner is MEPCurve || peer.Owner is FamilyInstance)
                            )
                                continue;
                            if (c.IsConnectedTo(peer))
                                queue.Enqueue(Tuple.Create(peer.Owner, item.Item2 + 1));
                        }
                    }
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException(
                        "Не удалось полностью обойти физические подключения элемента "
                            + item.Item1.Id.IntegerValue,
                        ex
                    );
                }
            }
            system = String.Join("; ", names);
            return found.Count == 1 ? found.First() : Groups.Unknown;
        }

        static HashSet<string> DirectGroups(Element e, HashSet<string> names)
        {
            var groups = new HashSet<string>();
            var systems = new List<MEPSystem>();
            var curve = e as MEPCurve;
            if (curve != null && curve.MEPSystem != null)
                systems.Add(curve.MEPSystem);
            var portGroups = new HashSet<string>();
            try
            {
                foreach (var c in Geometry.Connectors(e))
                {
                    if (c.MEPSystem != null)
                        systems.Add(c.MEPSystem);
                    if (c.Domain == Domain.DomainPiping)
                    {
                        var g = Groups.Piping(c.PipeSystemType.ToString());
                        if (g != Groups.Unknown)
                            portGroups.Add(g);
                    }
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "Не удалось прочитать классификацию всех коннекторов элемента "
                        + e.Id.IntegerValue,
                    ex
                );
            }
            var parameter = e.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM);
            if (parameter != null && parameter.StorageType == StorageType.ElementId)
            {
                var type = e.Document.GetElement(parameter.AsElementId()) as PipingSystemType;
                if (type != null)
                {
                    var g = Groups.Piping(type.SystemClassification.ToString());
                    if (g != Groups.Unknown)
                        groups.Add(g);
                    names.Add(type.Name);
                }
            }
            foreach (var s in systems)
            {
                names.Add(s.Name);
                var type = e.Document.GetElement(s.GetTypeId()) as PipingSystemType;
                if (type == null)
                    continue;
                var g = Groups.Piping(type.SystemClassification.ToString());
                if (g != Groups.Unknown)
                    groups.Add(g);
            }
            return groups.Count > 0 ? groups : portGroups;
        }
    }
}
