using System;
using System.Collections.Generic;
using System.Linq;

namespace SectionCheck
{
    internal static class Recheck
    {
        public static void Apply(
            CheckReport previous,
            CheckReport current,
            List<Node> nodes,
            Settings settings,
            HashSet<string> verifiedPairs
        )
        {
            if (previous == null)
                return;
            if (
                previous.CheckMode != current.CheckMode
                || !SystemPairs.SameSelection(previous.CheckedPairs, current.CheckedPairs)
                || previous.Model != current.Model
                || previous.Section != current.Section
                || previous.MinimumClearanceMm != current.MinimumClearanceMm
                || previous.InsulationChecked != current.InsulationChecked
                || previous.SourceContext != current.SourceContext
            )
            {
                current.CollectionNotes.Add(
                    "Предыдущая проверка несопоставима: изменились настройки, состав исходников, модель или секция. Исчезнувшие пары не считаются исправленными."
                );
                return;
            }
            var active = new HashSet<string>(
                current
                    .Remaining.Concat(current.Unverified)
                    .Where(x => x.Key != null)
                    .Select(x => x.Key)
            );
            var map = nodes.ToDictionary(n => n.Info.Key);
            bool sameScope =
                !current.Cancelled
                && Validation.SamePolygon(previous.ScopePolygonMm, current.ScopePolygonMm)
                && previous.ScopeConfirmed
                && current.ScopeConfirmed
                && previous.ScopeMinMm != null
                && current.ScopeMinMm != null
                && previous.ScopeMinMm.SequenceEqual(current.ScopeMinMm)
                && previous.ScopeMaxMm.SequenceEqual(current.ScopeMaxMm);
            foreach (
                var issue in previous
                    .Remaining.Concat(previous.Resolved)
                    .Concat(previous.RecheckPending)
                    .Where(i => i.A != null && i.B != null && i.Key != null)
                    .GroupBy(i => i.Key)
                    .Select(g => g.First())
            )
            {
                if (active.Contains(issue.Key))
                {
                    if (!current.Remaining.Any(i => i.Key == issue.Key))
                        current.RecheckPending.Add(issue);
                    continue;
                }
                if (current.StandardPairs.Contains(issue.Key))
                    continue;
                if (
                    settings.Exclusions.Any(e =>
                        ExclusionRules.InScope(e, current.Model, current.Section)
                        && ExclusionRules.PairMatches(e, current.Model, issue.A.Key, issue.B.Key)
                    )
                )
                    continue;
                Node a,
                    b;
                if (
                    !sameScope
                    || !map.TryGetValue(issue.A.Key, out a)
                    || !map.TryGetValue(issue.B.Key, out b)
                    || a.Errors.Count > 0
                    || b.Errors.Count > 0
                    || !a.Info.HasBody
                    || !b.Info.HasBody
                    || !(
                        verifiedPairs.Contains(issue.Key)
                        || !Geometry.Overlap(
                            a.Min,
                            a.Max,
                            b.Min,
                            b.Max,
                            Math.Max(settings.ContactToleranceMm, settings.MinimumClearanceMm)
                                / 304.8
                        )
                    )
                )
                {
                    current.RecheckPending.Add(issue);
                    current.Unverified.Add(
                        new Issue
                        {
                            Key = issue.Key,
                            A = issue.A,
                            B = issue.B,
                            Group = issue.Group,
                            Kind = "Повторная проверка",
                            Reason =
                                "Исчезновение из выборки не подтверждает исправление: изменился контур, недоступен элемент или неполная геометрия",
                        }
                    );
                    continue;
                }
                current.ResolvedKeys.Add(issue.Key);
                current.Resolved.Add(issue);
            }
        }
    }
}
