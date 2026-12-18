using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using SectionCheck;

namespace HeatingReadOnlyAudit
{
    // Compiled with the changed Groups.cs and MissingLinks.cs; no transactions, writes, events or UI.
    public static class Probe
    {
        public static string Run(Document host, string reportPath)
        {
            var report = Json.Read<CheckReport>(File.ReadAllText(reportPath));
            var docs = new[] { host }
                .Concat(
                    new FilteredElementCollector(host)
                        .OfClass(typeof(RevitLinkInstance))
                        .Cast<RevitLinkInstance>()
                        .Select(l => l.GetLinkDocument())
                        .Where(d => d != null)
                )
                .Distinct()
                .ToArray();
            var items = report
                .Unverified.Where(i => i.Reason.StartsWith("Не определена система:"))
                .ToArray();
            var results = items
                .Select(issue =>
                {
                    var doc = docs.Single(d =>
                        Path.GetFileName(d.PathName) == Path.GetFileName(issue.A.File)
                    );
                    Element element = doc.GetElement(new ElementId(issue.A.Id));
                    bool inherited = false;
                    string group = Groups.Unknown;
                    var seen = new HashSet<int>();
                    while (element != null && seen.Add(element.Id.IntegerValue))
                    {
                        var parameter = element.get_Parameter(
                            BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM
                        );
                        var type =
                            parameter != null && parameter.StorageType == StorageType.ElementId
                                ? doc.GetElement(parameter.AsElementId()) as PipingSystemType
                                : null;
                        if (type != null)
                        {
                            group = Groups.Piping(type.SystemClassification.ToString());
                            break;
                        }
                        var family = element as FamilyInstance;
                        element = family == null ? null : family.SuperComponent;
                        inherited = true;
                    }
                    return new
                    {
                        Id = issue.A.Id,
                        Group = group,
                        Inherited = inherited,
                    };
                })
                .ToArray();
            var warnings = MissingLinks.Messages(report);
            return Json.Write(
                new
                {
                    Checked = results.Length,
                    Heating = results.Count(r => r.Group == Groups.Heating),
                    Inherited = results.Count(r => r.Inherited),
                    Unexpected = results.Where(r => r.Group != Groups.Heating).ToArray(),
                    Warnings = warnings,
                    FalseNestedWarning = warnings.Any(w => w.Contains("расчет_общий")),
                    HostModified = host.IsModified,
                }
            );
        }
    }
}
