using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SectionCheck;
using Forms = System.Windows.Forms;
using Settings = SectionCheck.Settings;

namespace HistoryExclusionNativeAudit
{
    public sealed class Driver : IExternalApplication, IExternalEventHandler
    {
        UIControlledApplication controlled;
        ExternalEvent signal;
        string folder,
            config,
            path,
            reports;
        int phase;
        bool pending;
        Document test;
        object controller;
        Forms.Form form;
        Exclusion pair;
        CheckReport report;
        CheckHistoryEntry history;
        readonly List<object> checks = new List<object>();
        DateTime started;
        const BindingFlags Flags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        static readonly Type Controller = typeof(Settings).Assembly.GetType(
            "SectionCheck.CheckController"
        );

        object Call(object target, string method, params object[] values)
        {
            return target.GetType().GetMethod(method, Flags).Invoke(target, values);
        }

        object Field(object target, string name)
        {
            return target.GetType().GetField(name, Flags).GetValue(target);
        }

        bool Property(object target, string name)
        {
            return (bool)target.GetType().GetProperty(name, Flags).GetValue(target, null);
        }

        void Check(bool pass, string name)
        {
            checks.Add(new { Name = name, Pass = pass });
            File.WriteAllText(
                Path.Combine(
                    folder,
                    "checks-"
                        + (File.Exists(Path.Combine(folder, "phase1.json")) ? "2" : "1")
                        + ".json"
                ),
                Json.Write(checks)
            );
            if (!pass)
                throw new InvalidOperationException(name);
        }

        public Result OnStartup(UIControlledApplication app)
        {
            controlled = app;
            folder = Path.GetDirectoryName(GetType().Assembly.Location);
            if (
                !File.Exists(Path.Combine(folder, "request.json"))
                || File.Exists(Path.Combine(folder, "result.json"))
                || File.Exists(Path.Combine(folder, "error.json"))
            )
                return Result.Succeeded;
            config = Path.Combine(folder, "settings.json");
            path = Path.Combine(folder, "standalone.rvt");
            reports = Path.Combine(folder, "Reports");
            started = DateTime.UtcNow;
            app.Idling += Schedule;
            return Result.Succeeded;
        }

        void Schedule(object sender, Autodesk.Revit.UI.Events.IdlingEventArgs args)
        {
            if (pending)
                return;
            if (signal == null)
                signal = ExternalEvent.Create(this);
            pending = true;
            signal.Raise();
        }

        public string GetName()
        {
            return "GMEX isolated history, close dialog and persistence acceptance";
        }

        void Open(UIApplication ui)
        {
            controller = Controller
                .GetMethod("Open", BindingFlags.Static | BindingFlags.Public)
                .Invoke(null, new object[] { ui, config });
            form = (Forms.Form)controller.GetType().GetProperty("Form").GetValue(controller, null);
        }

        Settings Current()
        {
            return (Settings)Call(controller, "ProjectSettings", config);
        }

        void Stage(IEnumerable<Exclusion> pairs)
        {
            var settings = Current();
            settings.Exclusions = pairs.ToList();
            Call(controller, "StageProjectExclusions", settings);
            Call(form, "RefreshProjectExclusions");
        }

        void Shot(string name)
        {
            using (var image = new System.Drawing.Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(
                    image,
                    new System.Drawing.Rectangle(0, 0, form.Width, form.Height)
                );
                image.Save(Path.Combine(folder, name + ".png"));
            }
        }

        static IEnumerable<Forms.Control> Descendants(Forms.Control root)
        {
            foreach (Forms.Control child in root.Controls)
            {
                yield return child;
                foreach (var nested in Descendants(child))
                    yield return nested;
            }
        }

