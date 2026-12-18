using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Autodesk.Revit.DB;

public static class JointProbe
{
    static object New(Assembly a, string name)
    {
        return Activator.CreateInstance(a.GetType("SectionCheck." + name), true);
    }

    static void Set(object o, string n, object v)
    {
        o.GetType().GetField(n).SetValue(o, v);
    }

    static object Get(object o, string n)
    {
        return o.GetType().GetField(n).GetValue(o);
    }

    static IList List(Assembly a, string name)
    {
        return (IList)
            Activator.CreateInstance(
                typeof(List<>).MakeGenericType(a.GetType("SectionCheck." + name))
            );
    }

    public static object Pair(Document doc, int first, int second, Assembly a)
    {
        return Pair(doc, first, second, a, Transform.Identity);
    }

    public static object Pair(Document doc, int first, int second, Assembly a, Transform transform)
    {
        var context = New(a, "Context");
        Set(context, "Doc", doc);
        Set(context, "Path", "host");
        Set(context, "Transform", transform);
        var nodes = List(a, "Node");
        var all = new List<XYZ>();
        foreach (var id in new[] { first, second })
        {
            var e = doc.GetElement(new ElementId(id));
            var n = New(a, "Node");
            Set(n, "Element", e);
            Set(n, "Context", context);
            var info = New(a, "ElementInfo");
            Set(info, "Id", id);
            Set(info, "Key", e.UniqueId);
            Set(info, "UniqueId", e.UniqueId);
            Set(info, "Group", "Канализация");
            Set(info, "HasBody", true);
            Set(n, "Info", info);
            var solids =
                (List<Solid>)
                    a.GetType("SectionCheck.Geometry")
                        .GetMethod("Extract")
                        .Invoke(null, new object[] { e, transform });
            var points = new List<XYZ>();
            foreach (var s in solids)
            {
                var part = New(a, "Part");
                Set(part, "Solid", s);
                Set(part, "Kind", "Тело");
                ((IList)Get(n, "Parts")).Add(part);
                var box = s.GetBoundingBox();
                for (int i = 0; i < 8; i++)
                    points.Add(
                        box.Transform.OfPoint(
                            new XYZ(
                                (i & 1) == 0 ? box.Min.X : box.Max.X,
                                (i & 2) == 0 ? box.Min.Y : box.Max.Y,
                                (i & 4) == 0 ? box.Min.Z : box.Max.Z
                            )
                        )
                    );
            }
            Set(
                n,
                "Min",
                new XYZ(points.Min(p => p.X), points.Min(p => p.Y), points.Min(p => p.Z))
            );
            Set(
                n,
                "Max",
                new XYZ(points.Max(p => p.X), points.Max(p => p.Y), points.Max(p => p.Z))
            );
            all.AddRange(points);
            nodes.Add(n);
        }
        var min = new XYZ(all.Min(p => p.X) - 1, all.Min(p => p.Y) - 1, all.Min(p => p.Z) - 1);
        var max = new XYZ(all.Max(p => p.X) + 1, all.Max(p => p.Y) + 1, all.Max(p => p.Z) + 1);
        var p0 = new XYZ(min.X, min.Y, min.Z);
        var p1 = new XYZ(max.X, min.Y, min.Z);
        var p2 = new XYZ(max.X, max.Y, min.Z);
        var p3 = new XYZ(min.X, max.Y, min.Z);
        var loop = new CurveLoop();
        loop.Append(Line.CreateBound(p0, p1));
        loop.Append(Line.CreateBound(p1, p2));
        loop.Append(Line.CreateBound(p2, p3));
        loop.Append(Line.CreateBound(p3, p0));
        var scope = New(a, "Scope");
        Set(
            scope,
            "Solid",
            GeometryCreationUtilities.CreateExtrusionGeometry(
                new List<CurveLoop> { loop },
                XYZ.BasisZ,
                max.Z - min.Z
            )
        );
        Set(scope, "Min", min);
        Set(scope, "Max", max);
        var settings = New(a, "Settings");
        Set(settings, "EnabledPairs", new List<string> { "Канализация — Канализация" });
        var report = New(a, "CheckReport");
        Set(report, "Model", doc.ProjectInformation.UniqueId);
        Set(report, "Section", "fixture");
        a.GetType("SectionCheck.Collisions")
            .GetMethod("Check")
            .Invoke(null, new object[] { nodes, scope, settings, report, null });
        return new
        {
            A = first,
            B = second,
            Remaining = ((IList)Get(report, "Remaining")).Count,
            Unverified = ((IList)Get(report, "Unverified")).Count,
            Evidence = Get(report, "ConnectionEvidence"),
            Issues = Get(report, "Unverified"),
            Hits = Get(report, "Remaining"),
            Depths = nodes
                .Cast<object>()
                .Where(n => Get(n, "Element") is FamilyInstance)
                .Select(n => new
                {
                    Id = ((Element)Get(n, "Element")).Id.IntegerValue,
                    Depths = ((FamilyInstance)Get(n, "Element"))
                        .MEPModel.ConnectorManager.Connectors.Cast<Connector>()
                        .Where(p => p.Shape == ConnectorProfileType.Round)
                        .Select(p => new
                        {
                            Port = p.Id,
                            Depth = (double)
                                a.GetType("SectionCheck.RoundJointGeometry")
                                    .GetMethod(
                                        "EndDepth",
                                        BindingFlags.NonPublic | BindingFlags.Static
                                    )
                                    .Invoke(null, new object[] { n, p, settings }) * 304.8,
                        })
                        .ToArray(),
                })
                .ToArray(),
        };
    }

    public static string Run(Document doc, string dll, int[][] pairs, string path)
    {
        var a = Assembly.Load(File.ReadAllBytes(dll));
        var rows = pairs.Select(ids => Pair(doc, ids[0], ids[1], a)).ToArray();
        File.WriteAllText(
            path,
            new System.Web.Script.Serialization.JavaScriptSerializer
            {
                MaxJsonLength = int.MaxValue,
            }.Serialize(rows)
        );
        return "Probed " + rows.Length + " pairs";
    }
}
