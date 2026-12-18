using System;
using System.Collections.Generic;
using System.Linq;

namespace SectionCheck
{
    public sealed class PresentedCollision
    {
        public Issue Issue;
        public string Result;
        public bool HasUnverified;
    }

    public static class CollisionPresentation
    {
        public static int[] Categories(string specialist)
        {
            if (specialist == "Все")
                return Enumerable.Range(0, IssueCategories.Names.Length).ToArray();
            var indices = new HashSet<int>(new[] { 8, 9 });
            foreach (var pair in SystemPairs.All)
            {
                var groups = pair.Split(new[] { " — " }, StringSplitOptions.None);
                var issue = new Issue
                {
                    A = new ElementInfo { Group = groups[0] },
                    B = new ElementInfo { Group = groups[1] },
                };
                if (Specialists.Includes(issue, specialist))
                    indices.Add(IssueCategories.Index(issue));
            }
            return indices.OrderBy(i => i).ToArray();
        }

        public static string PairKey(Issue issue)
        {
            return issue.A != null && issue.B != null
                ? Identity.Pair(issue.A.Key, issue.B.Key)
                : issue.Key ?? (issue.A == null ? "diagnostic|" + Json.Write(issue) : issue.A.Key);
        }

        public static List<PresentedCollision> Rows(CheckReport report, string specialist)
        {
            if (report == null)
                return new List<PresentedCollision>();
            var numbers =
                report.CollisionNumbers == null
                    ? new Dictionary<string, int>()
                    : new Dictionary<string, int>(report.CollisionNumbers);
            int next = numbers.Count == 0 ? 1 : numbers.Values.Max() + 1;
            foreach (
                var key in report
                    .Remaining.Concat(report.Unverified)
                    .Concat(report.Touches)
                    .Concat(report.Resolved)
                    .Select(PairKey)
                    .Distinct()
            )
                if (!numbers.ContainsKey(key))
                    numbers.Add(key, next++);
            return report
                .Remaining.Select(i => new PresentedCollision { Issue = i, Result = "Коллизия" })
                .Concat(
                    report.Unverified.Select(i => new PresentedCollision
                    {
                        Issue = i,
                        Result = "Не проверено",
                        HasUnverified = true,
                    })
                )
                .Concat(
                    report.Touches.Select(i => new PresentedCollision
                    {
                        Issue = i,
                        Result = "Касание",
                    })
                )
                .Concat(
                    report
                        .Resolved.Where(i =>
                            !report
                                .Remaining.Concat(report.Unverified)
                                .Any(a => PairKey(a) == PairKey(i))
                        )
                        .Select(i => new PresentedCollision
                        {
                            Issue = i,
                            Result = "Устранено проверкой",
                        })
                )
                .Where(r => Specialists.Includes(r.Issue, specialist))
                .GroupBy(r => PairKey(r.Issue))
                .Select(group =>
                {
                    var rows = group.ToList();
                    var issue = Json.Read<Issue>(Json.Write(rows[0].Issue));
                    issue.Number = numbers[group.Key];
                    issue.Kind = String.Join(
                        "; ",
                        rows.Select(r => r.Issue.Kind)
                            .Where(s => !String.IsNullOrWhiteSpace(s))
                            .Distinct()
                    );
                    issue.Reason = String.Join(
                        "; ",
                        rows.Select(r => r.Issue.Reason)
                            .Where(s => !String.IsNullOrWhiteSpace(s))
                            .Distinct()
                    );
                    issue.TechnicalReason = String.Join(
                        "; ",
                        rows.Select(r => r.Issue.TechnicalReason)
                            .Where(s => !String.IsNullOrWhiteSpace(s))
                            .Distinct()
                    );
                    issue.Sections = rows.SelectMany(r => r.Issue.Sections ?? new string[0])
                        .Distinct()
                        .ToArray();
                    issue.Floors = rows.SelectMany(r => r.Issue.Floors ?? new string[0])
                        .Distinct()
                        .ToArray();
                    bool unknown = rows.Any(r => r.HasUnverified);
                    if (unknown && rows.Any(r => r.Result == "Коллизия"))
                        issue.Reason =
                            "Пересечение подтверждено, но часть условий этой пары не проверена. "
                            + issue.Reason;
                    return new PresentedCollision
                    {
                        Issue = issue,
                        HasUnverified = unknown,
                        Result =
                            rows.Any(r => r.Result == "Коллизия") ? "Коллизия"
                            : unknown ? "Не проверено"
                            : rows[0].Result,
                    };
                })
                .ToList();
        }

        public static string CategoryName(int index, string specialist)
        {
            if (index == 8)
                return specialist == "Все"
                    ? "Пути эвакуации"
                    : "Пути эвакуации — системы " + specialist;
            if (index != 4 && index != 5 || specialist == "Все")
                return IssueCategories.Names[index];
            string group = index == 4 ? "Водопровод" : "Отопление";
            return specialist == "ЭО" ? group + " — лотки ЭО"
                : specialist == "ВК" && index == 5 ? "Отопление — водопровод и канализация"
                : specialist == "ОВ" && index == 4 ? "Водопровод — отопление и воздуховоды"
                : IssueCategories.Names[index];
        }

        public static readonly string[] Assignees = { "", "ВК", "ОВ", "ЭО" };

        public static string DefaultAssignee(Issue issue)
        {
            var groups = new[]
            {
                issue.A == null ? null : issue.A.Group,
                issue.B == null ? null : issue.B.Group,
            };
            if (groups.Contains(Groups.Water) && groups.Contains(Groups.Heating))
                return "";
            if (groups.Contains(Groups.Water))
                return "ВК";
            if (groups.Contains(Groups.Heating))
                return "ОВ";
            if (groups.Contains(Groups.Sewer) && groups.Contains(Groups.Ducts))
                return "ОВ";
            if (groups.Contains(Groups.Sewer) && groups.Contains(Groups.Trays))
                return "ЭО";
            var disciplines = groups
                .Where(g => g != null && !ZoneVolumes.IsZone(g))
                .Select(g =>
                    g == Groups.Sewer ? "ВК"
                    : g == Groups.Ducts ? "ОВ"
                    : g == Groups.Trays ? "ЭО"
                    : ""
                )
                .Distinct()
                .ToArray();
            return disciplines.Length == 1 ? disciplines[0] : "";
        }
    }
}
