using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace SectionCheck
{
    internal static class Collisions
    {
        public static readonly string[] Matrix = SystemPairs.All;

        public static string Group(string a, string b)
        {
            return SystemPairs.Group(a, b);
        }

        public static HashSet<string> Check(
            List<Node> nodes,
            Scope scope,
            Settings settings,
            CheckReport report,
            Func<bool> cancelled
        )
        {
            var connections = new LocalConnections(settings);
            var tested = new HashSet<string>();
            var ordered = nodes.OrderBy(n => n.Min.X).ToList();
            double tol = settings.VolumeToleranceMm3 / Math.Pow(304.8, 3);
            var selectedPairs = new HashSet<string>(SystemPairs.Selected(settings));
            double broadPad =
                Math.Max(settings.ContactToleranceMm, settings.MinimumClearanceMm) / 304.8;
            foreach (var n in nodes)
            foreach (var part in n.Parts)
            {
                var pts = Geometry.Corners(part.Solid.GetBoundingBox()).ToList();
                part.Min = new XYZ(pts.Min(p => p.X), pts.Min(p => p.Y), pts.Min(p => p.Z));
                part.Max = new XYZ(pts.Max(p => p.X), pts.Max(p => p.Y), pts.Max(p => p.Z));
            }
            var exclusions = ExclusionRules.Pairs(
                settings.Exclusions,
                report.Model,
                report.Section
            );
            var modelPairs = ComparisonSelection.AllowedModelPairs(settings);
            var modelKeys = nodes
                .Select(n => n.Context)
                .Distinct()
                .ToDictionary(c => c, c => SourceCatalog.Key(c.Doc));
            var hidden = new HashSet<string>();
            for (int i = 0; i < ordered.Count; i++)
            {
                if (cancelled != null && cancelled())
                {
                    report.Cancelled = true;
                    break;
                }
                var a = ordered[i];
                for (
                    int j = i + 1;
                    j < ordered.Count && ordered[j].Min.X <= a.Max.X + broadPad;
                    j++
                )
                {
                    if (cancelled != null && cancelled())
                    {
                        report.Cancelled = true;
                        return tested;
                    }
                    var b = ordered[j];
                    if (
                        modelPairs != null
                        && !modelPairs.Contains(
                            ComparisonSelection.Key(modelKeys[a.Context], modelKeys[b.Context])
                        )
                    )
                        continue;
                    string group = Group(a.Info.Group, b.Info.Group);
                    if (group == null || !selectedPairs.Contains(group))
                        continue;
                    if (!Geometry.Overlap(a.Min, a.Max, b.Min, b.Max, broadPad))
                        continue;
                    string key = Identity.Pair(a.Info.Key, b.Info.Key);
                    report.CandidatePairs++;
                    if (exclusions.Contains(key))
                    {
                        report.Excluded++;
                        hidden.Add(key);
                        continue;
                    }
                    if (SameInsulationHost(a, b) || StandardAssemblies.IsExpectedPair(a, b))
                    {
                        report.StandardPairs.Add(key);
                        continue;
                    }
                    if (!a.Info.HasBody || !b.Info.HasBody)
                        continue;
                    var failures = new List<string>();
                    var hits = new List<Issue>();
                    XYZ contact = null;
                    if (a.Errors.Count > 0 || b.Errors.Count > 0)
                        failures.Add("Неполные данные геометрии элемента; см. реестр элементов");
                    foreach (var pa in a.Parts)
                    foreach (var pb in b.Parts)
                    {
                        if (!Geometry.Overlap(pa.Min, pa.Max, pb.Min, pb.Max, broadPad))
                            continue;
                        if (cancelled != null && cancelled())
                        {
                            report.Cancelled = true;
                            return tested;
                        }
                        try
                        {
                            var intersections = connections.Intersections(
                                a,
                                b,
                                pa.Solid,
                                pb.Solid,
                                scope,
                                tol
                            );
                            if (intersections.Count == 0)
                            {
                                if (contact == null)
                                {
                                    try
                                    {
                                        var p = Geometry.Contact(pa.Solid, pb.Solid);
                                        if (
                                            p != null
                                            && PointIn(scope.Solid, p)
                                            && !connections.Contains(a, b, p)
                                        )
                                            contact = p;
                                    }
                                    catch (Exception ex)
                                    {
                                        report.CollectionNotes.Add(
                                            "Объёмного пересечения нет (проверено Solid); точное касание не уточнено: "
                                                + key
                                                + "; "
                                                + ex.Message
                                        );
                                    }
                                }
                                continue;
                            }
                            foreach (var intersection in intersections.Where(s => s.Volume > tol))
                            {
                                var issue = new Issue
                                {
                                    Key = key,
                                    A = a.Info,
                                    B = b.Info,
                                    Group = group,
                                    Kind =
                                        ZoneVolumes.IsZone(a.Info.Group)
                                        || ZoneVolumes.IsZone(b.Info.Group)
                                            ? "Нарушение свободного габарита"
                                        : pa.Kind == "Изоляция" || pb.Kind == "Изоляция"
                                            ? "Пересечение изоляции"
                                        : "Физическое пересечение",
                                    PointMm = Geometry.Mm(
                                        Geometry.RepresentativePoint(intersection)
                                    ),
                                    Responsible = Groups.Responsible(a.Info.Group, b.Info.Group),
                                };
                                hits.Add(issue);
                            }
                        }
                        catch (Exception ex)
                        {
                            if (ex is LocalConnections.UnverifiedConnection)
                                failures.Add("Соединение: " + ex.Message);
                            else
                                failures.Add(
                                    "Solid: "
                                        + ex.Message
                                        + (
                                            ex.InnerException == null
                                                ? ""
                                                : "; причина: " + ex.InnerException.Message
                                        )
                                );
                        }
                    }
                    if (hits.Count == 0 && failures.Count == 0 && settings.MinimumClearanceMm > 0)
                        try
                        {
                            bool verified;
                            var gap = Clearance.Check(
                                a,
                                b,
                                scope,
                                settings,
                                connections,
                                out verified
                            );
                            if (gap != null)
                                hits.Add(gap);
                            else if (!verified)
                                failures.Add(
                                    "Зазор: не удалось достоверно подтвердить минимальное расстояние вне штатного соединения."
                                );
                        }
                        catch (Exception ex)
                        {
                            failures.Add("Зазор: " + ex.Message);
                        }
                    report.TestedPairs++;
                    if (failures.Count == 0)
                        tested.Add(key);
                    if (hits.Count > 0)
                    {
                        var issue = hits.OrderBy(h =>
                                h.Kind == "Физическое пересечение" ? 0
                                : h.Kind == "Пересечение изоляции" ? 1
                                : 2
                            )
                            .First();
                        issue.IntersectionPointsMm = hits.Where(h => h.PointMm != null)
                            .Select(h => h.PointMm)
                            .ToArray();
                        issue.IntersectionKinds = hits.Select(h => h.Kind).Distinct().ToArray();
                        report.Remaining.Add(issue);
                    }
                    if (failures.Count > 0)
                        report.Unverified.Add(
                            new Issue
                            {
                                Key = key,
                                A = a.Info,
                                B = b.Info,
                                Group = group,
                                Kind = "Не проверено",
                                Reason = failures.All(s => s.StartsWith("Solid:"))
                                    ? "Пересечение не удалось вычислить однозначно даже после повторной геометрической проверки. Требуется проверка этой пары."
                                    : String.Join("; ", failures.Distinct()),
                                TechnicalReason = String.Join("; ", failures.Distinct()),
                            }
                        );
                    if (hits.Count == 0 && contact != null)
                        report.Touches.Add(
                            new Issue
                            {
                                Key = key,
                                A = a.Info,
                                B = b.Info,
                                Group = group,
                                Kind = "Касание",
                                PointMm = Geometry.Mm(contact),
                            }
                        );
                }
            }
            // Apply exclusions also to any diagnostic pairs, including recheck inputs.
            report.ConnectionEvidence.AddRange(connections.Evidence);
            report.ConnectionZones += connections.RegionCount;
            report.Unverified.RemoveAll(x => x.Key != null && hidden.Contains(x.Key));
            return tested;
        }

        static bool SameInsulationHost(Node a, Node b)
        {
            if (a.Context.Path != b.Context.Path || !a.Context.Doc.Equals(b.Context.Doc))
                return false;
            var ia = a.Element as InsulationLiningBase;
            var ib = b.Element as InsulationLiningBase;
            return ia != null && ia.HostElementId == (ib == null ? b.Element.Id : ib.HostElementId)
                || ib != null && ib.HostElementId == a.Element.Id;
        }

        internal static bool PointIn(Solid solid, XYZ point)
        {
            var line = Line.CreateBound(point - XYZ.BasisZ, point + XYZ.BasisZ);
            using (var options = new SolidCurveIntersectionOptions())
            using (var cut = solid.IntersectWithCurve(line, options))
            {
                for (int i = 0; i < cut.SegmentCount; i++)
                {
                    var segment = cut.GetCurveSegment(i);
                    if (
                        point.DistanceTo(segment.GetEndPoint(0))
                            + point.DistanceTo(segment.GetEndPoint(1))
                        <= segment.Length + 1e-9
                    )
                        return true;
                }
            }
            return false;
        }
    }
}
