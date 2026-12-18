using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace SectionCheck
{
    internal static class Clearance
    {
        public static double BoxDistance(XYZ a, XYZ b, XYZ c, XYZ d)
        {
            double x = Math.Max(0, Math.Max(a.X - d.X, c.X - b.X)),
                y = Math.Max(0, Math.Max(a.Y - d.Y, c.Y - b.Y)),
                z = Math.Max(0, Math.Max(a.Z - d.Z, c.Z - b.Z));
            return Math.Sqrt(x * x + y * y + z * z);
        }

        static Tuple<XYZ, XYZ> Bounds(Solid solid)
        {
            var points = Geometry.Corners(solid.GetBoundingBox()).ToArray();
            return Tuple.Create(
                new XYZ(points.Min(p => p.X), points.Min(p => p.Y), points.Min(p => p.Z)),
                new XYZ(points.Max(p => p.X), points.Max(p => p.Y), points.Max(p => p.Z))
            );
        }

        static IEnumerable<XYZ> Samples(Solid solid)
        {
            foreach (Edge edge in solid.Edges)
            {
                var curve = edge.AsCurve();
                yield return curve.GetEndPoint(0);
                yield return curve.GetEndPoint(1);
                yield return curve.Evaluate(.5, true);
            }
        }

        // A witness is two points on real, trimmed element surfaces, so it proves a violation.
        // Failure to find a witness is never used to prove that an uncertain clearance passes.
        public static Issue Check(
            Node a,
            Node b,
            Scope scope,
            Settings settings,
            LocalConnections connections,
            out bool verified
        )
        {
            verified = true;
            double required = settings.MinimumClearanceMm / 304.8,
                tolerance = settings.VolumeToleranceMm3 / Math.Pow(304.8, 3);
            if (
                required <= 0
                || ZoneVolumes.IsZone(a.Info.Group)
                || ZoneVolumes.IsZone(b.Info.Group)
            )
                return null;

            bool uncertain = false;
            double nearest = Double.PositiveInfinity;
            XYZ location = null;
            foreach (var pa in a.Parts)
            foreach (var pb in b.Parts)
            {
                var first = Geometry.Intersect(pa.Solid, scope.Solid);
                var second = Geometry.Intersect(pb.Solid, scope.Solid);
                if (first.Volume <= tolerance || second.Volume <= tolerance)
                    continue;
                var outsideA = connections.Outside(a, b, first, tolerance);
                var outsideB = connections.Outside(a, b, second, tolerance);
                bool near = false;
                foreach (var sa in outsideA)
                foreach (var sb in outsideB)
                {
                    var ba = Bounds(sa);
                    var bb = Bounds(sb);
                    if (BoxDistance(ba.Item1, ba.Item2, bb.Item1, bb.Item2) >= required)
                        continue;
                    double exact;
                    XYZ point;
                    if (ExactClearance.TryMinimum(sa, sb, out exact, out point))
                    {
                        if (
                            exact < nearest
                            && exact < required - settings.ContactToleranceMm / 304.8
                            && Collisions.PointIn(scope.Solid, point)
                        )
                        {
                            nearest = exact;
                            location = point;
                        }
                    }
                    else
                        near = true;
                }
                if (!near)
                    continue;
                uncertain = true;
                foreach (bool reverse in new[] { false, true })
                {
                    var source = reverse ? pb.Solid : pa.Solid;
                    var target = reverse ? pa.Solid : pb.Solid;
                    var samples = Samples(source).ToList();
                    int stride = 1;
                    for (int i = 0; i < samples.Count; i += stride)
                    {
                        var p = samples[i];
                        if (connections.Contains(a, b, p))
                            continue;
                        foreach (Face face in target.Faces)
                        {
                            var hit = face.Project(p);
                            if (
                                hit == null
                                || !face.IsInside(hit.UVPoint)
                                || connections.Contains(a, b, hit.XYZPoint)
                            )
                                continue;
                            double distance = p.DistanceTo(hit.XYZPoint);
                            var midpoint = (p + hit.XYZPoint) / 2;
                            if (
                                distance < nearest
                                && distance < required - settings.ContactToleranceMm / 304.8
                                && Collisions.PointIn(scope.Solid, midpoint)
                            )
                            {
                                nearest = distance;
                                location = midpoint;
                            }
                        }
                    }
                }
            }
            if (location != null)
                return new Issue
                {
                    Key = Identity.Pair(a.Info.Key, b.Info.Key),
                    A = a.Info,
                    B = b.Info,
                    Group = SystemPairs.Group(a.Info.Group, b.Info.Group),
                    Kind = "Недостаточный зазор",
                    ClearanceUpperMm = nearest * 304.8,
                    RequiredClearanceMm = settings.MinimumClearanceMm,
                    PointMm = Geometry.Mm(location),
                    Responsible = Groups.Responsible(a.Info.Group, b.Info.Group),
                    Reason =
                        "Зазор не более "
                        + (nearest * 304.8).ToString("F2")
                        + " мм при требуемом "
                        + settings.MinimumClearanceMm.ToString("F2")
                        + " мм. Нарушение подтверждено точками реальных поверхностей; точный минимум не установлен.",
                };
            verified = !uncertain;
            return null;
        }
    }
}
