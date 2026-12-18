using System;
using System.Collections.Generic;

namespace SectionCheck
{
    public static class ParallelAnnuli
    {
        public static bool Minimum(
            double separation,
            double innerA,
            double outerA,
            double innerB,
            double outerB,
            out double gap,
            out double[] a,
            out double[] b
        )
        {
            gap = 0;
            a = null;
            b = null;
            if (separation > outerA + outerB)
            {
                a = new[] { outerA, 0.0 };
                b = new[] { separation - outerB, 0.0 };
                gap = separation - outerA - outerB;
                return true;
            }
            if (innerA > separation + outerB)
            {
                a = new[] { innerA, 0.0 };
                b = new[] { separation + outerB, 0.0 };
                gap = innerA - separation - outerB;
                return true;
            }
            if (innerB > separation + outerA)
            {
                a = new[] { -outerA, 0.0 };
                b = new[] { separation - innerB, 0.0 };
                gap = innerB - separation - outerA;
                return true;
            }
            var candidates = new List<double[]>();
            foreach (double r in new[] { innerA, outerA })
            foreach (double sign in new[] { -1.0, 1.0 })
            {
                candidates.Add(new[] { sign * r, 0 });
                candidates.Add(new[] { 0, sign * r });
            }
            foreach (double r in new[] { innerB, outerB })
            foreach (double sign in new[] { -1.0, 1.0 })
            {
                candidates.Add(new[] { separation + sign * r, 0 });
                candidates.Add(new[] { separation, sign * r });
            }
            if (separation > 1e-12)
                foreach (double ra in new[] { innerA, outerA })
                foreach (double rb in new[] { innerB, outerB })
                {
                    double x = (ra * ra - rb * rb + separation * separation) / (2 * separation),
                        y2 = ra * ra - x * x;
                    if (y2 >= -1e-12)
                    {
                        double y = Math.Sqrt(Math.Max(0, y2));
                        candidates.Add(new[] { x, y });
                        candidates.Add(new[] { x, -y });
                    }
                }
            foreach (var p in candidates)
            {
                double da = Math.Sqrt(p[0] * p[0] + p[1] * p[1]),
                    db = Math.Sqrt((p[0] - separation) * (p[0] - separation) + p[1] * p[1]);
                if (
                    da >= innerA - 1e-10
                    && da <= outerA + 1e-10
                    && db >= innerB - 1e-10
                    && db <= outerB + 1e-10
                )
                {
                    a = p;
                    b = p;
                    return true;
                }
            }
            return false;
        }
    }
}
