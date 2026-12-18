using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using SectionCheck;

class HistoryAndExclusionsTests
{
    static int checks;

    static void Check(bool pass, string name)
    {
        checks++;
        if (!pass)
            throw new Exception(name);
    }

    static Exclusion Pair(string id)
    {
        return new Exclusion
        {
            Model = "project",
            A = id + "a",
            B = id + "b",
            Section = "1",
            Reason = "Согласовано",
            Author = "Engineer",
        };
    }

    static void Reject(Action action, string name)
    {
        bool rejected = false;
        try
        {
            action();
        }
        catch (InvalidOperationException)
        {
            rejected = true;
        }
        Check(rejected, name);
    }

    static CheckReport Report()
    {
        var r = new CheckReport
        {
            Model = "project",
            Section = "1",
            SelectedSections = new List<string> { "1" },
            StartedUtc = "2026-12-18T10:00:00Z",
            FinishedUtc = "2026-12-18T10:01:00Z",
            Status = "Проверка неполная",
        };
        r.Remaining.Add(
            new Issue
            {
                A = new ElementInfo
                {
                    Key = "1a",
                    Id = 123,
                    System = "В2",
                    Group = "Водопровод",
                },
                B = new ElementInfo
                {
                    Key = "1b",
                    Id = 456,
                    System = "",
                    Group = "Воздуховоды",
                },
                Sections = new[] { "1" },
                Key = Identity.Pair("1a", "1b"),
            }
        );
        return r;
    }

    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            var file = Path.Combine(args[0], new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(file) ? Assembly.LoadFrom(file) : null;
        };
        Run(args[1]);
    }

    static void Run(string folder)
    {
        Directory.CreateDirectory(folder);
        var first = Pair("1");
        var second = Pair("2");
        var draft = new ExclusionDraft(new[] { first });
        Check(!draft.Dirty, "Clean session has no pending prompt");
        draft.Stage(new[] { first, second });
        Check(draft.Dirty && draft.Count == 1, "Adding a pair is staged");
        Check(
            draft.Merge(new[] { first }, false).Count == 2,
            "Pending addition remains visible to window"
        );
        Check(
            draft.Merge(new[] { first, Pair("3") }, true).Count == 3,
            "Independent colleague changes preserved on save"
        );
        draft.Stage(new[] { first });
        Check(!draft.Dirty, "Undo restores clean session");
        draft.Stage(new Exclusion[0]);
        Check(
            draft.Dirty && draft.Merge(new[] { first }, true).Count == 0,
            "Returning an excluded pair is staged"
        );
        var changed = Pair("1");
        changed.Reason = "Changed by colleague";
        Reject(() => draft.Merge(new[] { changed }, true), "Conflicting edit is not overwritten");
        Check(draft.Dirty, "Failed save retains pending decisions");
        var added = new ExclusionDraft(new Exclusion[0]);
        added.Stage(new[] { second });
        Check(
            added.Merge(new[] { second }, true).Count == 1,
            "Identical concurrent decision is safe"
        );
        first.Reason = "Mutated original";
        Check(
            draft.Merge(new Exclusion[0], true).Count == 0,
            "Draft baseline is independent of external references"
        );
        var report = Report();
        Check(
            ElementPresentation.Cell(report.Remaining[0].A).Contains("ID 123")
                && ElementPresentation.Cell(report.Remaining[0].A).Contains("Система: В2"),
            "Cell contains ID and system"
        );
        Check(
            ElementPresentation.Cell(report.Remaining[0].B).Contains("Система не назначена"),
            "Missing system has explicit label"
        );
        Check(ElementPresentation.Cell(null) == "—", "Missing element is safe");
        string oldModel = Identity.ModelKey("project-id", "unsaved:one"),
            newModel = Identity.ModelKey("project-id", "C:/Saved.rvt");
        var old = ProjectExclusionData.Migrate(
            null,
            oldModel,
            new[]
            {
                new Exclusion
                {
                    Model = oldModel,
                    A = oldModel + "|host|a",
                    B = "linked|b",
                    Reason = "accepted",
                },
            }
        );
        var moved = ProjectExclusionData.Rebase(old, "project-id", newModel);
        Check(
            moved.Model == newModel
                && moved.Decisions[0].Pair.A == newModel + "|host|a"
                && moved.Decisions[0].Pair.B == "linked|b",
            "First save and Save As retain pair binding"
        );
        Check(old.Model == oldModel, "Rebasing does not mutate previous snapshot");
        bool rejected = false;
        try
        {
            ProjectExclusionData.Rebase(old, "another-project", newModel);
        }
        catch (InvalidDataException)
        {
            rejected = true;
        }
        Check(rejected, "Unrelated project storage rejected");
        string archive = CheckHistory.Save(report, new[] { Pair("1") }, folder);
        string original = File.ReadAllText(archive);
        report.Remaining[0].A.System = "Changed system";
        var entry = CheckHistory.Read(archive, "project");
        Check(
            entry.Report.Remaining[0].A.System == "В2" && entry.Clashes == 0,
            "History captures result and exclusions independently"
        );
        Check(entry.Status.Contains("неполная"), "Incomplete status retained");
        Check(File.ReadAllText(archive) == original, "Viewing history never rewrites archive");
        bool duplicate = false;
        try
        {
            CheckHistory.Save(report, new Exclusion[0], folder);
        }
        catch (IOException)
        {
            duplicate = true;
        }
        Check(duplicate && File.ReadAllText(archive) == original, "Run cannot overwrite history");
        var cancelled = Report();
        cancelled.Cancelled = true;
        CheckHistory.Save(cancelled, new Exclusion[0], folder);
        Check(
            CheckHistory.List(folder, "project").Entries.Any(e => e.Status.StartsWith("Прервана")),
            "Cancelled runs appear in history"
        );
        var other = Report();
        other.Model = "other";
        CheckHistory.Save(other, new Exclusion[0], folder);
        Check(
            CheckHistory.List(folder, "project").Entries.Count == 2,
            "History belongs only to current project"
        );
        var legacy = Report();
        legacy.RunId = Guid.NewGuid().ToString("N");
        File.WriteAllText(
            Path.Combine(folder, "section-1-" + legacy.RunId + ".json"),
            Json.Write(legacy)
        );
        var legacyEntry = CheckHistory
            .List(folder, "project")
            .Entries.Single(e => e.Report.RunId == legacy.RunId);
        Check(
            !legacyEntry.HasExclusionSnapshot && legacyEntry.Clashes == 1,
            "Legacy reports remain viewable with missing exclusion snapshot explicitly flagged"
        );
        var export = Report();
        export.DisplayScope = "Filtered export";
        File.WriteAllText(
            Path.Combine(folder, "section-1-" + export.RunId + ".json"),
            Json.Write(export)
        );
        Check(
            !CheckHistory.List(folder, "project").Entries.Any(e => e.Report.RunId == export.RunId),
            "Exports do not become extra checks"
        );
        var combined = Report();
        combined.SectionReports.Add(legacy);
        CheckHistory.Save(combined, new Exclusion[0], folder);
        Check(
            !CheckHistory.List(folder, "project").Entries.Any(e => e.Report.RunId == legacy.RunId),
            "Child sections are grouped under original run"
        );
        File.WriteAllText(Path.Combine(folder, "History", "run-corrupt.json"), "invalid");
        var catalog = CheckHistory.List(folder, "project");
        Check(
            catalog.Errors.Count == 1 && catalog.Entries.Count == 3,
            "Corrupt entry does not hide readable history"
        );
        var malformed = Report();
        malformed.SectionReports = null;
        File.WriteAllText(
            Path.Combine(folder, "History", "run-null-lists.json"),
            Json.Write(new CheckHistoryEntry { Report = malformed })
        );
        var brokenLegacy = Report();
        brokenLegacy.Remaining.Add(null);
        File.WriteAllText(Path.Combine(folder, "section-malformed.json"), Json.Write(brokenLegacy));
        catalog = CheckHistory.List(folder, "project");
        Check(
            catalog.Errors.Count == 3 && catalog.Entries.Count == 3,
            "Malformed collections in new and legacy reports cannot hide valid history"
        );
        File.Delete(Path.Combine(folder, "section-malformed.json"));
        ReportRetention.Cleanup(folder, 1, 1, combined.RunId);
        Check(
            File.ReadAllText(archive) == original,
            "Report cleanup cannot delete immutable history snapshots"
        );
        Console.WriteLine("History and exclusion checks passed: " + checks);
    }
}
