using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SectionCheck
{
    public sealed class CheckHistoryEntry
    {
        public int SchemaVersion = 1;
        public CheckReport Report;
        public List<Exclusion> Exclusions;
        public bool HasExclusionSnapshot;
        public string SavedUtc;
        public string Path;
        public string Time
        {
            get
            {
                DateTimeOffset time;
                return DateTimeOffset.TryParse(Report.StartedUtc, out time)
                    ? time.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss")
                    : Report.StartedUtc ?? "Не указано";
            }
        }
        public string Sections
        {
            get
            {
                return Report.SelectedSections.Count == 0
                    ? Report.Section
                    : String.Join(", ", Report.SelectedSections);
            }
        }
        public string Floors
        {
            get { return String.Join(", ", Report.SelectedFloors.Select(f => f.Name)); }
        }
        public string Status
        {
            get
            {
                return Report.Cancelled
                    ? "Прервана — " + Report.Status
                    : Report.Status ?? "Статус не указан";
            }
        }
        public int Clashes
        {
            get
            {
                return UxExclusions
                    .Rows(Report, Exclusions ?? new List<Exclusion>())
                    .Count(r => r.Result == "Коллизия");
            }
        }
    }

    public sealed class CheckHistoryCatalog
    {
        public List<CheckHistoryEntry> Entries = new List<CheckHistoryEntry>();
        public List<string> Errors = new List<string>();
    }

    public static class CheckHistory
    {
        public static string Save(
            CheckReport report,
            IEnumerable<Exclusion> exclusions,
            string reportsFolder
        )
        {
            if (
                report == null
                || String.IsNullOrEmpty(report.Model)
                || String.IsNullOrEmpty(report.RunId)
            )
                throw new InvalidDataException("Нет данных запуска для истории.");
            Guid id;
            if (!Guid.TryParseExact(report.RunId, "N", out id))
                throw new InvalidDataException("Некорректный номер запуска.");
            var entry = new CheckHistoryEntry
            {
                Report = Json.Read<CheckReport>(Json.Write(report)),
                Exclusions = Json.Read<List<Exclusion>>(
                    Json.Write(exclusions.Where(e => e.Model == report.Model).ToList())
                ),
                HasExclusionSnapshot = true,
                SavedUtc = DateTime.UtcNow.ToString("o"),
            };
            string folder = System.IO.Path.Combine(reportsFolder, "History");
            Directory.CreateDirectory(folder);
            string file = System.IO.Path.Combine(folder, "run-" + report.RunId + ".json");
            if (File.Exists(file))
                throw new IOException("Этот запуск уже сохранён. История не перезаписывается.");
            string temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, Json.Write(entry), new UTF8Encoding(false));
                File.Move(temporary, file);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
            return file;
        }

        public static CheckHistoryEntry Read(string path, string model)
        {
            var entry = Json.Read<CheckHistoryEntry>(File.ReadAllText(path));
            if (
                entry == null
                || entry.SchemaVersion != 1
                || entry.Report == null
                || entry.Report.Model != model
                || String.IsNullOrEmpty(entry.Report.RunId)
                || entry.HasExclusionSnapshot && entry.Exclusions == null
            )
                throw new InvalidDataException(
                    "История повреждена или относится к другому проекту."
                );
            ValidateReport(entry.Report);
            if (
                entry.Exclusions != null
                && entry.Exclusions.Any(e => e == null || e.Model != model)
            )
                throw new InvalidDataException("Исключения истории относятся к другому проекту.");
            entry.Path = path;
            return entry;
        }

        public static CheckHistoryCatalog List(string reportsFolder, string model)
        {
            var catalog = new CheckHistoryCatalog();
            if (!Directory.Exists(reportsFolder))
                return catalog;
            string folder = System.IO.Path.Combine(reportsFolder, "History");
            var entries = new List<CheckHistoryEntry>();
            if (Directory.Exists(folder))
                foreach (string file in Directory.GetFiles(folder, "run-*.json"))
                    try
                    {
                        var entry = Json.Read<CheckHistoryEntry>(File.ReadAllText(file));
                        if (entry != null && entry.Report != null && entry.Report.Model != model)
                            continue;
                        entries.Add(Read(file, model));
                    }
                    catch (Exception ex)
                    {
                        catalog.Errors.Add(System.IO.Path.GetFileName(file) + ": " + ex.Message);
                    }
            var known = new HashSet<string>(entries.Select(e => e.Report.RunId));
            foreach (string file in Directory.GetFiles(reportsFolder, "section-*.json"))
                try
                {
                    var report = Json.Read<CheckReport>(File.ReadAllText(file));
                    if (
                        report == null
                        || report.Model != model
                        || !String.IsNullOrWhiteSpace(report.DisplayScope)
                        || known.Contains(report.RunId)
                    )
                        continue;
                    ValidateReport(report);
                    entries.Add(new CheckHistoryEntry { Report = report, Path = file });
                    known.Add(report.RunId);
                }
                catch (Exception ex)
                {
                    catalog.Errors.Add(System.IO.Path.GetFileName(file) + ": " + ex.Message);
                }
            var children = new HashSet<string>(
                entries.SelectMany(e => e.Report.SectionReports).Select(r => r.RunId)
            );
            catalog.Entries = entries
                .Where(e => !children.Contains(e.Report.RunId))
                .OrderByDescending(e => Time(e.Report.StartedUtc))
                .ToList();
            return catalog;
        }

        static void ValidateReport(CheckReport report)
        {
            if (
                report == null
                || String.IsNullOrEmpty(report.RunId)
                || report.SelectedSections == null
                || report.SelectedFloors == null
                || report.SelectedFloors.Any(f => f == null)
                || report.SectionReports == null
                || report.Remaining == null
                || report.Unverified == null
                || report.Touches == null
                || report.Resolved == null
                || report
                    .Remaining.Concat(report.Unverified)
                    .Concat(report.Touches)
                    .Concat(report.Resolved)
                    .Any(i => i == null)
            )
                throw new InvalidDataException("В записи истории отсутствуют данные результатов.");
            foreach (var section in report.SectionReports)
                ValidateReport(section);
        }

        static DateTimeOffset Time(string value)
        {
            DateTimeOffset time;
            return DateTimeOffset.TryParse(value, out time) ? time : DateTimeOffset.MinValue;
        }
    }
}
