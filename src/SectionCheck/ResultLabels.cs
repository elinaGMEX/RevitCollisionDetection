using System;
using System.Linq;

namespace SectionCheck
{
    public static class ResultLabels
    {
        public static string State(CheckReport report, int found, int unknown, bool selected)
        {
            if (report == null)
                return "Проверка не выполнена";
            if (!selected)
                return "Проверка не выполнена: пары отключены";
            if (found > 0)
                return
                    report.Cancelled
                    || !report.ScopeConfirmed
                    || report.Limitations.Count > 0
                    || unknown > 0
                    ? "Коллизии обнаружены; проверка неполная"
                    : "Коллизии обнаружены";
            if (report.Cancelled)
                return "Проверка прервана";
            if (!report.ScopeConfirmed)
                return "Проверка не выполнена для всего выбранного объёма";
            if (unknown > 0 || report.Unverified.Count > 0 || report.Limitations.Count > 0)
                return "Не проверено полностью";
            return "Пересечений нет";
        }

        internal static string Category(CheckReport report, int category, string specialist)
        {
            var issues =
                report == null
                    ? new Issue[0]
                    : report
                        .Remaining.Where(i =>
                            IssueCategories.Index(i) == category
                            && Specialists.Includes(i, specialist)
                        )
                        .ToArray();
            int unknown =
                report == null
                    ? 0
                    : report.Unverified.Count(i =>
                        IssueCategories.Index(i) == category && Specialists.Includes(i, specialist)
                    );
            bool enabled =
                report != null
                && (report.CheckedPairs ?? SystemPairs.All).Any(pair =>
                {
                    var groups = pair.Split(new[] { " — " }, StringSplitOptions.None);
                    var issue = new Issue
                    {
                        A = new ElementInfo { Group = groups[0] },
                        B = new ElementInfo { Group = groups[1] },
                    };
                    return IssueCategories.Index(issue) == category
                        && Specialists.Includes(issue, specialist);
                });
            var result = State(
                report,
                issues.Length,
                unknown,
                enabled || issues.Length > 0 || unknown > 0
            );
            if (
                result == "Пересечений нет"
                && SystemPairs
                    .All.Except(report.CheckedPairs ?? SystemPairs.All)
                    .Any(pair =>
                    {
                        var groups = pair.Split(new[] { " — " }, StringSplitOptions.None);
                        var issue = new Issue
                        {
                            A = new ElementInfo { Group = groups[0] },
                            B = new ElementInfo { Group = groups[1] },
                        };
                        return IssueCategories.Index(issue) == category
                            && Specialists.Includes(issue, specialist);
                    })
            )
                return "В выбранных парах пересечений нет; часть пар отключена";
            return result;
        }
    }
}
