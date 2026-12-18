using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SectionCheck
{
    internal class PlanChoice
    {
        public string Key,
            Name;
        public bool IsBasement,
            CanShowPoint,
            IsOpen,
            IsActive,
            IsSummary,
            MatchesSection,
            IsWholeFloorSummary;
    }

    internal static class PlanSelection
    {
        public const string SummaryPattern = @"сводн|summary|coordination|координац";

        public static bool IsSummaryView(string name, string projectSection, string pattern)
        {
            return Regex.IsMatch(projectSection ?? "", SummaryPattern, RegexOptions.IgnoreCase)
                || Regex.IsMatch(name ?? "", pattern, RegexOptions.IgnoreCase);
        }

        public static bool IsWholeFloorName(string name, string levelName)
        {
            return Regex.IsMatch(
                name ?? "",
                "^" + Regex.Escape(levelName ?? "") + @"(?:\s*\(\d+\))?$",
                RegexOptions.IgnoreCase
            );
        }

        public static List<PlanChoice> ForNavigation(
            IEnumerable<PlanChoice> plans,
            string preferredKey,
            string configuredName
        )
        {
            var available = plans.Where(p => p.IsBasement && p.CanShowPoint).ToList();
            var preferred = available
                .Where(p => p.Key == preferredKey && !String.IsNullOrEmpty(preferredKey))
                .ToList();
            return preferred.Count > 0 ? preferred : Summaries(available, configuredName);
        }

        public static PlanChoice Opened(IEnumerable<PlanChoice> plans)
        {
            return plans
                .Where(p => p.IsBasement && p.CanShowPoint && p.IsOpen && p.IsSummary)
                .OrderByDescending(p => p.IsActive)
                .ThenByDescending(p => p.MatchesSection)
                .ThenByDescending(p => p.IsSummary)
                .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
        }

        public static List<PlanChoice> Summaries(
            IEnumerable<PlanChoice> plans,
            string configuredName
        )
        {
            var available = plans.Where(p => p.IsBasement && p.CanShowPoint);
            if (!String.IsNullOrWhiteSpace(configuredName))
                return available
                    .Where(p =>
                        String.Equals(p.Name, configuredName, StringComparison.OrdinalIgnoreCase)
                    )
                    .ToList();
            var summaries = available.Where(p => p.IsSummary).ToList();
            var whole = summaries.Where(p => p.IsWholeFloorSummary).ToList();
            return (whole.Count > 0 ? whole : summaries)
                .OrderByDescending(p => p.MatchesSection)
                .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }
}
