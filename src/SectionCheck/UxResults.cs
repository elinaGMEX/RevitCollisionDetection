using System;
using System.Collections.Generic;
using System.Linq;

namespace SectionCheck
{
    // Presentation only: never converts a missing pair or a user's declaration into geometric clearance.
    public static class UxResults
    {
        public static string PairKey(Issue i)
        {
            return i.A != null && i.B != null
                ? Identity.Pair(i.A.Key, i.B.Key)
                : i.Key ?? (i.A == null ? "" : i.A.Key);
        }

        public static bool Matches(PresentedCollision row, string text, string result, string owner)
        {
            if (result == "Не проверено" && !row.HasUnverified)
                return false;
            if (result != "Все результаты" && result != "Не проверено" && row.Result != result)
                return false;
            if (
                owner != "Все ответственные"
                && (
                    owner == "Не назначен"
                        ? !String.IsNullOrEmpty(row.Issue.Assignee)
                        : row.Issue.Assignee != owner
                )
            )
                return false;
            string source = String.Join(
                " ",
                new[]
                {
                    row.Issue.A == null ? "" : Json.Write(row.Issue.A),
                    row.Issue.B == null ? "" : Json.Write(row.Issue.B),
                    row.Issue.Group,
                    row.Issue.Kind,
                    row.Issue.Reason,
                    row.Issue.Comment,
                    row.Result,
                }
            );
            return (text ?? "")
                .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .All(t => source.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        static string Scope(CheckReport r)
        {
            return r.Model
                + "|"
                + r.CheckMode
                + "|"
                + r.SourceContext
                + "|"
                + String.Join(",", r.SelectedSections.OrderBy(x => x))
                + "|"
                + String.Join(",", r.SelectedFloors.Select(f => f.Key).OrderBy(x => x));
        }

        public static string Comparison(CheckReport before, CheckReport current)
        {
            var now = CollisionPresentation.Rows(current, "Все");
            int active = now.Count(r => r.Result == "Коллизия"),
                unknown = now.Count(r => r.HasUnverified),
                resolved = now.Count(r => r.Result == "Устранено проверкой");
            string summary =
                "Коллизии: "
                + active
                + " · Не проверено: "
                + unknown
                + " · Устранено проверкой: "
                + resolved
                + " · Исключено: "
                + current.Excluded;
            if (before == null)
                return "Первый запуск в этом окне. " + summary;
            if (
                before.Cancelled
                || current.Cancelled
                || !before.ScopeConfirmed
                || !current.ScopeConfirmed
                || Scope(before) != Scope(current)
            )
                return "Область, правила или источники изменились / проверка прервана — сравнение списков недоступно. "
                    + summary;
            var old = new HashSet<string>(
                CollisionPresentation
                    .Rows(before, "Все")
                    .Where(r => r.Result == "Коллизия")
                    .Select(r => PairKey(r.Issue))
            );
            var keys = new HashSet<string>(
                now.Where(r => r.Result == "Коллизия").Select(r => PairKey(r.Issue))
            );
            int added = keys.Count(k => !old.Contains(k)),
                kept = keys.Count(k => old.Contains(k));
            return "Сравнение с предыдущим запуском в окне: новых подтверждённых пар "
                + added
                + ", сохранилось "
                + kept
                + ". "
                + summary
                + ". Исчезновение строки само по себе не означает исправление.";
        }

        public static CheckReport ExportView(
            CheckReport original,
            IEnumerable<PresentedCollision> selected,
            string scope
        )
        {
            var numbered = CollisionPresentation.Rows(original, "Все");
            var copy = Json.Read<CheckReport>(Json.Write(original));
            copy.CollisionNumbers = numbered.ToDictionary(
                r => CollisionPresentation.PairKey(r.Issue),
                r => r.Issue.Number
            );
            var keys = new HashSet<string>(selected.Select(r => PairKey(r.Issue)));
            copy.RunId = Guid.NewGuid().ToString("N");
            copy.DisplayScope =
                scope
                + ". Сводка, исходные данные и полнота ниже относятся ко всей проверке; список пар отфильтрован.";
            copy.Remaining.RemoveAll(i => !keys.Contains(PairKey(i)));
            copy.Unverified.RemoveAll(i => !keys.Contains(PairKey(i)));
            copy.Touches.RemoveAll(i => !keys.Contains(PairKey(i)));
            copy.Resolved.RemoveAll(i => !keys.Contains(PairKey(i)));
            copy.ResolvedKeys = copy.Resolved.Select(i => i.Key).ToList();
            return copy;
        }
    }

    public static class UxExclusions
    {
        public static string[] Reasons(Settings settings)
        {
            return settings
                .ExclusionReasonsHistory.Concat(
                    settings
                        .Exclusions.OrderByDescending(e => e.CreatedUtc ?? "")
                        .Select(e => e.Reason)
                )
                .Where(r => !String.IsNullOrWhiteSpace(r) && r.Trim().Length <= 2000)
                .Select(r => r.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(20)
                .ToArray();
        }

        public static bool Hides(CheckReport report, Issue issue, IEnumerable<Exclusion> exclusions)
        {
            if (report == null || issue == null || issue.A == null || issue.B == null)
                return false;
            var matches = exclusions
                .Where(e => ExclusionRules.PairMatches(e, report.Model, issue.A.Key, issue.B.Key))
                .ToList();
            var sections =
                issue.Sections != null && issue.Sections.Length > 0
                    ? issue.Sections
                    : new[] { report.Section };
            return sections.All(section =>
                matches.Any(e => String.IsNullOrEmpty(e.Section) || e.Section == section)
            );
        }

        public static List<PresentedCollision> Rows(
            CheckReport report,
            IEnumerable<Exclusion> exclusions
        )
        {
            return CollisionPresentation
                .Rows(report, "Все")
                .Where(r => !Hides(report, r.Issue, exclusions))
                .ToList();
        }

        public static List<Exclusion> Add(
            Settings settings,
            CheckReport report,
            Issue issue,
            string reason
        )
        {
            if (String.IsNullOrWhiteSpace(reason))
                throw new ArgumentException("Укажите причину исключения.");
            if (
                report == null
                || String.IsNullOrEmpty(report.Model)
                || String.IsNullOrEmpty(report.SourceContext)
                || issue == null
                || issue.A == null
                || issue.B == null
                || String.IsNullOrEmpty(issue.A.Key)
                || String.IsNullOrEmpty(issue.B.Key)
            )
                throw new ArgumentException(
                    "Пара или состав источников недоступны. Выполните проверку заново."
                );
            var sections =
                issue.Sections != null && issue.Sections.Length > 0
                    ? issue.Sections
                    : new[] { report.Section };
            if (sections.Any(String.IsNullOrWhiteSpace))
                throw new ArgumentException("Секция пары не определена.");
            var added = new List<Exclusion>();
            foreach (var section in sections.Distinct())
                if (
                    !settings.Exclusions.Any(x =>
                        ExclusionRules.PairMatches(x, report.Model, issue.A.Key, issue.B.Key)
                        && x.Section == section
                    )
                )
                {
                    var item = new Exclusion
                    {
                        Model = report.Model,
                        SourceContext = report.SourceContext,
                        Section = section,
                        A = issue.A.Key,
                        B = issue.B.Key,
                        Reason = reason.Trim(),
                        CreatedUtc = DateTime.UtcNow.ToString("o"),
                        Author = Environment.UserName,
                    };
                    settings.Exclusions.Add(item);
                    added.Add(item);
                }
            if (added.Count > 0)
                settings.ExclusionReasonsHistory = new[] { reason.Trim() }
                    .Concat(Reasons(settings))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(20)
                    .ToList();
            return added;
        }

        public static int Undo(Settings settings, IEnumerable<Exclusion> added)
        {
            return settings.Exclusions.RemoveAll(x =>
                added.Any(a =>
                    a.Model == x.Model
                    && a.SourceContext == x.SourceContext
                    && a.Section == x.Section
                    && a.A == x.A
                    && a.B == x.B
                    && a.CreatedUtc == x.CreatedUtc
                )
            );
        }

        public static string ElementId(string key)
        {
            if (String.IsNullOrEmpty(key))
                return "неизвестен";
            var token = key.Split('-').Last();
            int id;
            return Int32.TryParse(
                token,
                System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture,
                out id
            )
                ? id.ToString()
                : "см. технические сведения";
        }
    }
}
