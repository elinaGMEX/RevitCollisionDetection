using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace SectionCheck
{
    // Infer an end sleeve from the fitting's circular boundary faces, not from the overlap.
    // Only a direct physical joint or the two ends of one straight intermediate curve qualify.
    internal static class RoundJointGeometry
    {
        sealed class Band
        {
            public double Lo,
                Hi,
                LowRadius,
                HighRadius;
            public readonly List<Arc> Low = new List<Arc>(),
                High = new List<Arc>();
        }

        static IEnumerable<Connector> Peers(Connector port)
        {
            return port
                .AllRefs.Cast<Connector>()
                .Where(p =>
                    p.Owner.Id != port.Owner.Id && Geometry.Physical(p) && port.IsConnectedTo(p)
                );
        }

        static double Radial(XYZ p, XYZ origin, XYZ axis)
        {
            var d = p - origin;
            return (d - axis * d.DotProduct(axis)).GetLength();
        }

        static bool Circle(IEnumerable<Arc> arcs, Transform frame, double tolerance)
        {
            var intervals = new List<Tuple<double, double>>();
            foreach (var arc in arcs)
            {
                var points = arc.Tessellate().Select(frame.Inverse.OfPoint).ToList();
                if (points.Count < 2)
                    continue;
                double start = Math.Atan2(points[0].Y, points[0].X),
                    sweep = 0;
                for (int i = 1; i < points.Count; i++)
                {
                    double d =
                        Math.Atan2(points[i].Y, points[i].X)
                        - Math.Atan2(points[i - 1].Y, points[i - 1].X);
                    while (d > Math.PI)
                        d -= 2 * Math.PI;
                    while (d < -Math.PI)
                        d += 2 * Math.PI;
                    sweep += d;
                }
                double lo = Math.Min(start, start + sweep),
                    length = Math.Abs(sweep);
                lo = (lo % (2 * Math.PI) + 2 * Math.PI) % (2 * Math.PI);
                double hi = lo + length;
                intervals.Add(Tuple.Create(lo, Math.Min(hi, 2 * Math.PI)));
                if (hi > 2 * Math.PI)
                    intervals.Add(Tuple.Create(0d, hi - 2 * Math.PI));
            }
            double end = 0;
            foreach (var interval in intervals.OrderBy(p => p.Item1))
            {
                if (interval.Item1 > end + tolerance)
                    return false;
                end = Math.Max(end, interval.Item2);
            }
            return end >= 2 * Math.PI - tolerance;
        }

        static double EndDepth(Node fitting, Connector port, Settings settings)
        {
            var frame = fitting.Context.Transform.Multiply(port.CoordinateSystem);
            var axis = frame.BasisZ;
            var origin = frame.Origin;
            double numeric = Math.Max(settings.ContactToleranceMm / 304.8, 1e-7),
                align = Math.Max(settings.MountingAxisToleranceMm / 304.8, numeric),
                radius = port.Radius;
            var bands = new List<Band>();
            foreach (var part in fitting.Parts)
            foreach (Face face in part.Solid.Faces)
            {
                var revolved = face as RevolvedFace;
                if (
                    !(face is CylindricalFace)
                    && !(face is ConicalFace)
                    && (revolved == null || !(revolved.Curve is Line))
                )
                    continue;
                var arcs = face
                    .EdgeLoops.Cast<EdgeArray>()
                    .SelectMany(l => l.Cast<Edge>())
                    .Select(e => e.AsCurve() as Arc)
                    .Where(a => a != null)
                    .ToList();
                if (
                    arcs.Count < 2
                    || arcs.Any(a =>
                        Math.Abs(a.Normal.DotProduct(axis)) < 0.9999
                        || a.Radius < radius - numeric
                        || Radial(a.Center, origin, axis) > align
                    )
                )
                    continue;
                double lo = arcs.Min(a => (a.Center - origin).DotProduct(axis)),
                    hi = arcs.Max(a => (a.Center - origin).DotProduct(axis));
                if (hi <= numeric || hi - lo <= numeric || lo > hi)
                    continue;
                var low = arcs.Where(a =>
                        Math.Abs((a.Center - origin).DotProduct(axis) - lo) <= numeric
                    )
                    .ToList();
                var high = arcs.Where(a =>
                        Math.Abs((a.Center - origin).DotProduct(axis) - hi) <= numeric
                    )
                    .ToList();
                if (
                    low.Count == 0
                    || high.Count == 0
                    || low.Max(c => c.Radius) - low.Min(c => c.Radius) > numeric
                    || high.Max(c => c.Radius) - high.Min(c => c.Radius) > numeric
                )
                    continue;
                double lowRadius = low[0].Radius,
                    highRadius = high[0].Radius;
                var band = bands.FirstOrDefault(b =>
                    Math.Abs(b.Lo - lo) <= numeric
                    && Math.Abs(b.Hi - hi) <= numeric
                    && Math.Abs(b.LowRadius - lowRadius) <= numeric
                    && Math.Abs(b.HighRadius - highRadius) <= numeric
                );
                if (band == null)
                {
                    band = new Band
                    {
                        Lo = lo,
                        Hi = hi,
                        LowRadius = lowRadius,
                        HighRadius = highRadius,
                    };
                    bands.Add(band);
                }
                band.Low.AddRange(low);
                band.High.AddRange(high);
            }
            var valid = bands
                .Where(b =>
                    Circle(b.Low, frame, numeric / radius)
                    && Circle(b.High, frame, numeric / radius)
                )
                .ToList();
            double end = 0;
            bool changed;
            do
            {
                changed = false;
                foreach (var b in valid)
                    if (b.Lo <= end + numeric && b.Hi > end + numeric)
                    {
                        end = b.Hi;
                        changed = true;
                    }
            } while (changed);
            if (end <= numeric)
                return 0;
            // A sleeve must not run through another connector or a branch of the fitting.
            foreach (
                var other in Geometry
                    .Connectors(fitting.Element)
                    .Where(Geometry.Physical)
                    .Where(p => p.Id != port.Id)
            )
            {
                var p = fitting.Context.Transform.OfPoint(other.Origin);
                double z = (p - origin).DotProduct(axis);
                if (
                    z > numeric
                    && z < end + numeric
                    && Radial(p, origin, axis) < radius + Geometry.PortRadius(other) + align
                )
                    return 0;
            }
            return end;
        }

        static bool End(
            Node fitting,
            Connector port,
            Connector peer,
            Settings settings,
            out SocketRegion region
        )
        {
            region = null;
            var curve = peer.Owner as MEPCurve;
            if (
                curve == null
                || !(fitting.Element is FamilyInstance)
                || fitting.Errors.Count > 0
                || fitting.Parts.Count == 0
            )
                return false;
            var category = fitting.Element.Category;
            if (
                category == null
                || !new[]
                {
                    BuiltInCategory.OST_PipeFitting,
                    BuiltInCategory.OST_PipeAccessory,
                    BuiltInCategory.OST_DuctFitting,
                    BuiltInCategory.OST_DuctAccessory,
                }.Contains((BuiltInCategory)category.Id.IntegerValue)
            )
                return false;
            if (
                port.Shape != ConnectorProfileType.Round
                || peer.Shape != port.Shape
                || port.Domain != peer.Domain
                || !port.IsConnectedTo(peer)
            )
                return false;
            double pad = Math.Max(settings.ContactToleranceMm / 304.8, 1e-7),
                align = Math.Max(settings.MountingAxisToleranceMm / 304.8, pad);
            if (Math.Abs(port.Radius - peer.Radius) > pad)
                return false;
            var location = curve.Location as LocationCurve;
            var line = location == null ? null : location.Curve as Line;
            if (
                line == null
                || Math.Min(
                    line.GetEndPoint(0).DistanceTo(peer.Origin),
                    line.GetEndPoint(1).DistanceTo(peer.Origin)
                ) > pad
            )
                return false;
            double dot = port.CoordinateSystem.BasisZ.DotProduct(peer.CoordinateSystem.BasisZ);
            if (dot > -0.9999)
                return false;
            double depth = EndDepth(fitting, port, settings);
            if (depth <= pad || depth > 2 * port.Radius * settings.LocalJointMaxDiameters)
                return false;
            var axis = port.CoordinateSystem.BasisZ;
            var delta = peer.Origin - port.Origin;
            double axial = delta.DotProduct(axis),
                radial = (delta - axis * axial).GetLength();
            // Do not learn an arbitrary deep insertion from the intersecting geometry.
            if (axial > pad || -axial > depth + pad || line.Length + axial <= pad)
                return false;
            double drift = radial + Math.Sqrt(Math.Max(0, 1 - dot * dot)) * (depth - axial);
            if (drift > align)
                return false;
            var frame = fitting.Context.Transform.Multiply(port.CoordinateSystem);
            frame.Origin = frame.OfPoint(new XYZ(0, 0, (axial + depth) / 2));
            region = new SocketRegion(
                frame,
                port.Radius / Math.Abs(dot) + drift + pad,
                port.Radius / Math.Abs(dot) + drift + pad,
                (depth - axial) / 2 + pad,
                true
            );
            return true;
        }

        public static bool TryRegions(
            Node a,
            Node b,
            Connector first,
            Connector last,
            int hops,
            Settings settings,
            out SocketRegion start,
            out SocketRegion end,
            out string proof
        )
        {
            start = end = null;
            proof = null;
            if (hops == 1)
            {
                if (a.Element is MEPCurve)
                {
                    if (!End(b, last, first, settings, out end))
                        return false;
                    start = end;
                }
                else if (b.Element is MEPCurve)
                {
                    if (!End(a, first, last, settings, out start))
                        return false;
                    end = start;
                }
                else
                    return false;
            }
            else if (hops == 2)
            {
                var p = Peers(first).Where(c => c.Owner is MEPCurve).ToList();
                var q = Peers(last).Where(c => c.Owner is MEPCurve).ToList();
                if (
                    p.Count != 1
                    || q.Count != 1
                    || p[0].Owner.Id != q[0].Owner.Id
                    || p[0].Id == q[0].Id
                    || !End(a, first, p[0], settings, out start)
                    || !End(b, last, q[0], settings, out end)
                )
                    return false;
            }
            else
                return false;
            proof =
                "Посадка подтверждена физическими портами и непрерывным круговым профилем торцевой части; исключается только локальная зона соединения.";
            return true;
        }
    }
}
