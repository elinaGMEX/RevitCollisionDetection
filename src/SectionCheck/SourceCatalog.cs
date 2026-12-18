using System;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;

namespace SectionCheck
{
    internal static class SourceCatalog
    {
        public static string Key(Document document)
        {
            return Identity.Model(document)
                + "|"
                + (String.IsNullOrEmpty(document.PathName) ? document.Title : document.PathName);
        }

        static string Name(string path, string fallback)
        {
            if (!String.IsNullOrWhiteSpace(path))
                return Path.GetFileName(path);
            var name = fallback ?? "Неизвестная модель";
            int end = name.IndexOf(".rvt", StringComparison.OrdinalIgnoreCase);
            return end < 0 ? name : name.Substring(0, end + 4);
        }

        public static ModelSourceSnapshot Collect(Document document, Settings settings)
        {
            var report = new CheckReport();
            var contexts = Links.Collect(document, report, settings);
            var result = new ModelSourceSnapshot();
            foreach (var c in contexts)
            {
                var file = Name(c.Doc.PathName, c.Doc.Title);
                var key = Key(c.Doc);
                if (!result.Sources.Any(s => s.Key == key))
                    result.Sources.Add(
                        new ModelSource
                        {
                            Key = key,
                            File = file,
                            Loaded = true,
                            Included = true,
                            IsHost = c.Path == "host",
                            State = c.Path == "host" ? "Основная модель" : "Загружена",
                        }
                    );
            }
            foreach (var link in report.Links)
            {
                var file = Name(link.FilePath, link.Name);
                if (
                    result.Sources.Any(s =>
                        String.Equals(s.File, file, StringComparison.OrdinalIgnoreCase)
                    )
                )
                    continue;
                result.Sources.Add(
                    new ModelSource
                    {
                        Key = "link|" + link.Path,
                        File = file,
                        Loaded = link.Model != null,
                        Included = false,
                        State = link.Status,
                    }
                );
            }
            foreach (
                var type in new FilteredElementCollector(document)
                    .OfClass(typeof(RevitLinkType))
                    .Cast<RevitLinkType>()
            )
            {
                string file;
                try
                {
                    file = Name(
                        ModelPathUtils.ConvertModelPathToUserVisiblePath(
                            type.GetExternalFileReference().GetAbsolutePath()
                        ),
                        type.Name
                    );
                }
                catch
                {
                    file = Name(null, type.Name);
                }
                if (
                    result.Sources.Any(s =>
                        String.Equals(s.File, file, StringComparison.OrdinalIgnoreCase)
                    )
                )
                    continue;
                result.Sources.Add(
                    new ModelSource
                    {
                        Key = "type|" + type.UniqueId,
                        File = file,
                        Loaded = false,
                        Included = false,
                        State = "Нет доступного экземпляра связи",
                    }
                );
            }
            result.Signature = RequiredSources.Signature(
                result.Sources,
                SourceContext.For(contexts, settings)
            );
            return result;
        }
    }
}
