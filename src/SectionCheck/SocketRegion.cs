using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace SectionCheck
{
    // Convex calculation region. It never substitutes for the intersection of real element solids.
    internal sealed class SocketRegion
    {
        readonly Transform frame;
        readonly List<Plane> planes = new List<Plane>();
        public IEnumerable<Plane> Planes
        {
            get { return planes; }
        }

        public SocketRegion(Transform transform, double x, double y, double depth, bool round)
        {
            frame = transform;
            if (round)
            {
                for (int i = 0; i < 32; i++)
                {
                    double angle = i * Math.PI / 16;
                    var axis = frame.BasisX * Math.Cos(angle) + frame.BasisY * Math.Sin(angle);
                    planes.Add(Plane.CreateByNormalAndOrigin(-axis, frame.Origin + axis * x));
                }
            }
            else
                foreach (
                    var pair in new[]
                    {
                        Tuple.Create(frame.BasisX, x),
                        Tuple.Create(frame.BasisY, y),
                    }
                )
                {
                    planes.Add(
                        Plane.CreateByNormalAndOrigin(
                            -pair.Item1,
                            frame.Origin + pair.Item1 * pair.Item2
                        )
                    );
                    planes.Add(
                        Plane.CreateByNormalAndOrigin(
                            pair.Item1,
                            frame.Origin - pair.Item1 * pair.Item2
                        )
                    );
                }
            planes.Add(
                Plane.CreateByNormalAndOrigin(-frame.BasisZ, frame.Origin + frame.BasisZ * depth)
            );
            planes.Add(
                Plane.CreateByNormalAndOrigin(frame.BasisZ, frame.Origin - frame.BasisZ * depth)
            );
        }

        public bool Contains(XYZ point)
        {
            return planes.All(p => (point - p.Origin).DotProduct(p.Normal) >= -1e-10);
        }

        static double[] Bounds(Solid solid, Plane plane)
        {
            var values = Geometry
                .Corners(solid.GetBoundingBox())
                .Select(p => (p - plane.Origin).DotProduct(plane.Normal))
                .ToArray();
            if (values.Min() >= -1e-10 || values.Max() <= 0)
                return values;
            // Bound complete analytic surfaces. A tessellation or a rotated cached box is
            // not a proof that a circular body lies inside a plane.
            var analytic = new List<double>();
            var normal = plane.Normal;
            foreach (Face face in solid.Faces)
            {
                var cylinder = face as CylindricalFace;
                if (cylinder != null)
                {
                    var uv = cylinder.GetBoundingBox();
                    var axis = cylinder.Axis.Normalize();
                    double v0 = (
                            cylinder.Evaluate(new UV(uv.Min.U, uv.Min.V)) - cylinder.Origin
                        ).DotProduct(axis),
                        v1 = (
                            cylinder.Evaluate(new UV(uv.Min.U, uv.Max.V)) - cylinder.Origin
                        ).DotProduct(axis);
                    double r0 = cylinder.get_Radius(0).DotProduct(normal),
                        r1 = cylinder.get_Radius(1).DotProduct(normal),
                        r = Math.Sqrt(r0 * r0 + r1 * r1),
                        z = axis.DotProduct(normal),
                        origin = (cylinder.Origin - plane.Origin).DotProduct(normal);
                    analytic.Add(origin + Math.Min(v0 * z, v1 * z) - r);
                    analytic.Add(origin + Math.Max(v0 * z, v1 * z) + r);
                    continue;
                }
                var revolved = face as RevolvedFace;
                bool cone = face is ConicalFace || revolved != null && revolved.Curve is Line;
                if (!(face is PlanarFace) && !cone)
                    return values;
                if (cone)
                {
                    var circles = face
                        .EdgeLoops.Cast<EdgeArray>()
                        .SelectMany(l => l.Cast<Edge>())
                        .Select(e => e.AsCurve())
                        .OfType<Arc>()
                        .ToList();
                    if (
                        circles.Count < 2
                        || circles.Any(c =>
                            Math.Abs(c.Normal.DotProduct(circles[0].Normal)) < 0.999999
                        )
                    )
                        return values;
                    foreach (var arc in circles)
                    {
                        double x = arc.XDirection.DotProduct(normal),
                            y = arc.YDirection.DotProduct(normal),
                            r = arc.Radius * Math.Sqrt(x * x + y * y),
                            center = (arc.Center - plane.Origin).DotProduct(normal);
                        analytic.Add(center - r);
                        analytic.Add(center + r);
                    }
                    continue;
                }
                foreach (EdgeArray loop in face.EdgeLoops)
                foreach (Edge edge in loop)
                {
                    var curve = edge.AsCurve();
                    var arc = curve as Arc;
                    if (arc != null)
                    {
                        double x = arc.XDirection.DotProduct(normal),
                            y = arc.YDirection.DotProduct(normal),
                            r = arc.Radius * Math.Sqrt(x * x + y * y),
                            center = (arc.Center - plane.Origin).DotProduct(normal);
                        analytic.Add(center - r);
                        analytic.Add(center + r);
                    }
                    else if (curve is Line)
                    {
                        analytic.Add((curve.GetEndPoint(0) - plane.Origin).DotProduct(normal));
                        analytic.Add((curve.GetEndPoint(1) - plane.Origin).DotProduct(normal));
                    }
                    else
                        return values;
                }
            }
            return analytic.Count > 0 ? analytic.ToArray() : values;
        }

        public bool Contains(Solid solid)
        {
            return planes.All(p => Bounds(solid, p).Min() >= -1e-10);
        }

        public bool Separates(Solid a, Solid b)
        {
            foreach (var plane in planes)
            {
                var first = Bounds(a, plane);
                var second = Bounds(b, plane);
                if (first.Max() < second.Min() - 1e-10 || second.Max() < first.Min() - 1e-10)
                    return true;
            }
            return false;
        }

        public static List<Solid> Outside(Solid solid, IEnumerable<Plane> region, double tolerance)
        {
            var result = new List<Solid>();
            var inside = solid;
            foreach (var plane in region)
            {
                var distances = Bounds(inside, plane);
                if (distances.Min() >= -1e-10)
                    continue;
                if (distances.Max() <= 0)
                {
                    result.Add(inside);
                    return result;
                }
                var outside = BooleanOperationsUtils.CutWithHalfSpace(
                    inside,
                    Plane.CreateByNormalAndOrigin(-plane.Normal, plane.Origin)
                );
                if (outside != null && outside.Volume > tolerance)
                    result.Add(outside);
                inside = BooleanOperationsUtils.CutWithHalfSpace(inside, plane);
                if (inside == null || inside.Volume <= tolerance)
                    return result;
            }
            return result;
        }
    }
}
