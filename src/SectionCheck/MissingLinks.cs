using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SectionCheck
{
    internal static class MissingLinks
    {
        static string FileName(LinkInfo link)
        {
            if (!String.IsNullOrWhiteSpace(link.FilePath))
                return Path.GetFileName(link.FilePath);
            var match = Regex.Match(link.Name ?? "", @".+?\.rvt", RegexOptions.IgnoreCase);
            return match.Success ? match.Value : link.Name ?? "Неизвестная связь";
        }

        static string Prefix(LinkInfo link)
        {
            return RequiredSources.Role(FileName(link))
                ?? Regex
                    .Match(FileName(link), @"^[А-ЯЁA-Z]+\d*", RegexOptions.IgnoreCase)
                    .Value.ToUpperInvariant();
        }

        static string Meaning(string prefix)
        {
            if (prefix.StartsWith("ОВ"))
                return "отопление и вентиляция";
            if (prefix == "ВК")
                return "водоснабжение и канализация";
            if (prefix == "АР")
                return "архитектурные решения";
            if (prefix == "КЖ")
                return "железобетонные конструкции";
            if (prefix == "КМ")
                return "металлические конструкции";
            if (prefix == "ЭО" || prefix == "ЭОМ")
                return "электрооборудование";
            return null;
        }

        static bool Matches(string group, string prefix)
        {
            return group == Groups.Heating || group == Groups.Ducts ? prefix.StartsWith("ОВ")
                : group == Groups.Water || group == Groups.Sewer ? prefix == "ВК"
                : group == Groups.Trays && (prefix == "ЭО" || prefix == "ЭОМ");
        }

        static string Key(string file)
        {
            var role = RequiredSources.Role(file);
            return role == null ? "file|" + file : "role|" + role;
        }

        public static string[] Messages(CheckReport report)
        {
            var availableRoles = new HashSet<string>(
                report.AvailableSourceRoles.Concat(
                    report.Links.Where(l => l.Model != null && l.RequiredForHost).Select(Prefix)
                )
            );
            var absent = report
                .Links.Where(l => l.Model == null && !availableRoles.Contains(Prefix(l)))
                .ToList();
            var needed = absent.Where(l => l.RequiredForHost).ToList();
            var fallback = new List<string>();
            var missing = report
                .CoverageIssues.Where(i =>
                    i.Code != null
                    && i.Code.StartsWith("required_source_missing_", StringComparison.Ordinal)
                )
                .ToList();
            var roles = missing
                .Select(i => i.Code.Substring("required_source_missing_".Length))
                .Distinct()
                .ToArray();
            foreach (
                var group in report
                    .CoverageIssues.Where(i =>
                        i.Code != null
                        && i.Code.StartsWith("group_missing_", StringComparison.Ordinal)
                    )
                    .Select(i => i.Code.Substring(14))
                    .Distinct()
            )
                if (!roles.Any(r => Matches(group, r)))
                    fallback.Add(
                        "В доступных моделях не найдены распознанные элементы раздела «"
                            + group
                            + "». Проверьте состав моделей и классификацию элементов."
                    );
            var files = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var descriptions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Action<string> addFile = file =>
            {
                if (String.IsNullOrWhiteSpace(file))
                    return;
                var key = Key(file);
                List<string> names;
                if (!files.TryGetValue(key, out names))
                {
                    names = new List<string>();
                    files[key] = names;
                }
                if (!names.Contains(file, StringComparer.OrdinalIgnoreCase))
                    names.Add(file);
            };
            foreach (var link in needed)
                addFile(FileName(link));
            foreach (
                var issue in report.CoverageIssues.Where(i => i.Code == "expected_link_missing")
            )
            {
                if (availableRoles.Contains(RequiredSources.Role(issue.Details)))
                    continue;
                if (!String.IsNullOrWhiteSpace(issue.Details))
                    addFile(issue.Details);
                else if (!String.IsNullOrWhiteSpace(issue.Description))
                    descriptions["message|" + issue.Description] = issue.Description;
            }
            foreach (var issue in missing)
            {
                var role = issue.Code.Substring("required_source_missing_".Length);
                descriptions["role|" + role] = issue.Description;
            }
            foreach (var pair in files)
            {
                string message;
                if (!descriptions.TryGetValue(pair.Key, out message))
                    message = pair.Key.StartsWith("role|", StringComparison.Ordinal)
                        ? "Связь " + pair.Key.Substring(5) + " не загружена — не проверена."
                        : "Связь не загружена — не проверена.";
                descriptions[pair.Key] =
                    message
                    + " "
                    + (pair.Value.Count == 1 ? "Файл: " : "Файлы: ")
                    + String.Join(
                        ", ",
                        pair.Value.OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                    );
            }
            foreach (
                var issue in report.CoverageIssues.Where(i =>
                    i.Code != null && i.Code.StartsWith("comparison_", StringComparison.Ordinal)
                )
            )
                descriptions[issue.Code] = issue.Description;
            return descriptions
                .OrderBy(p => p.Key.StartsWith("role|", StringComparison.Ordinal) ? 0 : 1)
                .ThenBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
                .Select(p => p.Value)
                .Concat(fallback)
                .Concat(
                    report
                        .CoverageIssues.Where(i => i.Code == "manifest_missing")
                        .Select(i => i.Description)
                )
                .Where(s => !String.IsNullOrWhiteSpace(s))
                .Distinct()
                .ToArray();
        }
    }
}
