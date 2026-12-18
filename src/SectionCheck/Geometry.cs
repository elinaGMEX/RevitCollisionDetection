using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace SectionCheck
{
    internal static class Geometry
    {
        public static IEnumerable<XYZ> Corners(BoundingBoxXYZ b)
        {
            for (int i = 0; i < 8; i++)
                yield return b.Transform.OfPoint(
                    new XYZ(
                        (i & 1) == 0 ? b.Min.X : b.Max.X,
                        (i & 2) == 0 ? b.Min.Y : b.Max.Y,
                        (i & 4) == 0 ? b.Min.Z : b.Max.Z
                    )
                );
        }

        public static bool Overlap(XYZ a, XYZ b, XYZ c, XYZ d, double pad)
        {
            return a.X <= d.X + pad
                && b.X >= c.X - pad
                && a.Y <= d.Y + pad
                && b.Y >= c.Y - pad
                && a.Z <= d.Z + pad
                && b.Z >= c.Z - pad;
        }

        public static List<Solid> Extract(Element e, Transform transform)
        {
            string source,
                problem;
            bool nonVolume;
            return ExtractDetailed(e, transform, out source, out problem, out nonVolume);
        }

        public static List<Solid> ExtractDetailed(
            Element e,
            Transform transform,
            out string source,
            out string problem,
            out bool nonVolume
        )
        {
            var best = new List<Solid>();
            var bestFailures = new List<string>();
            string bestSource = "";
            bool anyMesh = false;
            var allFailures = new List<string>();
            var kinds = new HashSet<string>();
            foreach (
                var detail in new[]
                {
                    ViewDetailLevel.Fine,
                    ViewDetailLevel.Medium,
                    ViewDetailLevel.Coarse,
                }
            )
            {
                var result = new List<Solid>();
                var failures = new List<string>();
                Action<GeometryElement, Transform> walk = null;
                walk = (geo, t) =>
                {
                    if (geo == null)
                        return;
                    foreach (GeometryObject o in geo)
                    {
                        kinds.Add(o.GetType().Name);
                        var solid = o as Solid;
                        if (solid != null && solid.Faces.Size > 0 && solid.Volume > 0)
                        {
                            IList<Solid> volumes = null;
                            if (solid.Faces.Size > 12)
                                try
                                {
                                    volumes = SolidUtils.SplitVolumes(solid);
                                }
                                catch (Exception fallbackError)
                                {
                                    DiagnosticLog.Record("Geometry fallback", fallbackError);
                                }
                            if (volumes != null && volumes.Count > 1)
                                foreach (var volume in volumes)
                                    result.Add(SolidUtils.CreateTransformed(volume, t));
                            else
                                result.Add(SolidUtils.CreateTransformed(solid, t));
                            continue;
                        }
                        var mesh = o as Mesh;
                        if (mesh != null && mesh.NumTriangles > 0)
                        {
                            anyMesh = true;
                            failures.Add("Часть геометрии задана Mesh вместо Solid");
                        }
                        var inst = o as GeometryInstance;
                        if (inst == null)
                            continue;
                        int count = result.Count;
                        string symbolFailure = null;
                        try
                        {
                            walk(inst.GetSymbolGeometry(), t.Multiply(inst.Transform));
                        }
                        catch (Exception ex)
                        {
                            symbolFailure = ex.Message;
                            failures.Add("Неполная геометрия символа: " + ex.Message);
                        }
                        if (result.Count == count)
                            try
                            {
                                walk(inst.GetInstanceGeometry(), t);
                            }
                            catch (Exception ex)
                            {
                                failures.Add(
                                    "Экземпляр геометрии: " + (symbolFailure ?? ex.Message)
                                );
                            }
                    }
                };
                try
                {
                    walk(
                        e.get_Geometry(
                            new Options
                            {
                                DetailLevel = detail,
                                IncludeNonVisibleObjects = true,
                                ComputeReferences = false,
                            }
                        ),
                        transform
                    );
                }
                catch (Exception ex)
                {
                    failures.Add(ex.Message);
                }
                if (result.Count > 0 && (best.Count == 0 || failures.Count < bestFailures.Count))
                {
                    best = result;
                    bestFailures = failures;
                    bestSource = detail.ToString();
                }
                allFailures.AddRange(failures);
                if (result.Count > 0 && failures.Count == 0)
                    break;
            }
            source =
                best.Count > 0
                    ? bestSource
                    : "Нет Solid; объекты: "
                        + (kinds.Count > 0 ? String.Join(", ", kinds) : "геометрия отсутствует");
            problem = String.Join("; ", allFailures.Distinct());
            nonVolume = best.Count == 0 && !anyMesh && allFailures.Count == 0;
            return best;
        }

        public static Solid Cylinder(XYZ origin, XYZ direction, double radius, double length)
        {
            if (radius <= 0 || length <= 0)
                throw new ArgumentException("Некорректный цилиндр");
            var z = direction.Normalize();
            var x = z.CrossProduct(Math.Abs(z.Z) < 0.9 ? XYZ.BasisZ : XYZ.BasisX).Normalize();
            var y = z.CrossProduct(x).Normalize();
            var loop = new CurveLoop();
            loop.Append(Arc.Create(origin, radius, 0, Math.PI, x, y));
            loop.Append(Arc.Create(origin, radius, Math.PI, 2 * Math.PI, x, y));
            return GeometryCreationUtilities.CreateExtrusionGeometry(
                new List<CurveLoop> { loop },
                z,
                length
            );
        }

        public static Solid Intersect(Solid a, Solid b)
        {
            try
            {
                return BooleanOperationsUtils.ExecuteBooleanOperation(
                    a,
                    b,
                    BooleanOperationsType.Intersect
                );
            }
            catch
            {
                return BooleanOperationsUtils.ExecuteBooleanOperation(
                    b,
                    a,
                    BooleanOperationsType.Intersect
                );
            }
        }

        public static double[] Mm(XYZ p)
        {
            return new[] { p.X * 304.8, p.Y * 304.8, p.Z * 304.8 };
        }

        public static List<Connector> Connectors(Element e)
        {
            var curve = e as MEPCurve;
            var f = e as FamilyInstance;
            ConnectorManager m =
                curve != null ? curve.ConnectorManager
                : f != null && f.MEPModel != null ? f.MEPModel.ConnectorManager
                : null;
            return m == null
                ? new List<Connector>()
                : m.Connectors.Cast<Connector>().Where(Physical).ToList();
        }

        public static bool Physical(Connector c)
        {
            return c.ConnectorType != ConnectorType.Logical
                && c.ConnectorType != ConnectorType.Reference;
        }

        public static double PortRadius(Connector c)
        {
            double radius =
                c.Shape == ConnectorProfileType.Round
                    ? c.Radius
                    : Math.Sqrt(c.Width * c.Width + c.Height * c.Height) / 2;
            var pipe = c.Owner as Autodesk.Revit.DB.Plumbing.Pipe;
            if (pipe != null)
            {
                var outer = pipe.get_Parameter(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER);
                if (outer != null)
                    radius = Math.Max(radius, outer.AsDouble() / 2);
            }
            return radius;
        }

        public static XYZ RepresentativePoint(Solid solid)
        {
            var centroid = solid.ComputeCentroid();
            if (Collisions.PointIn(solid, centroid))
                return centroid;
            foreach (Edge edge in solid.Edges)
                return edge.AsCurve().Evaluate(.5, true);
            throw new InvalidOperationException("Нет достоверной точки общего объёма.");
        }

        public static XYZ Contact(Solid a, Solid b)
        {
            // Exact API curve/face intersections, not bounding-box contact.
            foreach (Edge edge in a.Edges)
            foreach (Face face in b.Faces)
            {
                IntersectionResultArray hits;
                var status = face.Intersect(edge.AsCurve(), out hits);
                if (status == SetComparisonResult.Overlap && hits != null && hits.Size > 0)
                    return hits.get_Item(0).XYZPoint;
            }
            foreach (Edge edge in b.Edges)
            foreach (Face face in a.Faces)
            {
                IntersectionResultArray hits;
                var status = face.Intersect(edge.AsCurve(), out hits);
                if (status == SetComparisonResult.Overlap && hits != null && hits.Size > 0)
                    return hits.get_Item(0).XYZPoint;
            }
            return null;
        }
    }
}
