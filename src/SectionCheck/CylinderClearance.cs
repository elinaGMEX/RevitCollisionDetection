using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace SectionCheck
{
    internal static class CylinderClearance
    {
        sealed class Profile
        {
            public XYZ Origin,
                Axis;
            public double Inner,
                Outer,
                Min,
                Max;
        }

        static Profile Read(Solid solid)
        {
            var cylinders = solid.Faces.Cast<Face>().OfType<CylindricalFace>().ToList();
            if (cylinders.Count < 1)
                return null;
            var first = cylinders[0];
            var profile = new Profile
            {
                Origin = first.Origin,
                Axis = first.Axis.Normalize(),
                Min = Double.PositiveInfinity,
                Max = Double.NegativeInfinity,
            };
            var radii = new List<double>();
            var angles = new Dictionary<double, double>();
            int caps = 0;
            foreach (Face face in solid.Faces)
            {
                var cylinder = face as CylindricalFace;
                if (cylinder != null)
                {
                    var delta = cylinder.Origin - profile.Origin;
                    var box = cylinder.GetBoundingBox();
                    if (
                        Math.Abs(Math.Abs(cylinder.Axis.Normalize().DotProduct(profile.Axis)) - 1)
                            > 1e-10
                        || (delta - profile.Axis * delta.DotProduct(profile.Axis)).GetLength()
                            > 1e-8
                    )
                        return null;
                    double radius = cylinder.get_Radius(0).GetLength();
                    if (Math.Abs(radius - cylinder.get_Radius(1).GetLength()) > 1e-8)
                        return null;
                    double key = Math.Round(radius, 8);
                    if (!angles.ContainsKey(key))
                    {
                        angles[key] = 0;
                        radii.Add(radius);
                    }
                    angles[key] += box.Max.U - box.Min.U;
                    continue;
                }
                var plane = face as PlanarFace;
                if (
                    plane == null
                    || Math.Abs(Math.Abs(plane.FaceNormal.DotProduct(profile.Axis)) - 1) > 1e-10
                )
                    return null;
                double z = (plane.Origin - profile.Origin).DotProduct(profile.Axis);
                profile.Min = Math.Min(profile.Min, z);
                profile.Max = Math.Max(profile.Max, z);
                caps++;
                foreach (EdgeArray loop in plane.EdgeLoops)
                {
                    double angle = 0;
                    foreach (Edge edge in loop)
                    {
                        var arc = edge.AsCurve() as Arc;
                        if (arc == null)
                            return null;
                        var delta = arc.Center - profile.Origin;
                        if (
                            (delta - profile.Axis * delta.DotProduct(profile.Axis)).GetLength()
                            > 1e-8
                        )
                            return null;
                        angle += arc.IsBound ? arc.Length / arc.Radius : 2 * Math.PI;
                    }
                    if (Math.Abs(angle - 2 * Math.PI) > 1e-8)
                        return null;
                }
            }
            if (
                caps != 2
                || profile.Max <= profile.Min
                || radii.Count > 2
                || angles.Values.Any(angle => Math.Abs(angle - 2 * Math.PI) > 1e-8)
            )
                return null;
            profile.Outer = radii.Max();
            profile.Inner = radii.Count == 2 ? radii.Min() : 0;
            return profile;
        }

        public static bool TryMinimum(Solid a, Solid b, out double distance, out XYZ midpoint)
        {
            distance = 0;
            midpoint = null;
            var first = Read(a);
            var second = Read(b);
            if (
                first == null
                || second == null
                || Math.Abs(Math.Abs(first.Axis.DotProduct(second.Axis)) - 1) > 1e-10
            )
                return false;
            var delta = second.Origin - first.Origin;
            double shift = delta.DotProduct(first.Axis);
            var radial = delta - first.Axis * shift;
            double separation = radial.GetLength();
            XYZ u =
                separation > 1e-12
                    ? radial / separation
                    : first
                        .Axis.CrossProduct(Math.Abs(first.Axis.X) < .9 ? XYZ.BasisX : XYZ.BasisY)
                        .Normalize();
            var v = first.Axis.CrossProduct(u);
            double b0 = (second.Origin + second.Axis * second.Min - first.Origin).DotProduct(
                    first.Axis
                ),
                b1 = (second.Origin + second.Axis * second.Max - first.Origin).DotProduct(
                    first.Axis
                );
            double lo = Math.Min(b0, b1),
                hi = Math.Max(b0, b1);
            double za,
                zb;
            if (first.Max < lo)
            {
                za = first.Max;
                zb = lo;
            }
            else if (hi < first.Min)
            {
                za = first.Min;
                zb = hi;
            }
            else
                za = zb = (Math.Max(first.Min, lo) + Math.Min(first.Max, hi)) / 2;
            double gap;
            double[] pa,
                pb;
            if (
                !ParallelAnnuli.Minimum(
                    separation,
                    first.Inner,
                    first.Outer,
                    second.Inner,
                    second.Outer,
                    out gap,
                    out pa,
                    out pb
                )
            )
                return false;
            var pointA = first.Origin + u * pa[0] + v * pa[1] + first.Axis * za;
            var pointB = first.Origin + u * pb[0] + v * pb[1] + first.Axis * zb;
            distance = Math.Sqrt(gap * gap + (za - zb) * (za - zb));
            midpoint = (pointA + pointB) / 2;
            return true;
        }
    }
}
