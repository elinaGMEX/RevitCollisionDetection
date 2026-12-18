using System;
using System.Collections.Generic;
using System.Linq;

namespace SectionCheck
{
    public static class BatchReports
    {
        public static CheckReport Combine(List<CheckReport> runs, List<string> requested)
        {
            if (runs.Count == 0)
                throw new ArgumentException("Нет результатов проверки секций.");
            if (runs.Any(r => r.Model != runs[0].Model))
                throw new ArgumentException("Секции относятся к разным моделям.");
            foreach (var run in runs)
            {
                run.SelectedSections = new List<string> { run.Section };
                foreach (
                    var issue in run
                        .Remaining.Concat(run.Unverified)
                        .Concat(run.Touches)
                        .Concat(run.Resolved)
                )
                    issue.Sections = new[] { run.Section };
            }
            if (runs.Count == 1 && requested.Count == 1)
                return runs[0];
            var result = new CheckReport
            {
                Section = String.Join(", ", requested),
                SelectedSections = requested.ToList(),
                SectionReports = runs,
                Model = runs[0].Model,
                InsulationChecked = runs[0].InsulationChecked,
                MinimumClearanceMm = runs[0].MinimumClearanceMm,
                CheckedPairs = runs[0].CheckedPairs,
                CheckMode = runs[0].CheckMode,
                StartedUtc = runs[0].StartedUtc,
                ScopeSource = "Отдельные объёмы выбранных секций и этажей",
                ScopeConfirmed = runs.Count == requested.Count && runs.All(r => r.ScopeConfirmed),
                Cancelled = runs.Count < requested.Count || runs.Any(r => r.Cancelled),
            };
            result.ModelComparisons = runs[0].ModelComparisons;
            result.SourceContext = runs[0].SourceContext;
            result.Unlocated = runs.SelectMany(r => r.Unlocated)
                .GroupBy(i => i.Key)
                .Select(g => g.First())
                .ToList();
            result.Unsupported = runs.SelectMany(r => r.Unsupported).Distinct().ToList();
            result.ConnectionEvidence = runs.SelectMany(r => r.ConnectionEvidence)
                .Distinct()
                .ToList();
            result.SelectedFloors = runs.SelectMany(r => r.SelectedFloors)
                .GroupBy(f => f.Key)
                .Select(g => g.First())
                .ToList();
            result.Inventory = runs.SelectMany(r => r.Inventory)
                .GroupBy(i => i.Key)
                .Select(g => g.First())
                .ToList();
            result.AvailableSourceRoles = runs.SelectMany(r => r.AvailableSourceRoles)
                .Distinct()
                .ToList();
            result.Links = runs.SelectMany(r => r.Links)
                .GroupBy(i => i.Path)
                .Select(g => g.First())
                .ToList();
            result.Remaining = Merge(runs.SelectMany(r => r.Remaining));
            result.Unverified = Merge(runs.SelectMany(r => r.Unverified));
            result.Touches = Merge(runs.SelectMany(r => r.Touches));
            result.Resolved = Merge(runs.SelectMany(r => r.Resolved));
            var active = new HashSet<string>(
                result.Remaining.Concat(result.Unverified).Select(i => i.Key)
            );
            result.Resolved.RemoveAll(i => active.Contains(i.Key));
            result.ResolvedKeys = result.Resolved.Select(i => i.Key).Distinct().ToList();
            foreach (var run in runs)
            {
                result.FloorResults.AddRange(
                    run.FloorResults.Select(f => new FloorResult
                    {
                        Key = f.Key,
                        Name = "Секция " + run.Section + " — " + f.Name,
                        ScopeSource = f.ScopeSource,
                        Status = f.Status,
                        MinMm = f.MinMm,
                        MaxMm = f.MaxMm,
                        PolygonMm = f.PolygonMm,
                        ScopeConfirmed = f.ScopeConfirmed,
                    })
                );
                result.Limitations.AddRange(
                    run.Limitations.Select(s => "Секция " + run.Section + ": " + s)
                );
                result.CoverageIssues.AddRange(
                    run.CoverageIssues.Select(i => new CoverageIssue
                    {
                        Code = i.Code,
                        Description = "Секция " + run.Section + ": " + i.Description,
                        Action = i.Action,
                        Details = i.Details,
                    })
                );
                result.CollectionNotes.AddRange(
                    run.CollectionNotes.Select(s => "Секция " + run.Section + ": " + s)
                );
                result.CandidatePairs += run.CandidatePairs;
                result.TestedPairs += run.TestedPairs;
                result.ConnectionZones += run.ConnectionZones;
                result.Excluded += run.Excluded;
            }
            foreach (var section in requested.Where(s => !runs.Any(r => r.Section == s)))
                result.Limitations.Add("Секция " + section + ": не проверена, проверка прервана.");
            result.StandardPairs = runs.SelectMany(r => r.StandardPairs).Distinct().ToList();
            Engine.Finish(result);
            return result;
        }

        static List<Issue> Merge(IEnumerable<Issue> issues)
        {
            return issues
                .GroupBy(i =>
                    (i.Key ?? (i.A == null ? "?" : i.A.Key))
                    + "|"
                    + i.Kind
                    + "|"
                    + (i.B == null ? i.Reason : "")
                )
                .Select(g =>
                {
                    var copy = Json.Read<Issue>(Json.Write(g.First()));
                    copy.Sections = g.SelectMany(i => i.Sections ?? new string[0])
                        .Distinct()
                        .ToArray();
                    copy.Floors = g.SelectMany(i => i.Floors ?? new string[0]).Distinct().ToArray();
                    return copy;
                })
                .ToList();
        }
    }
}