        void CloseWith(string button)
        {
            bool seen = false;
            using (var timer = new Forms.Timer { Interval = 100 })
            {
                timer.Tick += (s, e) =>
                {
                    var dialog = Forms
                        .Application.OpenForms.Cast<Forms.Form>()
                        .FirstOrDefault(f => f.Text == "Сохранить изменения исключений?");
                    if (dialog == null)
                        return;
                    seen = true;
                    timer.Stop();
                    Descendants(dialog)
                        .OfType<Forms.Button>()
                        .Single(b => b.Text == button)
                        .PerformClick();
                };
                timer.Start();
                form.Close();
            }
            Check(seen, "Close confirmation displayed: " + button);
        }

        Exclusion Exclude(string model, string suffix)
        {
            return new Exclusion
            {
                Model = model,
                Section = "1",
                A = model + "|host|" + suffix + "a",
                B = model + "|host|" + suffix + "b",
                Reason = "Согласовано",
                Author = "Native acceptance",
                CreatedUtc = "2026-12-18T10:00:00Z",
            };
        }

        CheckReport Fixture(string model)
        {
            var value = new CheckReport
            {
                Model = model,
                Section = "1",
                SelectedSections = new List<string> { "1" },
                StartedUtc = DateTime.UtcNow.ToString("o"),
                FinishedUtc = DateTime.UtcNow.ToString("o"),
                Status = "Проверка неполная",
                SourceContext = "fixture",
                ScopeConfirmed = true,
            };
            foreach (var x in new[] { pair, Exclude(model, "second") })
                value.Remaining.Add(
                    new Issue
                    {
                        Key = Identity.Pair(x.A, x.B),
                        A = new ElementInfo
                        {
                            Key = x.A,
                            Id = 123,
                            Group = "Водопровод",
                            System =
                                "В2 — длинное название системы водоснабжения с переносом по строкам",
                            Name = "Труба",
                            File = path,
                        },
                        B = new ElementInfo
                        {
                            Key = x.B,
                            Id = 456,
                            Group = "Воздуховоды",
                            System = "",
                            Name = "Воздуховод",
                            File = path,
                        },
                        Sections = new[] { "1" },
                        Floors = new[] { "Уровень 1" },
                    }
                );
            return value;
        }

