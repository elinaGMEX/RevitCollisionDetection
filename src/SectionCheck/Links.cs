using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace SectionCheck
{
    internal static class Links
    {
        public static List<Context> Collect(Document host, CheckReport report, Settings settings)
        {
            var list = new List<Context>();
            var materialized = new FilteredElementCollector(host)
                .OfClass(typeof(RevitLinkInstance))
                .Cast<RevitLinkInstance>()
                .Where(l =>
                {
                    var t = host.GetElement(l.GetTypeId()) as RevitLinkType;
                    return t != null && t.IsNestedLink && l.GetLinkDocument() != null;
                })
                .ToList();
            Action<Context> visit = null;
            visit = c =>
            {
                list.Add(c);
                foreach (
                    RevitLinkInstance link in new FilteredElementCollector(c.Doc).OfClass(
                        typeof(RevitLinkInstance)
                    )
                )
                {
                    string path = c.Path + "/" + link.UniqueId;
                    var type = c.Doc.GetElement(link.GetTypeId()) as RevitLinkType;
                    bool overlay = type != null && type.AttachmentType == AttachmentType.Overlay;
                    bool required = LinkPolicy.RequiredForHost(
                        c.Path != "host" || type != null && type.IsNestedLink,
                        overlay,
                        settings.IncludeNestedOverlayModels
                    );
                    var d = link.GetLinkDocument();
                    string file = null;
                    try
                    {
                        file = ModelPathUtils.ConvertModelPathToUserVisiblePath(
                            type.GetExternalFileReference().GetAbsolutePath()
                        );
                    }
                    catch (Exception fallbackError)
                    {
                        DiagnosticLog.Record("Links fallback", fallbackError);
                    }
                    var t = c.Transform.Multiply(link.GetTotalTransform());
                    if (
                        c.Path != "host"
                        && materialized.Any(m =>
                            SameSource(file, ExternalPath(host, m))
                            && SameTransform(t, m.GetTotalTransform())
                        )
                    )
                    {
                        report.CollectionNotes.Add(
                            "Вложенный экземпляр уже материализован Revit в основной модели: "
                                + path
                        );
                        continue;
                    }
                    report.Links.Add(
                        new LinkInfo
                        {
                            Model = d == null ? null : Identity.Model(d),
                            Path = path,
                            Name = link.Name,
                            FilePath = file,
                            ReferenceType = overlay ? "Overlay" : "Attachment",
                            RequiredForHost = required,
                            Status =
                                !required ? "Вложенное наложение: не передаётся в основную модель"
                                : d == null ? "Не загружена"
                                : "Загружена",
                            Transform = new[]
                            {
                                t.BasisX.X,
                                t.BasisX.Y,
                                t.BasisX.Z,
                                t.BasisY.X,
                                t.BasisY.Y,
                                t.BasisY.Z,
                                t.BasisZ.X,
                                t.BasisZ.Y,
                                t.BasisZ.Z,
                                t.Origin.X * 304.8,
                                t.Origin.Y * 304.8,
                                t.Origin.Z * 304.8,
                            },
                        }
                    );
                    if (!required)
                    {
                        report.CollectionNotes.Add(
                            "Вложенное наложение Overlay не входит в основную модель: " + link.Name
                        );
                        continue;
                    }
                    if (d == null)
                        continue;
                    if (c.Ancestors.Contains(d))
                    {
                        Coverage.Add(
                            report,
                            "link_cycle",
                            "Обнаружена циклическая вложенная связь: " + link.Name,
                            "Проверьте структуру вложений моделей.",
                            path
                        );
                        continue;
                    }
                    var ancestors = new List<Document>(c.Ancestors);
                    ancestors.Add(d);
                    visit(
                        new Context
                        {
                            Doc = d,
                            Transform = t,
                            Path = path,
                            Ancestors = ancestors,
                        }
                    );
                }
            };
            visit(
                new Context
                {
                    Doc = host,
                    Transform = Transform.Identity,
                    Path = "host",
                    Ancestors = new List<Document> { host },
                }
            );
            var available = list.Select(c => new ModelSource
                {
                    File = String.IsNullOrEmpty(c.Doc.PathName)
                        ? c.Doc.Title
                        : System.IO.Path.GetFileName(c.Doc.PathName),
                    Loaded = true,
                    Included = true,
                })
                .ToList();
            foreach (var link in report.Links.Where(l => l.Model == null && l.RequiredForHost))
            {
                var name = String.IsNullOrWhiteSpace(link.FilePath)
                    ? link.Name
                    : System.IO.Path.GetFileName(link.FilePath);
                var role = RequiredSources.Role(name);
                if (
                    role != null
                    && RequiredSources.HasRole(available, role, settings.SourceRoleFiles)
                )
                    continue;
                Coverage.Add(
                    report,
                    "link_missing",
                    "Связь не загружена: " + name,
                    "Загрузите модель этого раздела через «Управление связями» в Revit.",
                    link.FilePath + "; экземпляр " + link.Path
                );
            }
            return list;
        }

        static string ExternalPath(Document doc, RevitLinkInstance link)
        {
            try
            {
                var type = (RevitLinkType)doc.GetElement(link.GetTypeId());
                return ModelPathUtils.ConvertModelPathToUserVisiblePath(
                    type.GetExternalFileReference().GetAbsolutePath()
                );
            }
            catch (Exception fallbackError)
            {
                DiagnosticLog.Record("Links path", fallbackError);
                return null;
            }
        }

        static bool SameSource(string a, string b)
        {
            return !String.IsNullOrEmpty(a)
                && !String.IsNullOrEmpty(b)
                && String.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        static bool SameTransform(Transform a, Transform b)
        {
            return a.Origin.DistanceTo(b.Origin) < 1e-7
                && a.BasisX.DistanceTo(b.BasisX) < 1e-9
                && a.BasisY.DistanceTo(b.BasisY) < 1e-9
                && a.BasisZ.DistanceTo(b.BasisZ) < 1e-9;
        }
    }
}
