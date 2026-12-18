using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.UI;
using SectionCheck;
using Settings = SectionCheck.Settings;

public sealed class ReviewNativeAcceptance : IExternalEventHandler
{
    static ExternalEvent signal;
    static ReviewNativeAcceptance instance;
    string[] testedVersions = new string[0],
        runtimeHashes = new string[0];
    string folder;
    readonly List<object> checks = new List<object>();
    Document original;

    void Check(bool pass, string name)
    {
        checks.Add(new { Name = name, Pass = pass });
        if (!pass)
            throw new InvalidOperationException(name);
    }

    public static void Schedule(UIApplication ui, string output)
    {
        instance = new ReviewNativeAcceptance
        {
            folder = output,
            original = ui.ActiveUIDocument.Document,
        };
        Directory.CreateDirectory(output);
        signal = ExternalEvent.Create(instance);
        signal.Raise();
    }

    public string GetName()
    {
        return "SectionCheck isolated review acceptance";
    }

    static Solid Box()
    {
        var loop = new CurveLoop();
        var points = new[]
        {
            new XYZ(0, 0, 0),
            new XYZ(2, 0, 0),
            new XYZ(2, 2, 0),
            new XYZ(0, 2, 0),
        };
        for (int i = 0; i < 4; i++)
            loop.Append(Line.CreateBound(points[i], points[(i + 1) % 4]));
        return GeometryCreationUtilities.CreateExtrusionGeometry(
            new List<CurveLoop> { loop },
            XYZ.BasisZ,
            1
        );
    }

    void CheckClearance(Solid a, Solid b, double expected, string name)
    {
        var method = typeof(Engine)
            .Assembly.GetType("SectionCheck.ExactClearance")
            .GetMethod("TryMinimum", BindingFlags.Static | BindingFlags.Public);
        var args = new object[] { a, b, 0.0, null };
        bool exact = (bool)method.Invoke(null, args);
        Check(exact && Math.Abs((double)args[2] - expected) < 1e-7, name);
    }

    void CheckWorksharing(UIApplication ui)
    {
        string centralFile = Path.Combine(folder, "central.rvt"),
            aFile = Path.Combine(folder, "local-a.rvt"),
            bFile = Path.Combine(folder, "local-b.rvt");
        Document test = null;
        try
        {
            test = ui.Application.NewProjectDocument(UnitSystem.Metric);
            test.EnableWorksharing("Shared Levels and Grids", "Workset1");
            var save = new SaveAsOptions();
            save.SetWorksharingOptions(new WorksharingSaveAsOptions { SaveAsCentral = true });
            test.SaveAs(centralFile, save);
            test.Close(false);
            test = null;
            var central = ModelPathUtils.ConvertUserVisiblePathToModelPath(centralFile);
            WorksharingUtils.CreateNewLocal(
                central,
                ModelPathUtils.ConvertUserVisiblePathToModelPath(aFile)
            );
            test = ui.Application.OpenDocumentFile(aFile);
            string model = Identity.Model(test);
            var pair = new Exclusion
            {
                Model = model,
                A = model + "|host|a",
                B = model + "|host|b",
                Reason = "fixture",
                CreatedUtc = DateTime.UtcNow.ToString("o"),
            };
            int migrated;
            ProjectExclusions.MigrateLegacy(
                test,
                new Settings { Exclusions = new List<Exclusion> { pair } },
                out migrated
            );
            var sync = new SynchronizeWithCentralOptions
            {
                SaveLocalBefore = true,
                SaveLocalAfter = true,
            };
            sync.SetRelinquishOptions(new RelinquishOptions(true));
            test.SynchronizeWithCentral(new TransactWithCentralOptions(), sync);
            test.Close(false);
            test = null;
            WorksharingUtils.CreateNewLocal(
                central,
                ModelPathUtils.ConvertUserVisiblePathToModelPath(bFile)
            );
            test = ui.Application.OpenDocumentFile(bFile);
            Check(Identity.Model(test) == model, "Two working copies use central model identity");
            var state = ProjectExclusions.Read(test);
            Check(
                state.Decisions.Count == 1 && state.Decisions[0].Excluded,
                "Exclusions transfer through native Synchronize with Central"
            );
            ProjectExclusions.Write(
                test,
                state,
                ProjectExclusionData.Replace(state, model, new Exclusion[0])
            );
            test.SynchronizeWithCentral(new TransactWithCentralOptions(), sync);
            test.Close(false);
            test = null;
            test = ui.Application.OpenDocumentFile(aFile);
            test.ReloadLatest(new ReloadLatestOptions());
            Check(
                !ProjectExclusions.Read(test).Decisions[0].Excluded,
                "Returned exclusion synchronizes to first working copy"
            );
        }
        finally
        {
            if (test != null && test.IsValidObject)
            {
                if (ui.ActiveUIDocument != null && ui.ActiveUIDocument.Document.Equals(test))
                    ui.OpenAndActivateDocument(original.PathName);
                test.Close(false);
            }
        }
    }

