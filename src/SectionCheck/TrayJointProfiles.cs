using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;

namespace SectionCheck
{
    public sealed class TrayPortProfile
    {
        public string PortKey;
        public double[] MinMm,
            MaxMm,
            Alignment;
    }

    public sealed class TrayJointProfile
    {
        public string Key,
            GeometryHash,
            Family,
            Type,
            CurveType,
            Evidence;
        public List<TrayPortProfile> Ports = new List<TrayPortProfile>();
    }

    // Approved reference data, never inferred from an arbitrary clash during a project scan.
    public static class TrayJointProfiles
    {
        public static List<TrayJointProfile> Defaults()
        {
            using (
                var stream = typeof(TrayJointProfiles).Assembly.GetManifestResourceStream(
                    "SectionCheck.JointProfiles.json"
                )
            )
            {
                if (stream == null)
                    return new List<TrayJointProfile>();
                using (var reader = new StreamReader(stream))
                    return Json.Read<List<TrayJointProfile>>(reader.ReadToEnd());
            }
        }

        static double R(double x, int digits)
        {
            var value = Math.Round(x, digits);
            return value == 0 ? 0 : value;
        }

        static double[] Point(XYZ p)
        {
            return new[] { R(p.X * 304.8, 3), R(p.Y * 304.8, 3), R(p.Z * 304.8, 3) };
        }

        static double[] Vector(XYZ p)
        {
            return new[] { R(p.X, 8), R(p.Y, 8), R(p.Z, 8) };
        }

