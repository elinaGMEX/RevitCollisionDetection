using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SectionCheck
{
    public static class ReportRetention
    {
        // Only matching JSON/HTML pairs created by Reporting.Save are eligible.
        public static int Cleanup(string folder, int maximumRuns, int days, string keepRun)
        {
            if (maximumRuns < 1 || days < 1)
                throw new ArgumentOutOfRangeException();
            int removed = 0;
            using (
                var gate = new FileStream(
                    Path.Combine(folder, ".retention.lock"),
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None
                )
            )
            {
                var files = new DirectoryInfo(folder)
                    .GetFiles("section-*.json")
                    .Where(f =>
                        Regex.IsMatch(f.Name, @"^section-.+-[a-fA-F0-9]{32}.json$")
                        && (f.Attributes & FileAttributes.ReparsePoint) == 0
                    )
                    .OrderByDescending(f => f.LastWriteTimeUtc)
                    .ToArray();
                for (int i = 0; i < files.Length; i++)
                {
                    var file = files[i];
                    if (
                        file.Name.EndsWith(
                            "-" + keepRun + ".json",
                            StringComparison.OrdinalIgnoreCase
                        )
                        || i < maximumRuns
                            && file.LastWriteTimeUtc >= DateTime.UtcNow.AddDays(-days)
                    )
                        continue;
                    var report = Json.Read<CheckReport>(File.ReadAllText(file.FullName));
                    if (
                        report == null
                        || String.IsNullOrEmpty(report.RunId)
                        || !file.Name.EndsWith(
                            "-" + report.RunId + ".json",
                            StringComparison.Ordinal
                        )
                    )
                        continue;
                    string html = Path.ChangeExtension(file.FullName, ".html");
                    if (
                        File.Exists(html)
                        && (File.GetAttributes(html) & FileAttributes.ReparsePoint) == 0
                    )
                        File.Delete(html);
                    File.Delete(file.FullName);
                    removed++;
                }
            }
            return removed;
        }
    }
}
