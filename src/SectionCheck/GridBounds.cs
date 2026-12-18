using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;

namespace SectionCheck
{
    public class GridBoundaryRule
    {
        public string Model,
            Section,
            SourceModel,
            InstancePath;
        public string[] BoundaryAxes;
    }

    internal static class GridBounds
    {
        class Axis
        {
            public string Name;
            public XYZ Point,
                Direction;
        }

        internal static string Clean(string name)
        {
            return String.Concat(
                (name ?? "").Where(c =>
                    !Char.IsWhiteSpace(c)
                    && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.Format
                )
            );
        }

        public static Scope Resolve(
            List<Context> contexts,
            string section,
            Settings settings,
            double z0,
            double z1,
            string model
        )
        {
            var rules = settings
                .GridBoundaryRules.Where(r =>
                    r.Section == section && (String.IsNullOrEmpty(r.Model) || r.Model == model)
                )
                .ToList();
            if (rules.Count > 1)
                throw new InvalidOperationException("Несколько правил осей для секции " + section);
            var rule = rules.FirstOrDefault();
            bool explicitAxes =
                rule != null && rule.BoundaryAxes != null && rule.BoundaryAxes.Length > 0;
            if (explicitAxes && rule.BoundaryAxes.Length < 3)
                throw new InvalidOperationException(
                    "В правиле границ нужно минимум три оси по обходу контура."
                );
            if (
                rule != null
                && !explicitAxes
                && String.IsNullOrEmpty(rule.SourceModel)
                && String.IsNullOrEmpty(rule.InstancePath)
            )
                throw new InvalidOperationException(
                    "Укажите модель-источник осей или граничные оси."
                );
            var requested = explicitAxes
                ? new HashSet<string>(
                    rule.BoundaryAxes.Select(Clean),
                    StringComparer.OrdinalIgnoreCase
                )
                : null;
            var axes = new Dictionary<string, Axis>(StringComparer.OrdinalIgnoreCase);
            foreach (
                var context in contexts.Where(c =>
                    rule == null
                    || (
                        String.IsNullOrEmpty(rule.SourceModel)
                        || Identity.Model(c.Doc) == rule.SourceModel
                    ) && (String.IsNullOrEmpty(rule.InstancePath) || c.Path == rule.InstancePath)
                )
            )
            foreach (Grid grid in new FilteredElementCollector(context.Doc).OfClass(typeof(Grid)))
            {
                var name = Clean(grid.Name);
                if (
                    requested != null
                        ? !requested.Contains(name)
                        : !String.Equals(
                            SectionAxisNames.Number(name, settings),
                            section,
                            StringComparison.OrdinalIgnoreCase
                        )
                )
                    continue;
                var line = grid.Curve as Line;
                if (line == null)
                    throw new InvalidOperationException(
                        "Ось «"
                            + grid.Name
                            + "» криволинейная; для неё требуется отдельный проверенный контур."
                    );
                var p = context.Transform.OfPoint(line.GetEndPoint(0));
                var d = context.Transform.OfVector(line.Direction).Normalize();
                if (Math.Abs(d.Z) > 1e-6)
                    throw new InvalidOperationException(
                        "Ось «" + grid.Name + "» наклонна к плоскости этажа."
                    );
                var axis = new Axis
                {
                    Name = name,
                    Point = new XYZ(p.X, p.Y, z0),
                    Direction = new XYZ(d.X, d.Y, 0).Normalize(),
                };
                Axis old;
                if (axes.TryGetValue(name, out old))
                {
                    if (
                        Math.Abs(old.Direction.DotProduct(axis.Direction)) < 0.999999
                        || (axis.Point - old.Point).CrossProduct(old.Direction).GetLength() * 304.8
                            > settings.GridAgreementToleranceMm
                    )
                        throw new InvalidOperationException(
                            "Ось «"
                                + name
                                + "» имеет разные положения в моделях. Согласуйте оси связанных файлов."
                        );
                }
                else
                    axes.Add(name, axis);
            }
            List<XYZ> polygon;
            string[] boundaryNames;
            if (explicitAxes)
            {
                if (rule.BoundaryAxes == null || rule.BoundaryAxes.Length < 3)
                    throw new InvalidOperationException(
                        "В правиле границ нужно минимум три оси по обходу контура."
                    );
                var ordered = rule
                    .BoundaryAxes.Select(n =>
                    {
                        Axis a;
                        if (!axes.TryGetValue(Clean(n), out a))
                            throw new InvalidOperationException(
                                "Не найдена граничная ось «" + n + "»"
                            );
                        return a;
                    })
                    .ToList();
                polygon = Enumerable
                    .Range(0, ordered.Count)
                    .Select(i => Intersection(ordered[i], ordered[(i + 1) % ordered.Count], z0))
                    .ToList();
                boundaryNames = ordered.Select(a => a.Name).ToArray();
            }
            else
            {
                var values = axes
                    .Values.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (values.Count < 4)
                    throw new InvalidOperationException(
                        "По названиям осей секции "
                            + section
                            + " найдено только "
                            + values.Count
                            + " осей. Нужен замкнутый контур минимум из четырёх прямых осей либо правило GridBoundaryRules."
                    );
                var first = values[0].Direction;
                var a = values
                    .Where(x => Math.Abs(x.Direction.DotProduct(first)) > 0.999999)
                    .ToList();
                var b = values.Except(a).ToList();
                if (
                    a.Count < 2
                    || b.Count < 2
                    || b.Any(x => Math.Abs(x.Direction.DotProduct(b[0].Direction)) < 0.999999)
                )
                    throw new InvalidOperationException(
                        "Оси секции "
                            + section
                            + " образуют сложный контур. Укажите их порядок обхода в GridBoundaryRules; огибающая помещений не применяется."
                    );
                var normalA = new XYZ(-first.Y, first.X, 0);
                var second = b[0].Direction;
                var normalB = new XYZ(-second.Y, second.X, 0);
                a = a.OrderBy(x => x.Point.DotProduct(normalA)).ToList();
                b = b.OrderBy(x => x.Point.DotProduct(normalB)).ToList();
                var a0 = a.First();
                var a1 = a.Last();
                var b0 = b.First();
                var b1 = b.Last();
                polygon = new List<XYZ>
                {
                    Intersection(a0, b0, z0),
                    Intersection(a1, b0, z0),
                    Intersection(a1, b1, z0),
                    Intersection(a0, b1, z0),
                };
                boundaryNames = new[] { a0.Name, b0.Name, a1.Name, b1.Name };
            }
            Validate(polygon);
            return Boundaries.Make(
                polygon,
                z1 - z0,
                true,
                "Контур по осям: " + String.Join(", ", boundaryNames)
            );
        }

