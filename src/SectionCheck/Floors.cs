using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;

namespace SectionCheck
{
    public class FloorChoice
    {
        public string Key,
            Name;
        public double MinZMm;
        public double? MaxZMm;
        public bool IsBasement;

        public override string ToString()
        {
            return Name;
        }
    }

    public class FloorResult
    {
        public string Key,
            Name,
            ScopeSource,
            Status;
        public double[] MinMm,
            MaxMm;
        public double[][] PolygonMm;
        public bool ScopeConfirmed;
    }

    internal static class Floors
    {
        public static List<FloorChoice> Collect(Document doc, Settings settings)
        {
            // ProjectElevation is in the same internal coordinate system as element geometry.
            var levels = new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .Where(l => !IsReferenceLevel(l.Name))
                .OrderBy(l => l.ProjectElevation)
                .ToList();
            var planLevels = new HashSet<int>(
                new FilteredElementCollector(doc)
                    .OfClass(typeof(ViewPlan))
                    .Cast<ViewPlan>()
                    .Where(v =>
                        !v.IsTemplate
                        && v.GenLevel != null
                        && (
                            v.ViewType == ViewType.FloorPlan
                            || v.ViewType == ViewType.EngineeringPlan
                        )
                    )
                    .Select(v => v.GenLevel.Id.IntegerValue)
            );
            var result = new List<FloorChoice>();
            foreach (var level in levels)
            {
                bool basement = Regex.IsMatch(
                    level.Name,
                    settings.BasementPlanPattern,
                    RegexOptions.IgnoreCase
                );
                var story = level.get_Parameter(BuiltInParameter.LEVEL_IS_BUILDING_STORY);
                if (
                    !basement
                    && !planLevels.Contains(level.Id.IntegerValue)
                    && (story == null || story.AsInteger() != 1)
                )
                    continue;
                if (
                    !basement
                    && Regex.IsMatch(
                        level.Name,
                        @"кровл|roof|плита.*покрыт",
                        RegexOptions.IgnoreCase
                    )
                )
                    continue;
                var upper = levels.FirstOrDefault(l =>
                    l.ProjectElevation > level.ProjectElevation + 0.1 / 304.8
                    && IsFloorBoundary(l, planLevels, settings)
                );
                result.Add(
                    new FloorChoice
                    {
                        Key = level.UniqueId,
                        Name = level.Name,
                        MinZMm = level.ProjectElevation * 304.8,
                        MaxZMm = FloorHeights.Upper(
                            level.ProjectElevation * 304.8,
                            upper == null ? (double?)null : upper.ProjectElevation * 304.8,
                            basement,
                            settings.BasementCeilingOffsetMm
                        ),
                        IsBasement = basement,
                    }
                );
            }
            return result;
        }

        static bool IsFloorBoundary(Level level, HashSet<int> planLevels, Settings settings)
        {
            var p = level.get_Parameter(BuiltInParameter.LEVEL_IS_BUILDING_STORY);
            return Regex.IsMatch(
                    level.Name,
                    settings.BasementPlanPattern + @"|этаж|floor|кровл|roof",
                    RegexOptions.IgnoreCase
                )
                || (p != null && p.AsInteger() == 1)
                || planLevels.Contains(level.Id.IntegerValue)
                    && !Regex.IsMatch(
                        level.Name,
                        @"технич|technical|маркер|marker|вспомог|reference",
                        RegexOptions.IgnoreCase
                    );
        }

        internal static bool IsReferenceLevel(string name)
        {
            if (Regex.IsMatch(name ?? "", @"ground[ _-]*floor", RegexOptions.IgnoreCase))
                return false;
            return Regex.IsMatch(
                name ?? "",
                @"(?:^|[_\s])УЗ(?=$|[_\s(])|уровень[ _-]*земл|ground[ _-]*(?:level|plane)|(?:^|[_\s])земля(?=$|[_\s(])",
                RegexOptions.IgnoreCase
            );
        }

        public static List<FloorChoice> Selected(Document doc, Settings settings)
        {
            var all = Collect(doc, settings);
            if (settings.CheckAllFloors)
            {
                if (all.Count == 0)
                    throw new InvalidOperationException("В проекте не найдены этажи для проверки.");
                return all;
            }
            if (settings.SelectedLevelKeys == null || settings.SelectedLevelKeys.Count == 0)
            {
                var basement = all.Where(f => f.IsBasement).ToList();
                if (basement.Count != 1)
                    throw new InvalidOperationException(
                        "Выберите этажи: подвал не удалось определить однозначно."
                    );
                return basement;
            }
            var selected = all.Where(f => settings.SelectedLevelKeys.Contains(f.Key)).ToList();
            if (selected.Count != settings.SelectedLevelKeys.Distinct().Count())
                throw new InvalidOperationException(
                    "Один из выбранных уровней удалён или недоступен. Откройте окно плагина заново и выберите этажи."
                );
            return selected;
        }

        public static string SelectionKey(IEnumerable<FloorChoice> floors)
        {
            using (var hash = System.Security.Cryptography.SHA256.Create())
                return BitConverter
                    .ToString(
                        hash.ComputeHash(
                            System.Text.Encoding.UTF8.GetBytes(
                                String.Join(
                                    "|",
                                    floors
                                        .Select(f => f.Key)
                                        .Distinct()
                                        .OrderBy(k => k, StringComparer.Ordinal)
                                )
                            )
                        )
                    )
                    .Replace("-", "")
                    .Substring(0, 16);
        }
    }
}
