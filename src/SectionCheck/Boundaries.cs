using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;

namespace SectionCheck
{
    internal static class Boundaries
    {
        public static Scope Resolve(
            Document host,
            List<Context> contexts,
            string section,
            Settings settings,
            CheckReport report,
            FloorChoice floor
        )
        {
            if (settings.UseGridSectionBounds)
            {
                if (!floor.MaxZMm.HasValue)
                    throw new InvalidOperationException(
                        "Не определена верхняя отметка этажа «" + floor.Name + "»."
                    );
                return GridBounds.Resolve(
                    contexts,
                    section,
                    settings,
                    floor.MinZMm / 304.8,
                    floor.MaxZMm.Value / 304.8,
                    Identity.Model(host)
                );
            }
            var manual = settings
                .Scopes.Where(s =>
                    s.Model == Identity.Model(host)
                    && s.Section == section
                    && (
                        s.LevelKey == floor.Key
                        || String.IsNullOrEmpty(s.LevelKey) && floor.IsBasement
                    )
                )
                .ToList();
            if (manual.Count > 1)
                throw new InvalidOperationException("Несколько контуров секции в конфигурации.");
            if (manual.Count == 1)
            {
                var s = manual[0];
                if (s.PolygonMm == null || s.PolygonMm.Length < 3 || s.MaxZMm <= s.MinZMm)
                    throw new InvalidOperationException("Некорректный контур секции.");
                var height = FloorHeights.ClipManual(s.MinZMm, s.MaxZMm, floor);
                var pts = s
                    .PolygonMm.Select(p => new XYZ(p[0] / 304.8, p[1] / 304.8, height[0] / 304.8))
                    .ToList();
                return Make(
                    pts,
                    (height[1] - height[0]) / 304.8,
                    true,
                    "Подтверждённый контур из конфигурации; высота выбранного этажа"
                );
            }
            if (!floor.MaxZMm.HasValue)
                throw new InvalidOperationException(
                    "Не определена верхняя граница этажа «"
                        + floor.Name
                        + "». Задайте контур и верхнюю отметку этажа в конфигурации."
                );
            double z0 = floor.MinZMm / 304.8,
                z1 = floor.MaxZMm.Value / 304.8;
            var boxes = new List<Tuple<Context, BoundingBoxXYZ>>();
            foreach (var c in contexts)
            foreach (
                var e in new FilteredElementCollector(c.Doc)
                    .OfCategory(BuiltInCategory.OST_VolumeOfInterest)
                    .WhereElementIsNotElementType()
            )
            {
                if (
                    Regex.IsMatch(
                        e.Name,
                        @"(?:секция|section|секц\.)\s*№?\s*" + Regex.Escape(section) + @"(?!\d)",
                        RegexOptions.IgnoreCase
                    )
                )
                {
                    var b = e.get_BoundingBox(null);
                    if (b != null)
                        boxes.Add(Tuple.Create(c, b));
                }
            }
            if (boxes.Count == 1)
            {
                var c = boxes[0].Item1;
                var b = boxes[0].Item2;
                var t = c.Transform.Multiply(b.Transform);
                if (Math.Abs(t.BasisZ.DotProduct(XYZ.BasisZ)) < 0.999999)
                    throw new InvalidOperationException(
                        "Наклонная граница секции требует явного контура."
                    );
                var p = new[]
                {
                    new XYZ(b.Min.X, b.Min.Y, 0),
                    new XYZ(b.Max.X, b.Min.Y, 0),
                    new XYZ(b.Max.X, b.Max.Y, 0),
                    new XYZ(b.Min.X, b.Max.Y, 0),
                }
                    .Select(v => t.OfPoint(v))
                    .Select(v => new XYZ(v.X, v.Y, z0))
                    .ToList();
                return Make(p, z1 - z0, true, "Область секции + этаж «" + floor.Name + "»");
            }
            if (boxes.Count > 1)
                throw new InvalidOperationException(
                    "Найдено несколько областей секции. Требуется выбор контура."
                );
            var points = new List<XYZ>();
            int rooms = 0;
            foreach (var c in contexts)
            foreach (
                var e in new FilteredElementCollector(c.Doc)
                    .OfCategory(BuiltInCategory.OST_Rooms)
                    .WhereElementIsNotElementType()
            )
            {
                bool matches = settings.SectionParameters.Any(n =>
                {
                    var p = e.LookupParameter(n);
                    return p != null && (p.AsString() ?? p.AsValueString()) == section;
                });
                if (!matches)
                    continue;
                var b = e.get_BoundingBox(null);
                if (b == null)
                    continue;
                var corners = Geometry.Corners(b).Select(c.Transform.OfPoint).ToList();
                if (corners.Max(p => p.Z) <= z0 + 0.1 / 304.8 || corners.Min(p => p.Z) >= z1)
                    continue;
                points.AddRange(corners);
                rooms++;
            }
            if (points.Count == 0)
                throw new InvalidOperationException(
                    "Не найдены границы строительной секции "
                        + section
                        + ". Укажите контур в конфигурации; текущий вид и выделение не используются."
                );
            var min = new XYZ(points.Min(p => p.X), points.Min(p => p.Y), z0);
            var max = new XYZ(points.Max(p => p.X), points.Max(p => p.Y), z1);
            Coverage.Add(
                report,
                "scope_unconfirmed",
                "Этаж «" + floor.Name + "»: контур секции по помещениям требует подтверждения.",
                "Выберите только этот этаж, откройте «Границы секции» и подтвердите строительный контур.",
                "Предварительная огибающая "
                    + rooms
                    + " помещений не доказывает полноту строительного контура."
            );
            return Make(
                new List<XYZ>
                {
                    min,
                    new XYZ(max.X, min.Y, z0),
                    new XYZ(max.X, max.Y, z0),
                    new XYZ(min.X, max.Y, z0),
                },
                z1 - z0,
                false,
                "Предварительная огибающая " + rooms + " помещений этажа «" + floor.Name + "»"
            );
        }

        public static Scope Make(List<XYZ> pts, double height, bool confirmed, string source)
        {
            double area = 0;
            for (int i = 0; i < pts.Count; i++)
                area +=
                    pts[i].X * pts[(i + 1) % pts.Count].Y - pts[(i + 1) % pts.Count].X * pts[i].Y;
            if (area < 0)
                pts.Reverse();
            var loop = new CurveLoop();
            for (int i = 0; i < pts.Count; i++)
                loop.Append(Line.CreateBound(pts[i], pts[(i + 1) % pts.Count]));
            var solid = GeometryCreationUtilities.CreateExtrusionGeometry(
                new List<CurveLoop> { loop },
                XYZ.BasisZ,
                height
            );
            return new Scope
            {
                Solid = solid,
                Polygon = pts.ToList(),
                Confirmed = confirmed,
                Source = source,
                Min = new XYZ(pts.Min(p => p.X), pts.Min(p => p.Y), pts[0].Z),
                Max = new XYZ(pts.Max(p => p.X), pts.Max(p => p.Y), pts[0].Z + height),
            };
        }
    }
}