        static XYZ Intersection(Axis a, Axis b, double z)
        {
            double cross = a.Direction.X * b.Direction.Y - a.Direction.Y * b.Direction.X;
            if (Math.Abs(cross) < 1e-6)
                throw new InvalidOperationException(
                    "Соседние граничные оси «" + a.Name + "» и «" + b.Name + "» параллельны."
                );
            var delta = b.Point - a.Point;
            double t = (delta.X * b.Direction.Y - delta.Y * b.Direction.X) / cross;
            return new XYZ(a.Point.X + t * a.Direction.X, a.Point.Y + t * a.Direction.Y, z);
        }

        static void Validate(List<XYZ> points)
        {
            for (int i = 0; i < points.Count; i++)
            {
                if (points[i].DistanceTo(points[(i + 1) % points.Count]) * 304.8 < 1)
                    throw new InvalidOperationException(
                        "Граничные оси не образуют ненулевой контур."
                    );
                for (int j = i + 2; j < points.Count; j++)
                {
                    if (i == 0 && j == points.Count - 1)
                        continue;
                    var a = points[i];
                    var b = points[(i + 1) % points.Count];
                    var c = points[j];
                    var d = points[(j + 1) % points.Count];
                    Func<XYZ, XYZ, XYZ, double> side = (p, q, r) =>
                        (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);
                    if (side(a, b, c) * side(a, b, d) < 0 && side(c, d, a) * side(c, d, b) < 0)
                        throw new InvalidOperationException(
                            "Порядок граничных осей создаёт самопересечение контура."
                        );
                }
            }
        }
    }
}
