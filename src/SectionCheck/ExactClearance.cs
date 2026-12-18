using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace SectionCheck
{
    internal static class ExactClearance
    {
        static List<double[][]> Triangles(Solid solid)
        {
            var result = new List<double[][]>();
            foreach (Face face in solid.Faces)
            {
                // Curved faces and curved trim edges require a different exact solver.
                // Never treat an approximate tessellation as proof that clearance passes.
                if (!(face is PlanarFace))
                    return null;
                foreach (EdgeArray loop in face.EdgeLoops)
                foreach (Edge edge in loop)
                    if (!(edge.AsCurve() is Line))
                        return null;
                var mesh = face.Triangulate();
                for (int i = 0; i < mesh.NumTriangles; i++)
                {
                    var triangle = mesh.get_Triangle(i);
                    result.Add(
                        Enumerable
                            .Range(0, 3)
                            .Select(v =>
                            {
                                var p = triangle.get_Vertex(v);
                                return new[] { p.X, p.Y, p.Z };
                            })
                            .ToArray()
                    );
                }
            }
            return result.Count == 0 ? null : result;
        }

        public static bool TryMinimum(Solid a, Solid b, out double distance, out XYZ midpoint)
        {
            distance = Double.PositiveInfinity;
            midpoint = null;
            var first = Triangles(a);
            var second = Triangles(b);
            if (first == null || second == null)
                return CylinderClearance.TryMinimum(a, b, out distance, out midpoint);
            foreach (var ta in first)
            foreach (var tb in second)
            {
                double[] p,
                    q;
                double value = TriangleDistance.Minimum(ta, tb, out p, out q);
                if (value < distance)
                {
                    distance = value;
                    midpoint = new XYZ((p[0] + q[0]) / 2, (p[1] + q[1]) / 2, (p[2] + q[2]) / 2);
                }
            }
            return midpoint != null;
        }
    }
}