        public void Execute(UIApplication ui)
        {
            pending = false;
            try
            {
                if (DateTime.UtcNow - started > TimeSpan.FromMinutes(4))
                    throw new TimeoutException("Native fixture timed out");
                if (File.Exists(Path.Combine(folder, "phase1.json")))
                {
                    Restart(ui);
                    return;
                }
                if (phase == 0)
                {
                    Check(
                        ui.ActiveUIDocument == null
                            && !ui.Application.Documents.Cast<Document>().Any(d => !d.IsLinked),
                        "Dedicated new process contains no user project"
                    );
                    var fresh = ui.Application.NewProjectDocument(UnitSystem.Metric);
                    string unsaved = Identity.Model(fresh);
                    var beforeSave = Exclude(unsaved, "initial");
                    var state = ProjectExclusions.Write(
                        fresh,
                        null,
                        ProjectExclusionData.Migrate(null, unsaved, new[] { beforeSave })
                    );
                    fresh.SaveAs(path);
                    string saved = Identity.Model(fresh);
                    var read = ProjectExclusions.Read(fresh);
                    Check(
                        read.Model == saved && read.Decisions[0].Pair.A.StartsWith(saved + "|"),
                        "First save rebases unsaved exclusion identity"
                    );
                    string movedPath = Path.Combine(folder, "save-as.rvt");
                    fresh.SaveAs(movedPath);
                    Check(
                        ProjectExclusions.Read(fresh).Decisions[0].Pair.Model
                            == Identity.Model(fresh),
                        "Save As keeps decisions readable at the new path"
                    );
                    fresh.Close(false);
                    fresh = ui.Application.OpenDocumentFile(path);
                    Check(
                        ProjectExclusions.Read(fresh).Decisions.Count == 1,
                        "Exclusion survives disk save, close and reopen"
                    );
                    fresh.Close(false);
                    test = ui.OpenAndActivateDocument(path).Document;
                    var initial = ProjectExclusions.Read(test);
                    ProjectExclusions.Write(
                        test,
                        initial,
                        ProjectExclusionData.Replace(
                            initial,
                            Identity.Model(test),
                            new Exclusion[0]
                        )
                    );
                    test.Save();
                    Open(ui);
                    pair = Exclude(Identity.Model(test), "ui");
                    report = Fixture(pair.Model);
                    Call(form, "LoadReport", report, null);
                    Stage(new[] { pair });
                    Check(
                        Property(controller, "HasPendingExclusions")
                            && ProjectExclusions.Read(test).Decisions.All(d => !d.Excluded),
                        "Exclusion is staged without modifying saved model"
                    );
                    CloseWith("Отмена");
                    Check(
                        !form.IsDisposed && Property(controller, "HasPendingExclusions"),
                        "Cancel retains window and unsaved pair"
                    );
                    CheckHistory.Save(report, new[] { pair }, reports);
                    history = CheckHistory.List(reports, pair.Model).Entries.Single();
                    CloseWith("Сохранить");
                    phase = 1;
                    return;
                }
                if (phase == 1)
                {
                    if (!form.IsDisposed)
                        return;
                    Check(
                        ProjectExclusions
                            .Read(test)
                            .Decisions.Any(d => d.Excluded && d.Pair.A == pair.A),
                        "Save on close commits excluded pair"
                    );
                    test.Save();
                    Open(ui);
                    Call(form, "LoadReport", report, null);
                    Check(
                        ((IList)Field(form, "allRows")).Count == 1,
                        "Reopened window hides saved pair"
                    );
                    Stage(new Exclusion[0]);
                    var state = ProjectExclusions.Read(test);
                    var remote = Json.Read<Exclusion>(Json.Write(pair));
                    remote.Reason = "Изменено коллегой";
                    ProjectExclusions.Write(
                        test,
                        state,
                        ProjectExclusionData.Replace(state, pair.Model, new[] { remote })
                    );
                    CloseWith("Сохранить");
                    phase = 2;
                    return;
                }
                if (phase == 2)
                {
                    if (Property(controller, "IsBusy"))
                        return;
                    Check(
                        !form.IsDisposed && Property(controller, "HasPendingExclusions"),
                        "Save conflict leaves window open and preserves draft"
                    );
                    Check(
                        ((Forms.Label)Field(form, "status")).Text.Contains("другим пользователем"),
                        "Save failure explains the conflict"
                    );
                    var state = ProjectExclusions.Read(test);
                    ProjectExclusions.Write(
                        test,
                        state,
                        ProjectExclusionData.Replace(state, pair.Model, new[] { pair })
                    );
                    CloseWith("Отмена");
                    Check(
                        Property(controller, "HasPendingExclusions"),
                        "Cancelling failed close retains return decision"
                    );
                    CloseWith("Сохранить");
                    phase = 3;
                    return;
                }
                if (phase == 3)
                {
                    if (!form.IsDisposed)
                        return;
                    Check(
                        ProjectExclusions.Read(test).Decisions.All(d => !d.Excluded),
                        "Returning an excluded pair is saved on close"
                    );
                    test.Save();
                    Open(ui);
                    Call(form, "LoadReport", report, null);
                    Check(
                        ((IList)Field(form, "allRows")).Count == 2,
                        "Returned pair is visible after reopening window"
                    );
                    Call(form, "LoadHistoricalReport", history);
                    Check(
                        ((IList)Field(form, "allRows")).Count == 1,
                        "Opening history uses saved exclusions rather than current list"
                    );
                    var grid = (Forms.DataGridView)Field(form, "grid");
                    Check(
                        grid.Columns[grid.Columns.Count - 1].Name == "Кто_исправляет",
                        "Assignee column is last"
                    );
                    Check(
                        grid.AutoSizeRowsMode == Forms.DataGridViewAutoSizeRowsMode.AllCells,
                        "Long system names use wrapped automatic row heights"
                    );
                    Call(form, "ToggleCategory", 4);
                    Check(
                        grid.Rows.Count == 1,
                        "Historical pair displayed without rerunning geometry"
                    );
                    string a = Convert.ToString(grid.Rows[0].Cells["Первый_элемент"].Value),
                        b = Convert.ToString(grid.Rows[0].Cells["Второй_элемент"].Value);
                    Check(
                        a.Contains("ID 123") && a.Contains("длинное название"),
                        "First element cell shows ID and full system"
                    );
                    Check(
                        b.Contains("ID 456") && b.Contains("Система не назначена"),
                        "Second element cell explicitly labels missing system"
                    );
                    var tooltip = (Forms.DataGridViewCellToolTipTextNeededEventArgs)
                        Activator.CreateInstance(
                            typeof(Forms.DataGridViewCellToolTipTextNeededEventArgs),
                            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                            null,
                            new object[] { 2, 0, "" },
                            null
                        );
                    typeof(Forms.DataGridView)
                        .GetMethod(
                            "OnCellToolTipTextNeeded",
                            BindingFlags.Instance | BindingFlags.NonPublic,
                            null,
                            new[] { typeof(Forms.DataGridViewCellToolTipTextNeededEventArgs) },
                            null
                        )
                        .Invoke(grid, new object[] { tooltip });
                    Check(
                        tooltip.ToolTipText.Contains("длинное название"),
                        "Element tooltip contains complete system name"
                    );
                    foreach (int width in new[] { 680, 1280 })
                    {
                        form.Width = width;
                        Call(form, "ResizeResults");
                        form.PerformLayout();
                        Check(
                            grid.Columns.Cast<Forms.DataGridViewColumn>()
                                .All(c => c.Width >= c.MinimumWidth),
                            "Grid column minimums respected at width " + width
                        );
                        Shot("history-" + width);
                    }
                    Check(
                        ((Forms.Label)Field(form, "status")).Text.Contains("могла измениться"),
                        "Historical view warns geometry may have changed"
                    );
                    form.GetType().GetField("AllowClose", Flags).SetValue(form, true);
                    form.Close();
                    Sync(ui);
                    test.Save();
                    File.WriteAllText(
                        Path.Combine(folder, "phase1.json"),
                        Json.Write(
                            new
                            {
                                Success = true,
                                Checks = checks.Count,
                                Process = System.Diagnostics.Process.GetCurrentProcess().Id,
                                Model = path,
                                History = history.Path,
                            }
                        )
                    );
                    Exit(ui);
                    phase = 4;
                }
            }
            catch (Exception ex)
            {
                controlled.Idling -= Schedule;
                File.WriteAllText(
                    Path.Combine(folder, "error.json"),
                    Json.Write(
                        new
                        {
                            Error = ex.ToString(),
                            Phase = phase,
                            Checks = checks,
                        }
                    )
                );
                if (
                    form != null
                    && !form.IsDisposed
                    && !Property(controller, "HasPendingExclusions")
                )
                {
                    form.GetType().GetField("AllowClose", Flags).SetValue(form, true);
                    form.Close();
                }
                Exit(ui);
            }
        }