        static string Hash(object value)
        {
            using (var hash = SHA256.Create())
                return BitConverter
                    .ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(CanonicalJson.Write(value))))
                    .Replace("-", "");
        }

        static object[] Parameters(Element element)
        {
            return element
                .Parameters.Cast<Parameter>()
                .Where(p => p.Id.IntegerValue > 0 && p.StorageType == StorageType.Double)
                .Select(p => new { Name = p.Definition.Name, Value = R(p.AsDouble(), 9) })
                .OrderBy(p => p.Name, StringComparer.Ordinal)
                .ThenBy(p => p.Value)
                .Cast<object>()
                .ToArray();
        }

        static string ProfileKey(CableTray curve, FamilyInstance fitting)
        {
            return Hash(
                new
                {
                    Family = fitting.Symbol.FamilyName,
                    Type = fitting.Symbol.Name,
                    CurveType = curve.Document.GetElement(curve.GetTypeId()).Name,
                    Width = R(
                        curve.get_Parameter(BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM).AsDouble()
                            * 304.8,
                        3
                    ),
                    Height = R(
                        curve.get_Parameter(BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM).AsDouble()
                            * 304.8,
                        3
                    ),
                    Fitting = Parameters(fitting),
                    FittingType = Parameters(fitting.Symbol),
                    CurveTypeParameters = Parameters(curve.Document.GetElement(curve.GetTypeId())),
                }
            );
        }

        static string PortKey(FamilyInstance fitting, Connector port)
        {
            var frame = fitting.GetTransform().Inverse.Multiply(port.CoordinateSystem);
            return Hash(
                new
                {
                    Origin = Point(frame.Origin),
                    X = Vector(frame.BasisX),
                    Y = Vector(frame.BasisY),
                    Z = Vector(frame.BasisZ),
                    Width = R(port.Width * 304.8, 3),
                    Height = R(port.Height * 304.8, 3),
                }
            );
        }

        static double[] Alignment(Connector curve, Connector fitting)
        {
            return new[]
            {
                curve.CoordinateSystem.BasisX.DotProduct(fitting.CoordinateSystem.BasisX),
                curve.CoordinateSystem.BasisY.DotProduct(fitting.CoordinateSystem.BasisY),
                curve.CoordinateSystem.BasisZ.DotProduct(fitting.CoordinateSystem.BasisZ),
            };
        }

        static string GeometryHash(
            FamilyInstance fitting,
            IEnumerable<Solid> parts,
            Transform context
        )
        {
            var inverse = context.Multiply(fitting.GetTransform()).Inverse;
            var solids = new List<object>();
            foreach (var solid in parts)
            {
                var edges = new List<string>();
                foreach (Edge edge in solid.Edges)
                {
                    var points = edge.Tessellate()
                        .Select(p =>
                            String.Join(
                                ",",
                                Point(inverse.OfPoint(p))
                                    .Select(v => v.ToString("R", CultureInfo.InvariantCulture))
                            )
                        )
                        .ToArray();
                    var forward = String.Join(";", points);
                    var reverse = String.Join(";", points.Reverse());
                    edges.Add(String.CompareOrdinal(forward, reverse) < 0 ? forward : reverse);
                }
                solids.Add(
                    new
                    {
                        Volume = R(solid.Volume * Math.Pow(304.8, 3), 3),
                        Faces = solid.Faces.Size,
                        Edges = edges.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
                    }
                );
            }
            return Hash(
                solids.Select(CanonicalJson.Write).OrderBy(x => x, StringComparer.Ordinal).ToArray()
            );
        }

        static List<Solid> CompleteGeometry(Element e)
        {
            string source,
                problem;
            bool nonVolume;
            var parts = Geometry.ExtractDetailed(
                e,
                Transform.Identity,
                out source,
                out problem,
                out nonVolume
            );
            if (parts.Count == 0 || !String.IsNullOrEmpty(problem))
                throw new InvalidOperationException(
                    "Нельзя подтвердить профиль по неполной геометрии: " + problem
                );
            return parts;
        }

        public static TrayJointProfile CreateReference(
            CableTray curve,
            FamilyInstance fitting,
            string evidence
        )
        {
            if (String.IsNullOrWhiteSpace(evidence))
                throw new ArgumentException("Нужно основание подтверждения контрольного узла.");
            var fittingParts = CompleteGeometry(fitting);
            var key = ProfileKey(curve, fitting);
            var profile = new TrayJointProfile
            {
                Key = key,
                GeometryHash = GeometryHash(fitting, fittingParts, Transform.Identity),
                Family = fitting.Symbol.FamilyName,
                Type = fitting.Symbol.Name,
                CurveType = curve.Document.GetElement(curve.GetTypeId()).Name,
                Evidence = evidence,
            };
            foreach (
                var port in Geometry
                    .Connectors(fitting)
                    .Where(p => p.Shape == ConnectorProfileType.Rectangular && p.IsConnected)
            )
            foreach (Connector peer in port.AllRefs)
            {
                var member = peer.Owner as CableTray;
                if (
                    member == null
                    || !port.IsConnectedTo(peer)
                    || ProfileKey(member, fitting) != key
                )
                    continue;
                var points = new List<XYZ>();
                foreach (var a in fittingParts)
                foreach (var b in CompleteGeometry(member))
                {
                    var intersection = Geometry.Intersect(a, b);
                    if (intersection.Volume <= 0.01 / Math.Pow(304.8, 3))
                        continue;
                    foreach (Edge edge in intersection.Edges)
                        points.AddRange(
                            edge.Tessellate().Select(port.CoordinateSystem.Inverse.OfPoint)
                        );
                }
                if (points.Count == 0)
                    continue;
                profile.Ports.Add(
                    new TrayPortProfile
                    {
                        PortKey = PortKey(fitting, port),
                        MinMm = new[]
                        {
                            points.Min(p => p.X) * 304.8,
                            points.Min(p => p.Y) * 304.8,
                            points.Min(p => p.Z) * 304.8,
                        },
                        MaxMm = new[]
                        {
                            points.Max(p => p.X) * 304.8,
                            points.Max(p => p.Y) * 304.8,
                            points.Max(p => p.Z) * 304.8,
                        },
                        Alignment = Alignment(peer, port),
                    }
                );
            }
            profile.Ports = profile
                .Ports.GroupBy(p => p.PortKey)
                .Select(g => g.First())
                .OrderBy(p => p.PortKey, StringComparer.Ordinal)
                .ToList();
            if (profile.Ports.Count == 0)
                throw new InvalidOperationException(
                    "В контрольном узле нет объёмных сопряжений лотка."
                );
            return profile;
        }

        internal static bool TryRegion(
            Node a,
            Node b,
            Connector first,
            Connector last,
            Settings settings,
            out SocketRegion region,
            out bool changed,
            out string proof
        )
        {
            region = null;
            changed = false;
            proof = null;
            var curveNode =
                a.Element is CableTray ? a
                : b.Element is CableTray ? b
                : null;
            var fittingNode =
                a.Element is FamilyInstance ? a
                : b.Element is FamilyInstance ? b
                : null;
            if (
                curveNode == null
                || fittingNode == null
                || fittingNode.Element.Category.Id.IntegerValue
                    != (int)BuiltInCategory.OST_CableTrayFitting
                || curveNode.Errors.Count > 0
                || fittingNode.Errors.Count > 0
            )
                return false;
            var curve = (CableTray)curveNode.Element;
            var fitting = (FamilyInstance)fittingNode.Element;
            var curvePort = curveNode == a ? first : last;
            var port = fittingNode == a ? first : last;
            if (port.Shape != ConnectorProfileType.Rectangular || curvePort.Shape != port.Shape)
                return false;
            double tolerance = Math.Max(settings.ContactToleranceMm / 304.8, 1e-8);
            if (
                port.Origin.DistanceTo(curvePort.Origin) > tolerance
                || port.CoordinateSystem.BasisZ.DotProduct(curvePort.CoordinateSystem.BasisZ)
                    > -0.999999
            )
                return false;
            var location = curve.Location as LocationCurve;
            var line = location == null ? null : location.Curve as Line;
            if (
                line == null
                || Math.Min(
                    line.GetEndPoint(0).DistanceTo(curvePort.Origin),
                    line.GetEndPoint(1).DistanceTo(curvePort.Origin)
                ) > tolerance
            )
                return false;
            var key = ProfileKey(curve, fitting);
            var candidates = settings.TrayJointProfiles.Where(p => p.Key == key).ToList();
            if (candidates.Count == 0)
                return false;
            var geometry = GeometryHash(
                fitting,
                fittingNode.Parts.Select(p => p.Solid),
                fittingNode.Context.Transform
            );
            var exact = candidates.FirstOrDefault(p => p.GeometryHash == geometry);
            if (exact == null)
            {
                changed = true;
                proof =
                    "Геометрия детали отличается от подтверждённого профиля; исключение посадки не применено.";
                return false;
            }
            var reference = exact.Ports.FirstOrDefault(p => p.PortKey == PortKey(fitting, port));
            if (reference == null)
                return false;
            var alignment = Alignment(curvePort, port);
            if (
                Enumerable
                    .Range(0, 3)
                    .Any(i => Math.Abs(alignment[i] - reference.Alignment[i]) > 1e-6)
            )
                return false;
            if (
                line.Length * 304.8
                <= Math.Max(Math.Abs(reference.MinMm[2]), Math.Abs(reference.MaxMm[2]))
                    + settings.ContactToleranceMm
            )
                return false;
            var localCenter = new XYZ(
                (reference.MinMm[0] + reference.MaxMm[0]) / 609.6,
                (reference.MinMm[1] + reference.MaxMm[1]) / 609.6,
                (reference.MinMm[2] + reference.MaxMm[2]) / 609.6
            );
            var world = fittingNode.Context.Transform.Multiply(port.CoordinateSystem);
            var frame = Transform.Identity;
            frame.BasisX = world.BasisX;
            frame.BasisY = world.BasisY;
            frame.BasisZ = world.BasisZ;
            frame.Origin = world.OfPoint(localCenter);
            double pad = Math.Max(settings.ContactToleranceMm / 304.8, 1e-8);
            region = new SocketRegion(
                frame,
                (reference.MaxMm[0] - reference.MinMm[0]) / 609.6 + pad,
                (reference.MaxMm[1] - reference.MinMm[1]) / 609.6 + pad,
                (reference.MaxMm[2] - reference.MinMm[2]) / 609.6 + pad,
                false
            );
            proof =
                "Подтверждённый профиль посадки: "
                + exact.Family
                + " / "
                + exact.Type
                + "; "
                + exact.GeometryHash
                + "; "
                + exact.Evidence;
            return true;
        }
    }
}