    public void Execute(UIApplication ui)
    {
        Document a = null,
            b = null;
        bool modifiedBefore = original.IsModified;
        try
        {
            var cube = Box();
            CheckClearance(
                cube,
                SolidUtils.CreateTransformed(cube, Transform.CreateTranslation(new XYZ(4, 0, 0))),
                2,
                "Exact native planar solid clearance"
            );
            var cylinder = typeof(Engine)
                .Assembly.GetType("SectionCheck.Geometry")
                .GetMethod("Cylinder");
            var pipe = (Solid)
                cylinder.Invoke(null, new object[] { XYZ.Zero, XYZ.BasisZ, 1.0, 5.0 });
            var neighbour = (Solid)
                cylinder.Invoke(null, new object[] { new XYZ(5, 0, 0), XYZ.BasisZ, 2.0, 5.0 });
            CheckClearance(pipe, neighbour, 2, "Exact native parallel cylinder clearance");
            var shell = BooleanOperationsUtils.ExecuteBooleanOperation(
                (Solid)cylinder.Invoke(null, new object[] { XYZ.Zero, XYZ.BasisZ, 2.0, 5.0 }),
                pipe,
                BooleanOperationsType.Difference
            );
            var inside = (Solid)
                cylinder.Invoke(null, new object[] { XYZ.Zero, XYZ.BasisZ, .5, 5.0 });
            CheckClearance(shell, inside, .5, "Exact native hollow pipe clearance");
            var self = Engine.SelfTest();
            Check(self.Contains("\"Failures\":[]"), "Active geometry self-test");
            checks.Add(new { Geometry = self });
            a = ui.Application.NewProjectDocument(UnitSystem.Metric);
            string first = Path.Combine(folder, "model-a.rvt");
            a.SaveAs(first);
            string identity = Identity.Model(a);
            var pair = new Exclusion
            {
                Model = identity,
                A = identity + "|host|a",
                B = identity + "|host|b",
                Section = "1",
                Reason = "fixture",
                CreatedUtc = DateTime.UtcNow.ToString("o"),
            };
            int migrated;
            var state = ProjectExclusions.MigrateLegacy(
                a,
                new Settings { Exclusions = new List<Exclusion> { pair } },
                out migrated
            );
            Check(migrated == 1, "Write exclusions in temporary project");
            using (var transaction = new Transaction(a, "Duplicate storage fixture"))
            {
                transaction.Start();
                var duplicate = DataStorage.Create(a);
                var entity = new Entity(Schema.Lookup(ProjectExclusions.SchemaId));
                var next = Json.Read<ProjectExclusionState>(Json.Write(state));
                next.Decisions[0].Excluded = false;
                next.Decisions[0].ChangedUtc = DateTime.UtcNow.AddHours(1).ToString("o");
                entity.Set<string>("Payload", Json.Write(next));
                duplicate.SetEntity(entity);
                transaction.Commit();
            }
            state = ProjectExclusions.Read(a);
            Check(
                state.Decisions.Count == 1 && !state.Decisions[0].Excluded,
                "Latest return wins across native DataStorage duplicates"
            );
            state = ProjectExclusions.Write(a, state, state);
            Check(
                new FilteredElementCollector(a)
                    .OfClass(typeof(DataStorage))
                    .WherePasses(new ExtensibleStorageFilter(ProjectExclusions.SchemaId))
                    .Count() == 1,
                "Explicit write consolidates native storages"
            );
            a.Save();
            a.Close(false);
            a = null;
            a = ui.Application.OpenDocumentFile(first);
            Check(
                ProjectExclusions.Read(a).Decisions.Count == 1,
                "Shared decisions survive save and reopen"
            );
            string second = Path.Combine(folder, "model-b.rvt");
            a.SaveAs(second);
            Check(Identity.Model(a) != identity, "Native Save As separates model keys");
            state = ProjectExclusions.Read(a);
            Check(
                state.Model == Identity.Model(a)
                    && state.Decisions[0].Pair.A.StartsWith(state.Model + "|"),
                "Stored host keys migrate after native Save As"
            );
            a.Save();
            a.Close(false);
            a = null;
            a = ui.Application.OpenDocumentFile(first);
            b = ui.Application.OpenDocumentFile(second);
            Check(
                Identity.Model(a) != Identity.Model(b),
                "Two copies retain distinct identities when both open"
            );
            a.Close(false);
            a = null;
            b.Close(false);
            b = null;
            var active = ui.OpenAndActivateDocument(first);
            a = active.Document;
            bool before = a.IsModified;
            RuntimeEntry.Open(ui, null);
            Check(a.IsModified == before, "Open(null) does not write test project");
            var controller = typeof(Engine).Assembly.GetType("SectionCheck.CheckController");
            var sessions = controller.GetProperty(
                "SessionCount",
                BindingFlags.Static | BindingFlags.Public
            );
            Check(
                (int)sessions.GetValue(null, null) == 1,
                "Installer entry opens a single session"
            );
            ui.OpenAndActivateDocument(original.PathName);
            a.Close(false);
            a = null;
            Check(
                (int)sessions.GetValue(null, null) == 0,
                "DocumentClosing releases session while another document is active"
            );
            CheckWorksharing(ui);
            testedVersions = File.ReadAllLines(Path.Combine(folder, "versions.txt"))
                .Where(v => !String.IsNullOrWhiteSpace(v))
                .ToArray();
            var store = new SectionCheck.Updates.UpdateStore(
                Path.Combine(folder, "isolated-loader")
            );
            string feed = File.ReadAllText(Path.Combine(folder, "feed.txt")).Trim();
            foreach (string id in testedVersions)
                store.Stage(Path.Combine(feed, id));
            var updateState = store.Read();
            updateState.Channel = "DEV";
            updateState.Current = testedVersions[0];
            store.Save(updateState);
            var manager = new SectionCheck.Updates.UpdateManager(store);
            manager.Start();
            var modules = new HashSet<Guid>();
            a = ui.OpenAndActivateDocument(first).Document;
            foreach (string id in testedVersions)
            {
                var previous = manager.Current;
                if (previous.Manifest.Id != id)
                    manager.Activate(id, true, () =>
                        !ui.Application.Documents.Cast<Document>().Any(d => d.IsModifiable)
                    );
                if (previous != manager.Current)
                    Check(
                        (int)
                            new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<
                                Dictionary<string, object>
                            >((string)previous.Call("Diagnostics"))["Sessions"] == 0,
                        "Previous runtime releases sessions " + id
                    );
                manager.Current.Call("Open", ui, Path.Combine(folder, "settings.json"));
                var diagnostics =
                    new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<
                        Dictionary<string, object>
                    >((string)manager.Current.Call("Diagnostics"));
                Check((int)diagnostics["Sessions"] == 1, "One active native session " + id);
                modules.Add(manager.Current.Assembly.ManifestModule.ModuleVersionId);
            }
            runtimeHashes = testedVersions.Select(id => store.Get(id).Sha256).ToArray();
            Check(
                modules.Count == 5 && runtimeHashes.Distinct().Count() == 5,
                "Five distinct signed runtimes execute in Revit"
            );
            manager.Rollback(() => true);
            Check(
                manager.Current.Manifest.Id == testedVersions[3],
                "Native rollback uses previous runtime"
            );
            manager.Current.Call("Stop");
            ui.OpenAndActivateDocument(original.PathName);
            a.Close(false);
            a = null;
            Check(
                original.IsModified == modifiedBefore,
                "Working project modification state is unchanged"
            );
            File.WriteAllText(
                Path.Combine(folder, "result.json"),
                Json.Write(
                    new
                    {
                        Success = true,
                        Checks = checks,
                        Versions = testedVersions,
                        RuntimeHashes = runtimeHashes,
                        WorkingModelUntouched = true,
                        WorksharedSynchronizationTested = true,
                        SeparateWindowsUsersTested = false,
                        SourceFingerprint = File.ReadAllText(
                                Path.Combine(folder, "source-fingerprint.txt")
                            )
                            .Trim(),
                        RuntimeMvid = typeof(Engine).Assembly.ManifestModule.ModuleVersionId.ToString(),
                    }
                )
            );
        }
        catch (Exception ex)
        {
            File.WriteAllText(
                Path.Combine(folder, "error.json"),
                Json.Write(
                    new
                    {
                        Success = false,
                        Error = ex.ToString(),
                        Checks = checks,
                    }
                )
            );
        }
        finally
        {
            try
            {
                if (ui.ActiveUIDocument == null || !ui.ActiveUIDocument.Document.Equals(original))
                    ui.OpenAndActivateDocument(original.PathName);
            }
            catch (Exception ex)
            {
                File.AppendAllText(Path.Combine(folder, "cleanup.txt"), ex.ToString());
            }
            foreach (var test in new[] { a, b })
                if (test != null && test.IsValidObject && !test.Equals(original))
                    try
                    {
                        test.Close(false);
                    }
                    catch (Exception ex)
                    {
                        File.AppendAllText(Path.Combine(folder, "cleanup.txt"), ex.ToString());
                    }
        }
    }
}
