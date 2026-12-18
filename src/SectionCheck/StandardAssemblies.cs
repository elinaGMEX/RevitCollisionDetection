using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;

namespace SectionCheck
{
    internal static class StandardAssemblies
    {
        public static bool IsCollar(Element e, Settings settings)
        {
            var family = e as FamilyInstance;
            return family != null
                && Regex.IsMatch(
                    family.Name + " " + family.Symbol.FamilyName,
                    settings.FireCollarNamePattern,
                    RegexOptions.IgnoreCase
                );
        }

        public static bool IsExpectedPair(Node a, Node b)
        {
            return a.MountedOn.Contains(b.Info.Key) || b.MountedOn.Contains(a.Info.Key);
        }

        public static void Prepare(List<Node> nodes, Settings settings)
        {
            var pipes = nodes.Where(n => n.Element is Pipe).ToList();
            foreach (var collar in nodes.Where(n => IsCollar(n.Element, settings)))
            {
                var candidates = pipes
                    .Where(p =>
                        p.Context.Doc == collar.Context.Doc && p.Context.Path == collar.Context.Path
                    )
                    .ToList();
                var family = (FamilyInstance)collar.Element;
                Action<Element> add = host =>
                {
                    if (host == null)
                        return;
                    foreach (var p in candidates.Where(p => p.Element.Id == host.Id))
                        collar.MountedOn.Add(p.Info.Key);
                };
                // A hosting wall/floor is not a host pipe and is never used to suppress a pair.
                add(family.Host);
                foreach (
                    var rule in settings.StandardMountings.Where(r =>
                        r.Model == collar.Info.Model
                        && r.Accessory == collar.Info.Key
                        && !String.IsNullOrWhiteSpace(r.Evidence)
                    )
                )
                {
                    if (candidates.Any(p => p.Info.Key == rule.Pipe))
                        collar.MountedOn.Add(rule.Pipe);
                }
                foreach (var name in settings.HostPipeParameters)
                {
                    var param = family.LookupParameter(name);
                    if (param == null)
                        continue;
                    if (param.StorageType == StorageType.ElementId)
                        add(collar.Context.Doc.GetElement(param.AsElementId()));
                    else if (param.StorageType == StorageType.String)
                    {
                        var value = param.AsString();
                        foreach (
                            var pipe in candidates.Where(p =>
                                p.Element.UniqueId == value
                                || p.Element.Id.IntegerValue.ToString() == value
                            )
                        )
                            collar.MountedOn.Add(pipe.Info.Key);
                    }
                }
                try
                {
                    var ports = Geometry
                        .Connectors(family)
                        .Where(c => c.Domain == Domain.DomainPiping)
                        .ToList();
                    foreach (var port in ports)
                    {
                        if (!port.IsConnected)
                            continue;
                        foreach (Connector peer in port.AllRefs)
                        {
                            if (
                                peer.Owner is Pipe
                                && peer.ConnectorType != ConnectorType.Logical
                                && port.IsConnectedTo(peer)
                            )
                                add(peer.Owner);
                        }
                    }
                    // Some collars have two unconnected insertion ports on one continuous pipe.
                    // Match both finite ports, profile diameter and axis; require exactly one pipe.
                    if (collar.MountedOn.Count == 0)
                    {
                        var matches = candidates
                            .Where(p =>
                                FitsPorts((Pipe)p.Element, ports, settings.MountingAxisToleranceMm)
                            )
                            .ToList();
                        if (matches.Count == 1)
                            collar.MountedOn.Add(matches[0].Info.Key);
                    }
                }
                catch (Exception ex)
                {
                    collar.Errors.Add(
                        "Не удалось проверить привязку противопожарной муфты: " + ex.Message
                    );
                }
                if (collar.Info.Group == Groups.Unknown && collar.MountedOn.Count > 0)
                {
                    var hosts = candidates
                        .Where(p => collar.MountedOn.Contains(p.Info.Key))
                        .ToList();
                    if (
                        hosts.All(p => p.Info.Group == hosts[0].Info.Group)
                        && hosts[0].Info.Group != Groups.Unknown
                    )
                    {
                        collar.Info.Group = hosts[0].Info.Group;
                        collar.Info.System = String.Join(
                            "; ",
                            hosts.Select(p => p.Info.System).Distinct()
                        );
                        collar.Errors.RemoveAll(s => s.StartsWith("Не определена система:"));
                    }
                }
            }
        }

        static bool FitsPorts(Pipe pipe, List<Connector> ports, double toleranceMm)
        {
            var location = pipe.Location as LocationCurve;
            var line = location == null ? null : location.Curve as Line;
            if (line == null)
                return false;
            var diameter = pipe.get_Parameter(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER);
            if (diameter == null)
                return false;
            double tol = toleranceMm / 304.8;
            var round = ports
                .Where(c =>
                    c.Shape == ConnectorProfileType.Round
                    && Math.Abs(c.Radius * 2 - diameter.AsDouble()) <= tol
                    && Math.Abs(c.CoordinateSystem.BasisZ.Normalize().DotProduct(line.Direction))
                        >= 0.999999
                )
                .ToList();
            for (int i = 0; i < round.Count; i++)
            for (int j = i + 1; j < round.Count; j++)
            {
                if (
                    round[i].Origin.DistanceTo(round[j].Origin)
                    <= pipe.Document.Application.ShortCurveTolerance
                )
                    continue;
                var a = line.Project(round[i].Origin);
                var b = line.Project(round[j].Origin);
                if (
                    a != null
                    && b != null
                    && a.Distance <= tol
                    && b.Distance <= tol
                    && a.Parameter >= line.GetEndParameter(0)
                    && a.Parameter <= line.GetEndParameter(1)
                    && b.Parameter >= line.GetEndParameter(0)
                    && b.Parameter <= line.GetEndParameter(1)
                )
                    return true;
            }
            return false;
        }
    }
}
