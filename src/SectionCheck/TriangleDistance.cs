using System;

namespace SectionCheck
{
    // Exact Euclidean distance between triangles, including piercing intersections.
    public static class TriangleDistance
    {
        static double[] Sub(double[] a, double[] b)
        {
            return new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };
        }

        static double[] Add(double[] a, double[] b, double t)
        {
            return new[] { a[0] + b[0] * t, a[1] + b[1] * t, a[2] + b[2] * t };
        }

        static double Dot(double[] a, double[] b)
        {
            return a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
        }

        static double[] Cross(double[] a, double[] b)
        {
            return new[]
            {
                a[1] * b[2] - a[2] * b[1],
                a[2] * b[0] - a[0] * b[2],
                a[0] * b[1] - a[1] * b[0],
            };
        }

        static double Clamp(double v)
        {
            return Math.Max(0, Math.Min(1, v));
        }

        static double[] Closest(double[] p, double[][] t)
        {
            var a = t[0];
            var b = t[1];
            var c = t[2];
            var ab = Sub(b, a);
            var ac = Sub(c, a);
            var ap = Sub(p, a);
            double d1 = Dot(ab, ap),
                d2 = Dot(ac, ap);
            if (d1 <= 0 && d2 <= 0)
                return a;
            var bp = Sub(p, b);
            double d3 = Dot(ab, bp),
                d4 = Dot(ac, bp);
            if (d3 >= 0 && d4 <= d3)
                return b;
            double vc = d1 * d4 - d3 * d2;
            if (vc <= 0 && d1 >= 0 && d3 <= 0)
                return Add(a, ab, d1 / (d1 - d3));
            var cp = Sub(p, c);
            double d5 = Dot(ab, cp),
                d6 = Dot(ac, cp);
            if (d6 >= 0 && d5 <= d6)
                return c;
            double vb = d5 * d2 - d1 * d6;
            if (vb <= 0 && d2 >= 0 && d6 <= 0)
                return Add(a, ac, d2 / (d2 - d6));
            double va = d3 * d6 - d5 * d4;
            if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0)
                return Add(b, Sub(c, b), (d4 - d3) / (d4 - d3 + d5 - d6));
            double denominator = va + vb + vc;
            if (Math.Abs(denominator) < 1e-30)
                throw new InvalidOperationException("Degenerate triangle.");
            return Add(Add(a, ab, vb / denominator), ac, vc / denominator);
        }

        static void Segments(
            double[] a,
            double[] b,
            double[] c,
            double[] d,
            out double[] p,
            out double[] q
        )
        {
            var u = Sub(b, a);
            var v = Sub(d, c);
            var w = Sub(a, c);
            double aa = Dot(u, u),
                bb = Dot(u, v),
                cc = Dot(v, v),
                dd = Dot(u, w),
                ee = Dot(v, w),
                s,
                t;
            if (aa < 1e-24)
            {
                s = 0;
                t = cc < 1e-24 ? 0 : Clamp(ee / cc);
            }
            else if (cc < 1e-24)
            {
                t = 0;
                s = Clamp(-dd / aa);
            }
            else
            {
                double denom = aa * cc - bb * bb;
                s = denom > 1e-24 ? Clamp((bb * ee - cc * dd) / denom) : 0;
                t = (bb * s + ee) / cc;
                if (t < 0)
                {
                    t = 0;
                    s = Clamp(-dd / aa);
                }
                else if (t > 1)
                {
                    t = 1;
                    s = Clamp((bb - dd) / aa);
                }
            }
            p = Add(a, u, s);
            q = Add(c, v, t);
        }

        static double[] Piercing(double[] a, double[] b, double[][] t)
        {
            var edge1 = Sub(t[1], t[0]);
            var edge2 = Sub(t[2], t[0]);
            var direction = Sub(b, a);
            var h = Cross(direction, edge2);
            double det = Dot(edge1, h);
            if (Math.Abs(det) < 1e-24)
                return null;
            var delta = Sub(a, t[0]);
            double u = Dot(delta, h) / det;
            if (u < 0 || u > 1)
                return null;
            var q = Cross(delta, edge1);
            double v = Dot(direction, q) / det;
            if (v < 0 || u + v > 1)
                return null;
            double parameter = Dot(edge2, q) / det;
            return parameter >= 0 && parameter <= 1 ? Add(a, direction, parameter) : null;
        }

        public static double Minimum(
            double[][] a,
            double[][] b,
            out double[] first,
            out double[] second
        )
        {
            double best = Double.PositiveInfinity;
            double[] pa = null,
                pb = null;
            Action<double[], double[]> consider = (p, q) =>
            {
                var delta = Sub(p, q);
                double squared = Dot(delta, delta);
                if (squared < best)
                {
                    best = squared;
                    pa = p;
                    pb = q;
                }
            };
            for (int i = 0; i < 3; i++)
            {
                var hit = Piercing(a[i], a[(i + 1) % 3], b);
                if (hit != null)
                    consider(hit, hit);
                hit = Piercing(b[i], b[(i + 1) % 3], a);
                if (hit != null)
                    consider(hit, hit);
                consider(a[i], Closest(a[i], b));
                consider(Closest(b[i], a), b[i]);
                for (int j = 0; j < 3; j++)
                {
                    double[] p,
                        q;
                    Segments(a[i], a[(i + 1) % 3], b[j], b[(j + 1) % 3], out p, out q);
                    consider(p, q);
                }
            }
            first = pa;
            second = pb;
            return Math.Sqrt(best);
        }
    }
}