        void Sync(UIApplication ui)
        {
            string centralPath = Path.Combine(folder, "central.rvt"),
                localA = Path.Combine(folder, "local-a.rvt"),
                localB = Path.Combine(folder, "local-b.rvt");
            var central = ui.Application.NewProjectDocument(UnitSystem.Metric);
            central.EnableWorksharing("Shared Levels and Grids", "Workset1");
            var save = new SaveAsOptions();
            save.SetWorksharingOptions(new WorksharingSaveAsOptions { SaveAsCentral = true });
            central.SaveAs(centralPath, save);
            central.Close(false);
            var centralModel = ModelPathUtils.ConvertUserVisiblePathToModelPath(centralPath);
            WorksharingUtils.CreateNewLocal(
                centralModel,
                ModelPathUtils.ConvertUserVisiblePathToModelPath(localA)
            );
            var first = ui.Application.OpenDocumentFile(localA);
            string model = Identity.Model(first);
            var one = Exclude(model, "one");
            var two = Exclude(model, "two");
            ProjectExclusions.Write(
                first,
                null,
                ProjectExclusionData.Migrate(null, model, new[] { one, two })
            );
            var sync = new SynchronizeWithCentralOptions
            {
                SaveLocalBefore = true,
                SaveLocalAfter = true,
            };
            sync.SetRelinquishOptions(new RelinquishOptions(true));
            first.SynchronizeWithCentral(new TransactWithCentralOptions(), sync);
            first.Close(false);
            WorksharingUtils.CreateNewLocal(
                centralModel,
                ModelPathUtils.ConvertUserVisiblePathToModelPath(localB)
            );
            var second = ui.Application.OpenDocumentFile(localB);
            var state = ProjectExclusions.Read(second);
            Check(
                state.Decisions.Count(d => d.Excluded) == 2,
                "Second local model receives exclusions through synchronization"
            );
            ProjectExclusions.Write(
                second,
                state,
                ProjectExclusionData.Replace(state, model, new[] { two })
            );
            second.SynchronizeWithCentral(new TransactWithCentralOptions(), sync);
            second.Close(false);
            first = ui.Application.OpenDocumentFile(localA);
            first.ReloadLatest(new ReloadLatestOptions());
            state = ProjectExclusions.Read(first);
            Check(
                state.Decisions.Count(d => d.Excluded) == 1
                    && !state.Decisions.Single(d => d.Pair.A == one.A).Excluded,
                "Returned pair synchronizes back without resurrection"
            );
            first.Close(false);
        }

