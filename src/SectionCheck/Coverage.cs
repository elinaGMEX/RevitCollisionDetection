using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace SectionCheck
{
    public class CoverageIssue
    {
        public string Code,
            Description,
            Action,
            Details;
    }

    internal static class Coverage
    {
        public static void CheckSourceContexts(
            List<Context> contexts,
            Settings settings,
            CheckReport report
        )
        {
            CheckSources(
                contexts.Select(c => new ModelSource
                {
                    Key = SourceCatalog.Key(c.Doc),
                    IsHost = c.Path == "host",
                    File = String.IsNullOrEmpty(c.Doc.PathName)
                        ? c.Doc.Title
                        : System.IO.Path.GetFileName(c.Doc.PathName),
                    Loaded = true,
                    Included = true,
                }),
                settings,
                report
            );
        }

        public static void CheckSources(
            IEnumerable<ModelSource> sources,
            Settings settings,
            CheckReport report
        )
        {
            sources = sources.ToList();
            report.AvailableSourceRoles = RequiredSources
                .Roles.Where(role =>
                    RequiredSources.HasRole(sources, role, settings.SourceRoleFiles)
                )
                .ToList();
            ComparisonSelection.Record(sources, settings, report);
            foreach (var role in RequiredSources.MissingRoles(sources, settings.SourceRoleFiles))
                Add(
                    report,
                    "required_source_missing_" + role,
                    "Связь " + role + " не загружена или недоступна — не проверена.",
                    "Для полной проверки загрузите модель этого раздела и запустите проверку повторно.",
                    role
                );
        }

        public static void Add(
            CheckReport report,
            string code,
            string description,
            string action,
            string details
        )
        {
            if (report.CoverageIssues.Any(i => i.Code == code && i.Details == details))
                return;
            report.CoverageIssues.Add(
                new CoverageIssue
                {
                    Code = code,
                    Description = description,
                    Action = action,
                    Details = details,
                }
            );
            report.Limitations.Add(description);
        }

        public static void CheckGroups(
            List<Context> contexts,
            List<Node> scoped,
            Settings settings,
            CheckReport report
        )
        {
            if (settings.RequireSourceManifest && settings.ExpectedLinks.Length == 0)
                Add(
                    report,
                    "manifest_missing",
                    "Не подтверждён состав доступных исходных моделей.",
                    "Нажмите «Управление → Состав моделей» и подтвердите доступные исходные файлы.",
                    "ExpectedLinks пуст"
                );
            foreach (
                var expected in settings.ExpectedLinks.Where(x => !String.IsNullOrWhiteSpace(x))
            )
            {
                if (
                    !RequiredSources.ExpectedPresent(
                        contexts.Select(c => new ModelSource
                        {
                            File = String.IsNullOrEmpty(c.Doc.PathName)
                                ? c.Doc.Title
                                : System.IO.Path.GetFileName(c.Doc.PathName),
                            Loaded = true,
                            Included = true,
                        }),
                        expected,
                        settings.SourceRoleFiles
                    )
                )
                    Add(
                        report,
                        "expected_link_missing",
                        "Связь не загружена или отсутствует в составе проекта: " + expected,
                        "Загрузите обязательный исходный файл.",
                        expected
                    );
            }
            CheckSourceContexts(contexts, settings, report);
            var phaseSets = contexts
                .Select(c => String.Join("|", c.Doc.Phases.Cast<Phase>().Select(p => p.Name)))
                .Distinct()
                .ToList();
            if (phaseSets.Count > 1 && String.IsNullOrEmpty(settings.CheckPhaseName))
                Add(
                    report,
                    "phase_context",
                    "Стадии исходных моделей различаются; единая стадия проверки не задана.",
                    "Укажите согласованную CheckPhaseName и проверьте соответствие стадий файлов.",
                    String.Join("; ", phaseSets)
                );
            foreach (
                string group in settings
                    .RequiredGroups.Concat(ZoneVolumes.Names)
                    .Distinct()
                    .Where(SystemPairs.GroupsIn(settings).Contains)
            )
            {
                if (
                    ZoneVolumes.IsZone(group)
                    && !settings.ZoneFamilies.Any(r =>
                        r.Group == group
                        && (String.IsNullOrEmpty(r.HostModel) || r.HostModel == report.Model)
                        && (String.IsNullOrEmpty(r.HostFile) || r.HostFile == contexts[0].Doc.Title)
                    )
                )
                {
                    Add(
                        report,
                        "zone_not_configured_" + group,
                        "Не выбраны семейства объёмов: «" + group + "».",
                        "Нажмите «Управление → Пути эвакуации» и назначьте семейства реальных проверочных объёмов.",
                        "Проверка этого свободного габарита не выполнена."
                    );
                    continue;
                }
                if (
                    scoped.Any(n => n.Info.HasBody && n.Info.Group == group)
                    || ExistsInSources(
                        contexts,
                        group,
                        settings,
                        report.Model,
                        contexts[0].Doc.Title
                    )
                )
                    continue;
                if (ZoneVolumes.IsZone(group))
                {
                    Add(
                        report,
                        "zone_missing_" + group,
                        "Не найдены экземпляры выбранных свободных зон: «" + group + "».",
                        "Проверьте выбранные типы семейств и загрузку связанных моделей.",
                        "Проверка этих зон не выполнена."
                    );
                    continue;
                }
                string action =
                    group == Groups.Heating
                        ? "Подключите или загрузите модель отопления, которая должна входить в проверку."
                        : "Проверьте состав и загрузку исходных моделей этого раздела.";
                Add(
                    report,
                    "group_missing_" + group,
                    "В доступных источниках нет данных раздела «" + group + "».",
                    action,
                    "Во всём доступном наборе моделей не найдены реальные элементы этой группы; отсутствие элементов только в выбранной секции само по себе не считается ошибкой."
                );
            }
        }

        static bool ExistsInSources(
            List<Context> contexts,
            string group,
            Settings settings,
            string hostModel,
            string hostFile
        )
        {
            foreach (var c in contexts)
            {
                if (
                    ZoneVolumes.IsZone(group)
                    && new FilteredElementCollector(c.Doc)
                        .OfClass(typeof(FamilyInstance))
                        .Cast<FamilyInstance>()
                        .Any(e => ZoneVolumes.Group(e, settings, hostModel, hostFile) == group)
                )
                    return true;
                if (
                    group == Groups.Trays
                    && new FilteredElementCollector(c.Doc)
                        .OfCategory(BuiltInCategory.OST_CableTray)
                        .WhereElementIsNotElementType()
                        .Any()
                )
                    return true;
                if (
                    group == Groups.Ducts
                    && new FilteredElementCollector(c.Doc)
                        .OfCategory(BuiltInCategory.OST_DuctCurves)
                        .WhereElementIsNotElementType()
                        .Any()
                )
                    return true;
                if (group != Groups.Water && group != Groups.Sewer && group != Groups.Heating)
                    continue;
                var cache = new Dictionary<int, string>();
                foreach (
                    var e in new FilteredElementCollector(c.Doc)
                        .WherePasses(
                            new ElementMulticategoryFilter(
                                new List<BuiltInCategory>
                                {
                                    BuiltInCategory.OST_PipeCurves,
                                    BuiltInCategory.OST_FlexPipeCurves,
                                }
                            )
                        )
                        .WhereElementIsNotElementType()
                )
                {
                    var p = e.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM);
                    if (p == null || p.StorageType != StorageType.ElementId)
                        continue;
                    int id = p.AsElementId().IntegerValue;
                    string g;
                    if (!cache.TryGetValue(id, out g))
                    {
                        var type =
                            c.Doc.GetElement(p.AsElementId())
                            as Autodesk.Revit.DB.Plumbing.PipingSystemType;
                        g =
                            type == null
                                ? Groups.Unknown
                                : Groups.Piping(type.SystemClassification.ToString());
                        cache[id] = g;
                    }
                    if (g == group)
                        return true;
                }
            }
            return false;
        }
    }
}
