using System;
using System.Collections.Generic;
using System.Linq;

namespace SectionCheck
{
    public sealed class ModelComparisonRule
    {
        public string FirstKey { get; set; }
        public string SecondKey { get; set; }
        public string FirstLabel { get; set; }
        public string SecondLabel { get; set; }
        public bool Enabled { get; set; }
        public bool Mandatory { get; set; }
        public bool Available { get; set; }
        public string State
        {
            get
            {
                return !Available ? "Связь недоступна — не проверено"
                    : !Enabled ? "Не выбрано — не проверено" + (Mandatory ? " (обязательное)" : "")
                    : Mandatory ? "Обязательное сравнение"
                    : "Дополнительное сравнение";
            }
        }

        public ModelComparisonRule()
        {
            Enabled = true;
            Available = true;
        }
    }

    public static class ComparisonSelection
    {
        public static string Key(string first, string second)
        {
            return Identity.Pair(first, second);
        }

        public static List<ModelComparisonRule> Build(
            ModelSourceSnapshot snapshot,
            Settings settings,
            IDictionary<string, string> choices,
            bool restoreSelection
        )
        {
            var sources = snapshot
                .Sources.Where(s => s.Available && !String.IsNullOrEmpty(s.Key))
                .GroupBy(s => s.Key)
                .Select(g => g.OrderByDescending(s => s.IsHost).First())
                .OrderBy(s => s.File, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var required = new HashSet<string>();
            foreach (var source in sources)
                if (
                    RequiredSources.Roles.Contains(RequiredSources.Role(source.File))
                    || choices.Values.Contains(source.Key)
                )
                    required.Add(source.Key);
            foreach (var role in RequiredSources.Roles)
            {
                string selected;
                choices.TryGetValue(role, out selected);
                if (
                    sources.Any(s => s.Key == selected)
                    || sources.Any(s => RequiredSources.Role(s.File) == role)
                )
                    continue;
                var missing = new ModelSource
                {
                    Key = "missing-role|" + role,
                    File = role + " (не загружена)",
                    Loaded = false,
                    Included = false,
                };
                sources.Add(missing);
                required.Add(missing.Key);
            }
            var saved = (settings.ModelComparisons ?? new List<ModelComparisonRule>())
                .GroupBy(r => Key(r.FirstKey, r.SecondKey))
                .ToDictionary(g => g.Key, g => g.First());
            var result = new List<ModelComparisonRule>();
            for (int i = 0; i < sources.Count; i++)
            for (int j = i; j < sources.Count; j++)
            {
                var a = sources[i];
                var b = sources[j];
                ModelComparisonRule previous;
                saved.TryGetValue(Key(a.Key, b.Key), out previous);
                result.Add(
                    new ModelComparisonRule
                    {
                        FirstKey = a.Key,
                        SecondKey = b.Key,
                        FirstLabel = a.ToString(),
                        SecondLabel = b.ToString(),
                        Enabled = !restoreSelection || previous == null || previous.Enabled,
                        Mandatory = required.Contains(a.Key) && required.Contains(b.Key),
                        Available = a.Available && b.Available,
                    }
                );
            }
            return result;
        }

        public static HashSet<string> AllowedModelPairs(Settings settings)
        {
            return settings.ModelComparisons == null
                ? null
                : new HashSet<string>(
                    settings
                        .ModelComparisons.Where(r => r.Enabled && r.Available)
                        .Select(r => Key(r.FirstKey, r.SecondKey))
                );
        }

        public static bool Allows(Settings settings, string first, string second)
        {
            var allowed = AllowedModelPairs(settings);
            return allowed == null || allowed.Contains(Key(first, second));
        }

        public static bool IncludesModel(Settings settings, string key)
        {
            return settings.ModelComparisons == null
                || settings.ModelComparisons.Any(r =>
                    r.Enabled && r.Available && (r.FirstKey == key || r.SecondKey == key)
                );
        }

        public static void Record(
            IEnumerable<ModelSource> sources,
            Settings settings,
            CheckReport report
        )
        {
            var snapshot = new ModelSourceSnapshot { Sources = sources.ToList() };
            var choices = RequiredSources.Suggest(snapshot, settings.ExpectedLinks);
            foreach (var role in RequiredSources.Roles)
            {
                string file;
                if (settings.SourceRoleFiles.TryGetValue(role, out file))
                {
                    var source = snapshot.Sources.FirstOrDefault(s =>
                        s.Available
                        && String.Equals(s.File, file, StringComparison.OrdinalIgnoreCase)
                    );
                    if (source != null)
                        choices[role] = source.Key;
                }
            }
            var rows = Build(snapshot, settings, choices, true);
            if (settings.ModelComparisons != null)
            {
                var selected = AllowedModelPairs(settings);
                foreach (var row in rows)
                    row.Enabled = selected.Contains(Key(row.FirstKey, row.SecondKey));
            }
            report.ModelComparisons = rows;
            var skipped = rows.Where(r => r.Mandatory && r.Available && !r.Enabled)
                .Select(r =>
                    r.FirstLabel
                    + " ↔ "
                    + (r.FirstKey == r.SecondKey ? "внутри модели" : r.SecondLabel)
                )
                .ToArray();
            if (skipped.Length > 0)
                Coverage.Add(
                    report,
                    "comparison_models_skipped",
                    "Не проверены обязательные сравнения связей: " + String.Join("; ", skipped),
                    "Для полной проверки отметьте все обязательные пары связей и выполните новый запуск.",
                    String.Join("; ", skipped)
                );
            var systems = SystemPairs.All.Except(SystemPairs.Selected(settings)).ToArray();
            if (systems.Length > 0)
                Coverage.Add(
                    report,
                    "comparison_systems_skipped",
                    "Не проверены обязательные сравнения систем: " + String.Join("; ", systems),
                    "Для полной проверки отметьте все обязательные пары систем и выполните новый запуск.",
                    String.Join("; ", systems)
                );
        }
    }
}