        void Restart(UIApplication ui)
        {
            controlled.Idling -= Schedule;
            Check(
                !ui.Application.Documents.Cast<Document>().Any(d => !d.IsLinked),
                "Restart uses a new process with no working models"
            );
            var prior = Json.Read<Dictionary<string, object>>(
                File.ReadAllText(Path.Combine(folder, "phase1.json"))
            );
            Check(
                Convert.ToInt32(prior["Process"])
                    != System.Diagnostics.Process.GetCurrentProcess().Id,
                "Verification runs after an actual Revit process restart"
            );
            var reopened = ui.Application.OpenDocumentFile(path);
            var state = ProjectExclusions.Read(reopened);
            Check(
                state.Decisions.All(d => !d.Excluded),
                "Returned standalone exclusion remains returned after restart"
            );
            var catalog = CheckHistory.List(reports, Identity.Model(reopened));
            Check(
                catalog.Entries.Count == 1
                    && catalog.Entries[0].HasExclusionSnapshot
                    && catalog.Entries[0].Clashes == 1,
                "History and its exclusion snapshot survive restart"
            );
            reopened.Close(false);
            var local = ui.Application.OpenDocumentFile(Path.Combine(folder, "local-b.rvt"));
            local.ReloadLatest(new ReloadLatestOptions());
            state = ProjectExclusions.Read(local);
            Check(
                state.Decisions.Count(d => d.Excluded) == 1
                    && state.Decisions.Count(d => !d.Excluded) == 1,
                "Synchronized add and return survive restart"
            );
            local.Close(false);
            File.WriteAllText(
                Path.Combine(folder, "result.json"),
                Json.Write(
                    new
                    {
                        Success = true,
                        Phase1 = prior,
                        RestartChecks = checks,
                        Process = System.Diagnostics.Process.GetCurrentProcess().Id,
                        WorksharedSynchronizationTested = true,
                        RestartTested = true,
                    }
                )
            );
            Exit(ui);
        }

        void Exit(UIApplication ui)
        {
            controlled.Idling -= Schedule;
            ui.PostCommand(RevitCommandId.LookupPostableCommandId(PostableCommand.ExitRevit));
        }

        public Result OnShutdown(UIControlledApplication app)
        {
            app.Idling -= Schedule;
            if (signal != null)
                signal.Dispose();
            return Result.Succeeded;
        }
    }
}
