using System;
using System.Linq;

namespace SectionCheck
{
    internal partial class CheckForm
    {
        public void RefreshProjectExclusions()
        {
            RefreshDisplayedExclusions(controller.ProjectSettings(config));
        }

        void RebuildDisplayedRows(Settings settings)
        {
            allRows.Clear();
            if (report == null)
                return;
            if (ViewingHistory)
            {
                settings.Exclusions = historyEntry.Exclusions
                    ?? new System.Collections.Generic.List<Exclusion>();
            }
            else
                settings = controller.ProjectSettings(config);
            allRows.AddRange(
                UxExclusions
                    .Rows(report, settings.Exclusions)
                    .Select(r => new ViewRow(r.Issue, r.Result) { HasUnverified = r.HasUnverified })
            );
            int hidden = CollisionPresentation.Rows(report, "Все").Count - allRows.Count;
            if (hidden > 0)
                UpdateDisplayedSummary(hidden);
        }

        void RefreshDisplayedExclusions(Settings settings)
        {
            RebuildDisplayedRows(settings);
            if (report == null)
                return;
            int hidden = CollisionPresentation.Rows(report, "Все").Count - allRows.Count;
            UpdateDisplayedSummary(hidden);
            ApplyFilters();
            UpdateMissingSystems(report);
        }

        void UpdateDisplayedSummary(int hidden)
        {
            comparisonText =
                "Список обновлён без пересчёта геометрии. Коллизии: "
                + allRows.Count(r => r.Результат_проверки == "Коллизия")
                + " · Не проверено: "
                + allRows.Count(r => r.HasUnverified)
                + " · Устранено проверкой: "
                + allRows.Count(r => r.Результат_проверки == "Устранено проверкой")
                + " · Исключено из сохранённого списка: "
                + hidden;
        }
    }
}
