using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.UI;
using SectionCheck;
using Settings = SectionCheck.Settings;

[assembly: System.Reflection.AssemblyCompany("GMEX")]

namespace ProjectExclusionNativeAudit
{
    public sealed class Driver : IExternalApplication, IExternalEventHandler
    {
        ExternalEvent signal;
        UIControlledApplication controlled;
        string folder;
        readonly List<object> checks = new List<object>();

        void Check(bool pass, string name)
        {
            checks.Add(new { Name = name, Pass = pass });
            if (!pass)
                throw new InvalidOperationException(name);
        }

        public Result OnStartup(UIControlledApplication application)
        {
            controlled = application;
            folder = Path.GetDirectoryName(GetType().Assembly.Location);
            if (!File.Exists(Path.Combine(folder, "result.json")))
                application.Idling += Schedule;
            return Result.Succeeded;
        }

        void Run(object sender, Autodesk.Revit.UI.Events.IdlingEventArgs args)
        {
            var ui = sender as UIApplication;
            if (ui == null)
                return;
            Document test = null;
            string path = Path.Combine(folder, "shared-exclusions-test.rvt");
            try
            {
                // Unsubscribe before doing any UI operation; never touch a user's open project.

                Check(
                    ui.ActiveUIDocument == null
                        && !ui.Application.Documents.Cast<Document>().Any(d => !d.IsLinked),
                    "Dedicated test process has no working model"
                );
                test = ui.Application.NewProjectDocument(UnitSystem.Metric);
                string model = Identity.Model(test);
                var first = new Exclusion
                {
                    Model = model,
                    Section = "1",
                    A = "stable-linked-element-a",
                    B = "stable-linked-element-b",
                    Reason = "design approved",
                    Author = "Engineer A",
                    CreatedUtc = DateTime.UtcNow.ToString("o"),
                };
                var second = new Exclusion
                {
                    Model = model,
                    Section = "2",
                    A = "stable-linked-element-c",
                    B = "stable-linked-element-d",
                    Reason = "second decision",
                    Author = "Engineer A",
                };
                var original = new Settings();
                original.Exclusions.AddRange(new[] { first, second });
                int migrated;
                var state = ProjectExclusions.MigrateLegacy(test, original, out migrated);
                Check(
                    migrated == 2 && state.Decisions.Count == 2,
                    "Legacy exclusions move into Revit DataStorage"
                );
                Check(
                    new FilteredElementCollector(test)
                        .OfClass(typeof(DataStorage))
                        .WherePasses(new ExtensibleStorageFilter(ProjectExclusions.SchemaId))
                        .Count() == 1,
                    "Exactly one shared storage element exists"
                );
                test.SaveAs(path);
                test.Close(false);
                test = ui.Application.OpenDocumentFile(path);
                model = Identity.Model(test);
                state = ProjectExclusions.Read(test);
                first = state.Decisions.First(d => d.Pair.Section == "1").Pair;
                second = state.Decisions.First(d => d.Pair.Section == "2").Pair;
                var colleague = new Settings();
                ProjectExclusions.Apply(test, colleague);
                Check(
                    colleague.Exclusions.Count == 2,
                    "Fresh colleague with empty local settings reads saved project exclusions"
                );
                Check(
                    colleague.Exclusions.All(e => e.Author == "Engineer A"),
                    "Author survives native save and reopen"
                );
                var report = new CheckReport
                {
                    Model = model,
                    Section = "1",
                    SourceContext = "different computer context",
                };
                var issue = new Issue
                {
                    A = new ElementInfo { Key = first.A },
                    B = new ElementInfo { Key = first.B },
                    Sections = new[] { "1" },
                };
                Check(
                    UxExclusions.Hides(report, issue, colleague.Exclusions),
                    "Excluded collision is absent for the colleague"
                );
                Check(
                    ExclusionRules
                        .Pairs(colleague.Exclusions, model, "1")
                        .Contains(Identity.Pair(first.A, first.B)),
                    "Calculation and list agree on the shared excluded pair"
                );
                state = ProjectExclusions.Read(test);
                var stale = ProjectExclusions.Read(test);
                state = ProjectExclusions.Write(
                    test,
                    state,
                    ProjectExclusionData.Replace(state, model, new[] { second })
                );
                Check(
                    !ProjectExclusions
                        .Read(test)
                        .Decisions.Single(d => d.Pair.A == first.A)
                        .Excluded,
                    "Returning a pair is stored as a shared decision"
                );
                bool conflict = false;
                try
                {
                    ProjectExclusions.Write(
                        test,
                        stale,
                        ProjectExclusionData.Replace(stale, model, new[] { first, second })
                    );
                }
                catch (InvalidOperationException)
                {
                    conflict = true;
                }
                Check(conflict, "Stale writer cannot overwrite a newer shared decision");
                string before = Json.Write(ProjectExclusions.Read(test));
                using (var transaction = new Transaction(test, "Rollback fixture"))
                {
                    transaction.Start();
                    ProjectExclusions.Write(
                        test,
                        state,
                        ProjectExclusionData.Replace(state, model, new[] { first, second })
                    );
                    transaction.RollBack();
                }
                Check(
                    Json.Write(ProjectExclusions.Read(test)) == before,
                    "Outer rollback cannot leave a partial exclusion change"
                );
                test.Save();
                test.Close(false);
                test = ui.Application.OpenDocumentFile(path);
                state = ProjectExclusions.MigrateLegacy(test, original, out migrated);
                Check(
                    migrated == 0,
                    "Old local records do not resurrect a colleague's returned pair after reopen"
                );
                colleague = new Settings();
                ProjectExclusions.Apply(test, colleague);
                Check(
                    colleague.Exclusions.Count == 1 && colleague.Exclusions[0].A == second.A,
                    "Only the remaining active exclusion is shared"
                );
                Check(
                    !UxExclusions.Hides(report, issue, colleague.Exclusions),
                    "Returned pair is visible in calculation again"
                );
                bool modified = test.IsModified;
                ProjectExclusions.Read(test);
                ProjectExclusions.Apply(test, new Settings());
                Check(
                    test.IsModified == modified,
                    "Reading shared exclusions does not modify the model"
                );
                using (var transaction = new Transaction(test, "Duplicate fixture"))
                {
                    transaction.Start();
                    var duplicate = DataStorage.Create(test);
                    duplicate.SetEntity(
                        new FilteredElementCollector(test)
                            .OfClass(typeof(DataStorage))
                            .WherePasses(new ExtensibleStorageFilter(ProjectExclusions.SchemaId))
                            .Cast<DataStorage>()
                            .First(d => d.Id != duplicate.Id)
                            .GetEntity(Schema.Lookup(ProjectExclusions.SchemaId))
                    );
                    var merged = ProjectExclusions.Read(test);
                    Check(
                        merged.Decisions.Count == state.Decisions.Count,
                        "Duplicate native storages merge without losing decisions"
                    );
                    transaction.RollBack();
                }
                test.Close(false);
                test = null;
                // Only new fixtures in this folder are used as a central model and two local files.
                string centralPath = Path.Combine(folder, "fixture-central.rvt"),
                    localAPath = Path.Combine(folder, "fixture-local-A.rvt"),
                    localBPath = Path.Combine(folder, "fixture-local-B.rvt");
                var central = ui.Application.NewProjectDocument(UnitSystem.Metric);
                central.EnableWorksharing("Shared Levels and Grids", "Workset1");
                var save = new SaveAsOptions();
                save.SetWorksharingOptions(new WorksharingSaveAsOptions { SaveAsCentral = true });
                central.SaveAs(centralPath, save);
                central.Close(false);
                var centralModel = ModelPathUtils.ConvertUserVisiblePathToModelPath(centralPath);
                WorksharingUtils.CreateNewLocal(
                    centralModel,
                    ModelPathUtils.ConvertUserVisiblePathToModelPath(localAPath)
                );
                var local = ui.Application.OpenDocumentFile(localAPath);
                string sharedModel = Identity.Model(local);
                var sharedPair = new Exclusion
                {
                    Model = sharedModel,
                    Section = "1",
                    A = "linked-pipe-a",
                    B = "linked-duct-b",
                    Reason = "accepted by project team",
                    Author = "Engineer A",
                };
                var localSettings = new Settings();
                localSettings.Exclusions.Add(sharedPair);
                ProjectExclusions.MigrateLegacy(local, localSettings, out migrated);
                var sync = new SynchronizeWithCentralOptions
                {
                    SaveLocalBefore = true,
                    SaveLocalAfter = true,
                };
                sync.SetRelinquishOptions(new RelinquishOptions(true));
                local.SynchronizeWithCentral(new TransactWithCentralOptions(), sync);
                local.Close(false);
                WorksharingUtils.CreateNewLocal(
                    centralModel,
                    ModelPathUtils.ConvertUserVisiblePathToModelPath(localBPath)
                );
                local = ui.Application.OpenDocumentFile(localBPath);
                var colleagueSettings = new Settings();
                ProjectExclusions.Apply(local, colleagueSettings);
                Check(
                    colleagueSettings.Exclusions.Count == 1,
                    "Second local model with empty settings receives exclusions through Synchronize with Central"
                );
                var sharedReport = new CheckReport { Model = sharedModel, Section = "1" };
                var sharedIssue = new Issue
                {
                    A = new ElementInfo { Key = sharedPair.A },
                    B = new ElementInfo { Key = sharedPair.B },
                    Sections = new[] { "1" },
                };
                Check(
                    UxExclusions.Hides(sharedReport, sharedIssue, colleagueSettings.Exclusions),
                    "Colleague collision list suppresses the synchronized pair"
                );
                var sharedState = ProjectExclusions.Read(local);
                ProjectExclusions.Write(
                    local,
                    sharedState,
                    ProjectExclusionData.Replace(sharedState, sharedModel, new Exclusion[0])
                );
                local.SynchronizeWithCentral(new TransactWithCentralOptions(), sync);
                local.Close(false);
                local = ui.Application.OpenDocumentFile(localAPath);
                local.ReloadLatest(new ReloadLatestOptions());
                ProjectExclusions.MigrateLegacy(local, localSettings, out migrated);
                var returned = new Settings();
                ProjectExclusions.Apply(local, returned);
                Check(
                    migrated == 0 && returned.Exclusions.Count == 0,
                    "Returning a pair synchronizes back to the first local model and stale settings cannot resurrect it"
                );
                if (ui.ActiveUIDocument == null || !ui.ActiveUIDocument.Document.Equals(local))
                    local.Close(false);
                File.WriteAllText(
                    Path.Combine(folder, "result.json"),
                    Json.Write(
                        new
                        {
                            Success = true,
                            Checks = checks.Count,
                            Details = checks,
                            Process = System.Diagnostics.Process.GetCurrentProcess().Id,
                            Model = path,
                            WorksharedSynchronizationTested = true,
                            SeparateWindowsUsersTested = false,
                            Central = centralPath,
                            LocalA = localAPath,
                            LocalB = localBPath,
                        }
                    )
                );
            }
            catch (Exception ex)
            {
                File.WriteAllText(
                    Path.Combine(folder, "error.json"),
                    Json.Write(new { Error = ex.ToString(), Checks = checks })
                );
            }
        }

        void Schedule(object sender, Autodesk.Revit.UI.Events.IdlingEventArgs args)
        {
            controlled.Idling -= Schedule;
            signal = ExternalEvent.Create(this);
            signal.Raise();
        }

        public void Execute(UIApplication ui)
        {
            Run(ui, null);
        }

        public string GetName()
        {
            return "GMEX isolated project exclusion persistence tests";
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            application.Idling -= Schedule;
            if (signal != null)
                signal.Dispose();
            return Result.Succeeded;
        }
    }
}
