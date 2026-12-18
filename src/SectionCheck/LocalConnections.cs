using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace SectionCheck
{
    internal sealed class LocalConnections
    {
        internal sealed class UnverifiedConnection : Exception
        {
            public UnverifiedConnection(string message)
                : base(message) { }
        }

        sealed class Edge
        {
            public Connector From,
                To;
        }

        sealed class Route
        {
            public Connector Start,
                Incoming;
            public int Hops;
            public double Length;
            public HashSet<int> Visited;
        }

        readonly Dictionary<string, List<Tuple<SocketRegion, SocketRegion>>> verifiedPairs =
            new Dictionary<string, List<Tuple<SocketRegion, SocketRegion>>>();
        readonly HashSet<string> changedProfiles = new HashSet<string>();
        readonly HashSet<string> certified = new HashSet<string>();
        readonly Dictionary<string, List<Tuple<SocketRegion, SocketRegion>>> possible =
            new Dictionary<string, List<Tuple<SocketRegion, SocketRegion>>>();
        readonly List<string> evidence = new List<string>();
        public IEnumerable<string> Evidence
        {
            get { return evidence; }
        }
        readonly Settings settings;
        readonly Dictionary<string, List<Edge>> edges = new Dictionary<string, List<Edge>>();
        readonly Dictionary<string, SocketRegion> sockets = new Dictionary<string, SocketRegion>();
        readonly Dictionary<string, List<Tuple<SocketRegion, SocketRegion>>> pairs =
            new Dictionary<string, List<Tuple<SocketRegion, SocketRegion>>>();
        public int RegionCount
        {
            get { return pairs.Values.Sum(p => p.Count); }
        }

        public LocalConnections(Settings value)
        {
            settings = value;
        }

        // Physical neighbours and the branches of one fitting form an intentional
        // assembly interface. A system name or an arbitrary graph path is not proof.

        static Element Host(Node node)
        {
            var insulation = node.Element as InsulationLiningBase;
            return AssemblyMembership.Root(
                insulation == null
                    ? node.Element
                    : node.Context.Doc.GetElement(insulation.HostElementId)
            );
        }

        string Key(Context context, Element element)
        {
            return context.Path + "|" + element.Id.IntegerValue;
        }

        List<Edge> Edges(Context context, Element element)
        {
            var key = Key(context, element);
            List<Edge> found;
            if (edges.TryGetValue(key, out found))
                return found;
            found = new List<Edge>();
            foreach (var port in Geometry.Connectors(element).Where(Geometry.Physical))
            {
                if (!port.IsConnected)
                    continue;
                foreach (Connector peer in port.AllRefs)
                {
                    if (
                        !Geometry.Physical(peer)
                        || peer.Owner.Id == element.Id
                        || port.Domain != peer.Domain
                    )
                        continue;
                    if (port.IsConnectedTo(peer))
                        found.Add(new Edge { From = port, To = peer });
                }
            }
            edges[key] = found;
            return found;
        }

        List<Tuple<SocketRegion, SocketRegion>> Pairs(Node a, Node b)
        {
            var key = Identity.Pair(a.Info.Key, b.Info.Key);
            List<Tuple<SocketRegion, SocketRegion>> result;
            if (pairs.TryGetValue(key, out result))
                return result;
            result = new List<Tuple<SocketRegion, SocketRegion>>();
            possible[key] = new List<Tuple<SocketRegion, SocketRegion>>();
            verifiedPairs[key] = new List<Tuple<SocketRegion, SocketRegion>>();
            if (
                a.Context.Path != b.Context.Path
                || !a.Context.Doc.Equals(b.Context.Doc)
                || a.Info.Group != b.Info.Group
                || a.Info.Group == Groups.Unknown
                || ZoneVolumes.IsZone(a.Info.Group)
            )
            {
                pairs[key] = result;
                return result;
            }
            var firstElement = Host(a);
            var lastElement = Host(b);
            if (firstElement == null || lastElement == null)
                return result;
            var lastPorts = Geometry.Connectors(lastElement).Where(Geometry.Physical).ToList();
            if (lastPorts.Count == 0)
            {
                pairs[key] = result;
                return result;
            }
            double lastRadius = lastPorts.Max(c => Geometry.PortRadius(c));
            foreach (var start in Edges(a.Context, firstElement))
            {
                double startRadius = Geometry.PortRadius(start.From);
                double maximum =
                    2 * Math.Max(startRadius, lastRadius) * settings.LocalJointMaxDiameters;
                var queue = new Queue<Route>();
                queue.Enqueue(
                    new Route
                    {
                        Start = start.From,
                        Incoming = start.To,
                        Hops = 1,
                        Length = start.From.Origin.DistanceTo(start.To.Origin),
                        Visited = new HashSet<int>
                        {
                            firstElement.Id.IntegerValue,
                            start.To.Owner.Id.IntegerValue,
                        },
                    }
                );
                while (queue.Count > 0)
                {
                    var route = queue.Dequeue();
                    if (
                        (route.Length > maximum && route.Hops > 1)
                        || route.Hops > settings.LocalJointMaxHops
                    )
                        continue;
                    var owner = route.Incoming.Owner;
                    if (owner.Id == lastElement.Id)
                    {
                        double budget =
                            2
                            * Math.Max(startRadius, Geometry.PortRadius(route.Incoming))
                            * settings.LocalJointMaxDiameters;
                        if (route.Hops == 1 || route.Length <= budget)
                        {
                            SocketRegion reference = null;
                            bool changed = false;
                            string proof = null;
                            bool approved =
                                route.Hops == 1
                                && TrayJointProfiles.TryRegion(
                                    a,
                                    b,
                                    route.Start,
                                    route.Incoming,
                                    settings,
                                    out reference,
                                    out changed,
                                    out proof
                                );
                            if (route.Hops != 1)
                            {
                                reference = null;
                                changed = false;
                                proof = null;
                            }
                            SocketRegion roundFirst = null,
                                roundLast = null;
                            bool roundApproved =
                                !approved
                                && !changed
                                && RoundJointGeometry.TryRegions(
                                    a,
                                    b,
                                    route.Start,
                                    route.Incoming,
                                    route.Hops,
                                    settings,
                                    out roundFirst,
                                    out roundLast,
                                    out proof
                                );
                            var first =
                                approved ? reference
                                : roundApproved ? roundFirst
                                : Socket(a, route.Start);
                            var last =
                                approved ? reference
                                : roundApproved ? roundLast
                                : Socket(b, route.Incoming);
                            var region = Tuple.Create(first, last);
                            result.Add(region);
                            if (
                                approved
                                || roundApproved
                                || !changed
                                    && route.Hops == 1
                                    && CertifiedPorts(route.Start, route.Incoming)
                            )
                            {
                                verifiedPairs[key].Add(region);
                                certified.Add(key);
                            }
                            if (
                                !approved
                                && !roundApproved
                                && !(route.Hops == 1 && CertifiedPorts(route.Start, route.Incoming))
                            )
                                possible[key]
                                    .Add(
                                        Tuple.Create(
                                            Socket(a, route.Start, true),
                                            Socket(b, route.Incoming, true)
                                        )
                                    );
                            if (changed)
                                changedProfiles.Add(key);
                            evidence.Add(
                                key
                                    + "; физический путь: "
                                    + route.Hops
                                    + "; "
                                    + (
                                        proof
                                        ?? (
                                            certified.Contains(key)
                                                ? "посадка подтверждена коннекторами"
                                                : "посадка требует проверки"
                                        )
                                    )
                            );
                        }
                        break;
                    }
                    if (route.Hops >= settings.LocalJointMaxHops || !Bridge(owner))
                        continue;
                    foreach (var next in Edges(a.Context, owner))
                    {
                        int id = next.To.Owner.Id.IntegerValue;
                        if (route.Visited.Contains(id) || next.From.Id == route.Incoming.Id)
                            continue;
                        double travel = route.Incoming.Origin.DistanceTo(next.From.Origin);
                        var curve = owner as MEPCurve;
                        if (curve != null)
                        {
                            var location = curve.Location as LocationCurve;
                            if (location == null)
                                continue;
                            travel = Math.Max(travel, location.Curve.Length);
                        }
                        double length =
                            route.Length + travel + next.From.Origin.DistanceTo(next.To.Origin);
                        if (length > maximum)
                            continue;
                        var visited = new HashSet<int>(route.Visited);
                        visited.Add(id);
                        queue.Enqueue(
                            new Route
                            {
                                Start = route.Start,
                                Incoming = next.To,
                                Hops = route.Hops + 1,
                                Length = length,
                                Visited = visited,
                            }
                        );
                    }
                }
            }
            pairs[key] = result;
            return result;
        }

        static bool Bridge(Element element)
        {
            return AssemblyMembership.CanOwnInterface(element);
        }

        SocketRegion Socket(Node node, Connector port, bool broad = false)
        {
            var key = node.Info.Key + "|" + port.Id + "|" + broad;
            SocketRegion cached;
            if (sockets.TryGetValue(key, out cached))
                return cached;
            bool round = port.Shape == ConnectorProfileType.Round;
            double radius = Geometry.PortRadius(port),
                x = round ? radius : port.Width / 2,
                y = round ? radius : port.Height / 2;
            double pad = Math.Max(
                settings.ContactToleranceMm / 304.8,
                node.Context.Doc.Application.ShortCurveTolerance
            );
            var frame = node.Context.Transform.Multiply(port.CoordinateSystem);
            var inverse = frame.Inverse;
            foreach (var part in node.Parts)
            foreach (Autodesk.Revit.DB.Edge edge in part.Solid.Edges)
            {
                var points = edge.Tessellate();
                for (int i = 1; i < points.Count; i++)
                {
                    var p = inverse.OfPoint(points[i - 1]);
                    var q = inverse.OfPoint(points[i]);
                    double lo = 0,
                        hi = 1;
                    if (Math.Abs(q.Z - p.Z) < 1e-12)
                    {
                        if (Math.Abs(p.Z) > pad)
                            continue;
                    }
                    else
                    {
                        double first = (-pad - p.Z) / (q.Z - p.Z),
                            last = (pad - p.Z) / (q.Z - p.Z);
                        lo = Math.Max(0, Math.Min(first, last));
                        hi = Math.Min(1, Math.Max(first, last));
                        if (lo > hi)
                            continue;
                    }
                    foreach (double t in new[] { lo, hi })
                    {
                        var v = p + (q - p) * t;
                        if (round)
                            x = Math.Max(x, Math.Sqrt(v.X * v.X + v.Y * v.Y));
                        else
                        {
                            x = Math.Max(x, Math.Abs(v.X));
                            y = Math.Max(y, Math.Abs(v.Y));
                        }
                    }
                }
            }
            double depth = broad
                ? Math.Max(2 * radius, settings.ConnectionZoneLengthMm / 609.6)
                : Math.Max(settings.ContactToleranceMm / 304.8, port.EngagementLength);
            cached = new SocketRegion(frame, x + pad, y + pad, depth, round);
            sockets[key] = cached;
            return cached;
        }

        bool CertifiedPorts(Connector a, Connector b)
        {
            if (a.Domain != b.Domain || a.Shape != b.Shape)
                return false;
            double sizeTolerance = settings.ContactToleranceMm / 304.8;
            if (
                a.Shape == ConnectorProfileType.Round
                    ? Math.Abs(a.Radius - b.Radius) > sizeTolerance
                    : Math.Abs(a.Width - b.Width) > sizeTolerance
                        || Math.Abs(a.Height - b.Height) > sizeTolerance
            )
                return false;
            if (a.CoordinateSystem.BasisZ.DotProduct(b.CoordinateSystem.BasisZ) > -0.999)
                return false;
            double pad = settings.ContactToleranceMm / 304.8;
            var delta = b.Origin - a.Origin;
            double axial = delta.DotProduct(a.CoordinateSystem.BasisZ),
                radial = (delta - a.CoordinateSystem.BasisZ * axial).GetLength();
            return radial <= pad
                && a.EngagementLength > 0
                && b.EngagementLength > 0
                && Math.Abs(axial) <= a.EngagementLength + b.EngagementLength + pad;
        }

        public bool HasPhysicalPath(Node a, Node b)
        {
            return Pairs(a, b).Count > 0;
        }

        public bool Contains(Node a, Node b, XYZ point)
        {
            return Pairs(a, b).Count > 0
                && !changedProfiles.Contains(Identity.Pair(a.Info.Key, b.Info.Key))
                && certified.Contains(Identity.Pair(a.Info.Key, b.Info.Key))
                && verifiedPairs[Identity.Pair(a.Info.Key, b.Info.Key)]
                    .Any(p => p.Item1.Contains(point) && p.Item2.Contains(point));
        }

        public List<Solid> Outside(Node a, Node b, Solid intersection, double tolerance)
        {
            Pairs(a, b);
            var pieces = new List<Solid> { intersection };
            if (changedProfiles.Contains(Identity.Pair(a.Info.Key, b.Info.Key)))
                return pieces;
            foreach (var pair in verifiedPairs[Identity.Pair(a.Info.Key, b.Info.Key)])
            {
                var remaining = new List<Solid>();
                foreach (var piece in pieces)
                {
                    if (pair.Item1.Contains(piece) && pair.Item2.Contains(piece))
                        continue;
                    remaining.AddRange(
                        SocketRegion.Outside(
                            piece,
                            pair.Item1.Planes.Concat(pair.Item2.Planes),
                            tolerance
                        )
                    );
                }
                pieces = remaining;
                if (pieces.Count == 0)
                    break;
            }
            return pieces;
        }

        bool Separated(Node a, Node b, Solid sa, Solid sb)
        {
            Pairs(a, b);
            return verifiedPairs[Identity.Pair(a.Info.Key, b.Info.Key)]
                .Any(p => p.Item1.Separates(sa, sb) || p.Item2.Separates(sa, sb));
        }

        public List<Solid> Intersections(
            Node a,
            Node b,
            Solid sa,
            Solid sb,
            Scope scope,
            double tolerance
        )
        {
            if (Separated(a, b, sa, sb))
                return new List<Solid>();
            Exception failure;
            try
            {
                var intersection = Geometry.Intersect(sa, sb);
                if (intersection.Volume <= tolerance)
                    return new List<Solid>();
                var scoped = Geometry.Intersect(intersection, scope.Solid);
                Pairs(a, b);
                var key = Identity.Pair(a.Info.Key, b.Info.Key);
                if (
                    scoped.Volume > tolerance
                    && !changedProfiles.Contains(key)
                    && !verifiedPairs[key]
                        .Any(p => p.Item1.Contains(scoped) && p.Item2.Contains(scoped))
                    && possible.ContainsKey(key)
                    && possible[key].Any(p => p.Item1.Contains(scoped) && p.Item2.Contains(scoped))
                )
                    throw new UnverifiedConnection(
                        "Пересечение находится в предполагаемой посадке физически соединённых деталей, но размер посадки не подтверждён. Требуется проверка соединения."
                    );
                return scoped.Volume <= tolerance
                    ? new List<Solid>()
                    : Outside(a, b, scoped, tolerance);
            }
            catch (Exception ex)
            {
                if (ex is UnverifiedConnection)
                    throw;
                failure = ex;
            }
            if (Pairs(a, b).Count > 0)
                foreach (
                    bool trimA in b.Element is MEPCurve
                        ? new[] { false, true }
                        : new[] { true, false }
                )
                    try
                    {
                        var hits = new List<Solid>();
                        foreach (var part in Outside(a, b, trimA ? sa : sb, tolerance))
                        {
                            if (Separated(a, b, part, trimA ? sb : sa))
                                continue;
                            var intersection = Geometry.Intersect(part, trimA ? sb : sa);
                            if (intersection.Volume <= tolerance)
                                continue;
                            intersection = Geometry.Intersect(intersection, scope.Solid);
                            if (intersection.Volume > tolerance)
                                hits.Add(intersection);
                        }
                        return hits;
                    }
                    catch (Exception fallbackError)
                    {
                        DiagnosticLog.Record("LocalConnections fallback", fallbackError);
                    }
            throw new InvalidOperationException(
                "Не удалось проверить объём вне штатного соединения.",
                failure
            );
        }
    }
}
