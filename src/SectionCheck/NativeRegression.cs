using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace SectionCheck
{
    public static partial class Engine
    {
        // Creates only transient geometry; no elements, transactions, parameters or views are changed.
        public static string GeometryRegressionTests(Document document)
        {
            int checks = 0;
            var failures = new List<string>();
            Action<bool, string> test = (ok, name) =>
            {
                checks++;
                if (!ok)
                    failures.Add(name);
            };
            test(
                Groups.Piping(MEPSystemClassification.SupplyHydronic.ToString()) == Groups.Heating,
                "Native Revit supply hydronic classification is heating"
            );
            test(
                Groups.Piping(MEPSystemClassification.ReturnHydronic.ToString()) == Groups.Heating,
                "Native Revit return hydronic classification is heating"
            );
            test(
                FloorHeights.Upper(-3050, 0, true, 300) == -300,
                "Basement upper limit follows slab underside -0.300 m"
            );
            var basement = Boundaries.Make(
                new List<XYZ>
                {
                    new XYZ(-1, -1, -3050 / 304.8),
                    new XYZ(1, -1, -3050 / 304.8),
                    new XYZ(1, 1, -3050 / 304.8),
                    new XYZ(-1, 1, -3050 / 304.8),
                },
                2750 / 304.8,
                true,
                "Basement slab underside fixture"
            );
            test(
                Geometry
                    .Intersect(
                        Geometry.Cylinder(
                            new XYZ(0, 0, -200 / 304.8),
                            XYZ.BasisZ,
                            10 / 304.8,
                            50 / 304.8
                        ),
                        basement.Solid
                    )
                    .Volume <= 1e-12,
                "Native Solid above -0.300 m is outside basement calculation"
            );
            test(
                Geometry
                    .Intersect(
                        Geometry.Cylinder(
                            new XYZ(0, 0, -500 / 304.8),
                            XYZ.BasisZ,
                            10 / 304.8,
                            50 / 304.8
                        ),
                        basement.Solid
                    )
                    .Volume > 1e-12,
                "Native Solid below -0.300 m stays in basement calculation"
            );
            var context = new Context
            {
                Doc = document,
                Path = "native-regression",
                Transform = Transform.Identity,
            };
            var settings = new Settings { MinimumClearanceMm = 10 };
            var scope = Boundaries.Make(
                new List<XYZ>
                {
                    new XYZ(-2, -2, -1),
                    new XYZ(2, -2, -1),
                    new XYZ(2, 2, -1),
                    new XYZ(-2, 2, -1),
                },
                3,
                true,
                "Transient native geometry fixture"
            );
            Func<string, string, Solid, Node> node = (key, group, solid) =>
            {
                var points = Geometry.Corners(solid.GetBoundingBox()).ToArray();
                return new Node
                {
                    Context = context,
                    Info = new ElementInfo
                    {
                        Key = key,
                        Group = group,
                        HasBody = true,
                    },
                    Min = new XYZ(points.Min(p => p.X), points.Min(p => p.Y), points.Min(p => p.Z)),
                    Max = new XYZ(points.Max(p => p.X), points.Max(p => p.Y), points.Max(p => p.Z)),
                    Parts = new List<Part>
                    {
                        new Part { Solid = solid, Kind = "Тело" },
                    },
                };
            };
            var first = node(
                "fixture-a",
                Groups.Water,
                Geometry.Cylinder(XYZ.Zero, XYZ.BasisZ, 50 / 304.8, 100 / 304.8)
            );
            var near = node(
                "fixture-b",
                Groups.Sewer,
                Geometry.Cylinder(new XYZ(105 / 304.8, 0, 0), XYZ.BasisZ, 50 / 304.8, 100 / 304.8)
            );
            bool verified;
            var gap = Clearance.Check(
                first,
                near,
                scope,
                settings,
                new LocalConnections(settings),
                out verified
            );
            test(
                verified
                    && gap != null
                    && gap.Kind == "Недостаточный зазор"
                    && gap.ClearanceUpperMm.Value < 10,
                "Native real-surface witness proves insufficient gap"
            );
            var far = node(
                "fixture-far",
                Groups.Sewer,
                Geometry.Cylinder(new XYZ(120 / 304.8, 0, 0), XYZ.BasisZ, 50 / 304.8, 100 / 304.8)
            );
            gap = Clearance.Check(
                first,
                far,
                scope,
                settings,
                new LocalConnections(settings),
                out verified
            );
            test(verified && gap == null, "Certified bounds prove sufficient gap");
            var diagonal = node(
                "fixture-diagonal",
                Groups.Sewer,
                Geometry.Cylinder(
                    new XYZ(75 / 304.8, 75 / 304.8, 0),
                    XYZ.BasisZ,
                    50 / 304.8,
                    100 / 304.8
                )
            );
            settings.MinimumClearanceMm = 5;
            gap = Clearance.Check(
                first,
                diagonal,
                scope,
                settings,
                new LocalConnections(settings),
                out verified
            );
            test(!verified && gap == null, "Inconclusive surface sampling never proves a pass");
            settings.MinimumClearanceMm = 0;
            var overlap = node(
                "fixture-overlap",
                Groups.Sewer,
                Geometry.Cylinder(new XYZ(80 / 304.8, 0, 0), XYZ.BasisZ, 50 / 304.8, 100 / 304.8)
            );
            Func<Node, CheckReport> check = other =>
            {
                var report = new CheckReport
                {
                    Model = "transient",
                    Section = "test",
                    ScopeConfirmed = true,
                };
                Collisions.Check(new List<Node> { first, other }, scope, settings, report, null);
                return report;
            };
            var body = check(overlap);
            test(
                body.Remaining.Count == 1 && body.Remaining[0].Kind == "Физическое пересечение",
                "Physical collision uses actual Solid"
            );
            settings.Exclusions.Add(
                new Exclusion
                {
                    Model = "transient",
                    Section = "test",
                    A = first.Info.Key,
                    B = overlap.Info.Key,
                    SourceContext = "previous-Revit-session",
                    Reason = "confirmed",
                }
            );
            var excluded = check(overlap);
            test(
                excluded.Remaining.Count == 0
                    && excluded.Unverified.Count == 0
                    && excluded.Excluded == 1,
                "Excluded stable pair is skipped by geometry after session context changes"
            );
            settings.Exclusions.Clear();
            overlap.Info.Group = Groups.Water;
            var same = check(overlap);
            test(
                same.Remaining.Count == 1,
                "Same system without physical connections is still checked"
            );
            overlap.Info.Group = Groups.Sewer;
            overlap.Parts[0].Kind = "Изоляция";
            var insulation = check(overlap);
            test(
                insulation.Remaining.Count == 1
                    && insulation.Remaining[0].Kind == "Пересечение изоляции",
                "Modeled insulation receives separate collision type"
            );
            overlap.Info.Group = Groups.Evacuation;
            overlap.Parts[0].Kind = "Тело";
            var zone = check(overlap);
            test(
                zone.Remaining.Count == 1
                    && zone.Remaining[0].Kind == "Нарушение свободного габарита",
                "Free volume collision receives separate type"
            );
            var rule = new ZoneFamilyRule
            {
                HostModel = "other-project",
                Group = Groups.Evacuation,
            };
            test(
                !ZoneVolumes.Matches(rule, Identity.Model(document), document.Title, document),
                "Other project's zone rule cannot match"
            );
            rule.HostModel = null;
            rule.SourceFile = "different-source";
            test(
                !ZoneVolumes.Matches(rule, Identity.Model(document), document.Title, document),
                "Different source cannot inherit a zone rule"
            );
            RecheckRegression(test);
            return Json.Write(
                new
                {
                    Checks = checks,
                    Passed = checks - failures.Count,
                    Failures = failures,
                    Geometry = "Transient Solids only; project elements unchanged",
                }
            );
        }

        static void RecheckRegression(Action<bool, string> test)
        {
            var settings = new Settings();
            var group = SystemPairs.Group(Groups.Water, Groups.Sewer);
            var a = new Node
            {
                Info = new ElementInfo { Key = "a", HasBody = true },
                Min = XYZ.Zero,
                Max = new XYZ(1, 1, 1),
            };
            var b = new Node
            {
                Info = new ElementInfo { Key = "b", HasBody = true },
                Min = new XYZ(3, 0, 0),
                Max = new XYZ(4, 1, 1),
            };
            var nodes = new List<Node> { a, b };
            var issue = new Issue
            {
                Key = Identity.Pair("a", "b"),
                A = a.Info,
                B = b.Info,
                Group = group,
            };
            Func<CheckReport> report = () =>
                new CheckReport
                {
                    Model = "fixture",
                    Section = "1",
                    CheckMode = "same-build",
                    SourceContext = "same-sources",
                    CheckedPairs = new[] { group },
                    ScopeConfirmed = true,
                    ScopeMinMm = new[] { 0d, 0d, 0d },
                    ScopeMaxMm = new[] { 5000d, 5000d, 5000d },
                    ScopePolygonMm = new[]
                    {
                        new[] { 0d, 0d },
                        new[] { 5000d, 0d },
                        new[] { 5000d, 5000d },
                        new[] { 0d, 5000d },
                    },
                };
            var previous = report();
            previous.Remaining.Add(issue);
            var current = report();
            current.Limitations.Add("Unrelated OV1 source unavailable");
            var verified = new HashSet<string>();
            Recheck.Apply(previous, current, nodes, settings, verified);
            test(
                current.Resolved.Count == 1,
                "Unrelated missing link does not block a proven separated pair"
            );
            var next = report();
            Recheck.Apply(current, next, nodes, settings, verified);
            test(next.Resolved.Count == 1, "Resolved count persists across consecutive checks");
            next = report();
            next.Remaining.Add(issue);
            Recheck.Apply(current, next, nodes, settings, verified);
            test(
                next.Resolved.Count == 0 && next.Remaining.Count == 1,
                "Recurring collision leaves resolved count"
            );
            next = report();
            next.Unverified.Add(issue);
            Recheck.Apply(previous, next, nodes, settings, verified);
            test(
                next.Resolved.Count == 0 && next.RecheckPending.Count == 1,
                "Unverified pair retains its collision history"
            );
            current = report();
            Recheck.Apply(next, current, nodes, settings, verified);
            test(
                current.Resolved.Count == 1,
                "Pair can resolve after an intermediate unverified check"
            );
            next = report();
            next.Cancelled = true;
            Recheck.Apply(previous, next, nodes, settings, verified);
            test(next.Resolved.Count == 0, "Cancelled check never proves resolution");
            next = report();
            next.ScopeMaxMm[0] += 1;
            Recheck.Apply(previous, next, nodes, settings, verified);
            test(next.Resolved.Count == 0, "Changed scope never proves resolution");
            next = report();
            Recheck.Apply(previous, next, new List<Node> { a }, settings, verified);
            test(next.Resolved.Count == 0, "Missing element is not assumed resolved");
            b.Errors.Add("incomplete solid");
            next = report();
            Recheck.Apply(previous, next, nodes, settings, verified);
            test(next.Resolved.Count == 0, "Incomplete geometry cannot prove resolution");
            b.Errors.Clear();
            b.Info.HasBody = false;
            next = report();
            Recheck.Apply(previous, next, nodes, settings, verified);
            test(next.Resolved.Count == 0, "Missing body cannot prove resolution");
            b.Info.HasBody = true;
            next = report();
            next.StandardPairs.Add(issue.Key);
            Recheck.Apply(previous, next, nodes, settings, verified);
            test(
                next.Resolved.Count == 0 && next.Unverified.Count == 0,
                "Standard assembly is absent from results"
            );
            settings.Exclusions.Add(
                new Exclusion
                {
                    Model = "fixture",
                    SourceContext = "same-sources",
                    Section = "1",
                    A = "a",
                    B = "b",
                }
            );
            next = report();
            Recheck.Apply(previous, next, nodes, settings, verified);
            test(next.Resolved.Count == 0, "Excluded pair never increments resolved");
            settings.Exclusions.Clear();
            b.Min = XYZ.Zero;
            b.Max = new XYZ(1, 1, 1);
            next = report();
            Recheck.Apply(previous, next, nodes, settings, verified);
            test(
                next.Resolved.Count == 0,
                "Overlapping bounds need an actual verified pair result"
            );
            verified.Add(issue.Key);
            next = report();
            Recheck.Apply(previous, next, nodes, settings, verified);
            test(next.Resolved.Count == 1, "Verified clear solids resolve overlapping bounds");
            next = report();
            next.CheckedPairs = new string[0];
            Recheck.Apply(previous, next, nodes, settings, verified);
            test(next.Resolved.Count == 0, "Deselected systems cannot be treated as resolved");
            next = report();
            next.SourceContext = "changed-sources";
            Recheck.Apply(previous, next, nodes, settings, verified);
            test(next.Resolved.Count == 0, "Changed sources cannot be treated as resolved");
        }
    }
}
