using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SectionCheck.Loader;
using SectionCheck.Updates;
using Forms = System.Windows.Forms;

namespace UpdateNativeAcceptance
{
    public sealed class Request
    {
        public string Output,
            Feed,
            SourceFingerprint,
            WorkingPath;
        public string[] Ids;
    }

    public sealed class Driver : IExternalApplication
    {
        FileStream harnessLock;
        Request request;
        UIControlledApplication controlled;
        Document document;
        bool beforeModified;
        int changes,
            index = -1,
            phase,
            rollbacks;
        bool executing;
        string waiting,
            settingsHash;
        RuntimeHandle previous;
        long memoryBefore,
            privateBefore;
        readonly List<object> checks = new List<object>();
        readonly List<object> samples = new List<object>();
        readonly HashSet<Guid> modules = new HashSet<Guid>();

        public Result OnStartup(UIControlledApplication app)
        {
            controlled = app;
            string path = Path.Combine(
                Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location),
                "native-test.json"
            );
            if (
                !File.Exists(path)
                || File.Exists(Path.Combine(Path.GetDirectoryName(path), "done.json"))
            )
                return Result.Succeeded;
            try
            {
                harnessLock = new FileStream(
                    Path.Combine(Path.GetDirectoryName(path), "native-run.lock"),
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None
                );
            }
            catch (IOException)
            {
                return Result.Succeeded;
            }
            request = UpdateJson.Read<Request>(path);
            Directory.CreateDirectory(request.Output);
            app.Idling += Idle;
            app.Idling += PromoteIdle;
            app.ControlledApplication.DocumentChanged += Changed;
            return Result.Succeeded;
        }

        void Changed(object sender, Autodesk.Revit.DB.Events.DocumentChangedEventArgs e)
        {
            if (document != null && e.GetDocument().Equals(document))
                changes++;
        }

        void Save(string name, object data)
        {
            File.WriteAllText(
                Path.Combine(request.Output, name),
                new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(data)
            );
        }

        void Check(string name, bool pass, object actual)
        {
            checks.Add(
                new
                {
                    Name = name,
                    Pass = pass,
                    Actual = actual,
                }
            );
            Save("checks.json", checks);
            if (!pass)
                throw new Exception(name);
        }

        void Shot(Forms.Form form, string name)
        {
            Forms.Application.DoEvents();
            using (var image = new System.Drawing.Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(
                    image,
                    new System.Drawing.Rectangle(0, 0, form.Width, form.Height)
                );
                image.Save(
                    Path.Combine(request.Output, name + ".png"),
                    System.Drawing.Imaging.ImageFormat.Png
                );
            }
        }

        void Idle(object sender, Autodesk.Revit.UI.Events.IdlingEventArgs args)
        {
            if (executing)
                return;
            executing = true;
            try
            {
                var ui = sender as UIApplication;
                var host = App.Instance;
                if (ui == null || host == null)
                    return;
                var manager = host.Manager;
                if (phase == 0)
                {
                    Check(
                        "Native test uses a fresh session without an open working model",
                        ui.ActiveUIDocument == null,
                        ui.ActiveUIDocument == null ? null : ui.ActiveUIDocument.Document.Title
                    );
                    string model = Path.Combine(request.Output, "update-test-model.rvt");
                    var fresh = ui.Application.NewProjectDocument(UnitSystem.Metric);
                    fresh.SaveAs(model);
                    fresh.Close(false);
                    document = ui.OpenAndActivateDocument(model).Document;
                    beforeModified = document.IsModified;
                    foreach (string id in request.Ids)
                        manager.Store.Stage(Path.Combine(request.Feed, id));
                    var state = manager.Store.Read();
                    state.Channel = "DEV";
                    state.AutoDev = false;
                    state.Feed = request.Feed;
                    manager.Store.Save(state);
                    settingsHash = UpdateJson.Hash(Path.Combine(host.Root, "settings.json"));
                    host.Open(ui);
                    var entry = manager.Current.Assembly.GetType("SectionCheck.CheckController");
                    var sessions = (System.Collections.IDictionary)
                        entry
                            .GetField("sessions", BindingFlags.NonPublic | BindingFlags.Static)
                            .GetValue(null);
                    var controller = sessions[document];
                    var submit = entry.GetMethod("Submit");
                    submit.Invoke(controller, new object[] { new Action<UIApplication>(u => { }) });
                    bool busyRejected = false;
                    try
                    {
                        manager.Activate(request.Ids[0], true, () => App.Safe(ui));
                    }
                    catch (InvalidOperationException)
                    {
                        busyRejected = true;
                    }
                    Check(
                        "Real pending plugin command blocks update",
                        busyRejected && manager.Current.Busy,
                        manager.Current.Call("Diagnostics")
                    );
                    phase = 1;
                    return;
                }
                if (phase == 1)
                {
                    if (manager.Current.Busy)
                        return;
                    using (
                        var transaction = new Transaction(
                            document,
                            "Update acceptance: rollback only"
                        )
                    )
                    {
                        transaction.Start();
                        bool rejected = false;
                        try
                        {
                            manager.Activate(request.Ids[0], true, () => App.Safe(ui));
                        }
                        catch (InvalidOperationException)
                        {
                            rejected = true;
                        }
                        Check(
                            "Active native Revit transaction blocks update",
                            rejected && !App.Safe(ui),
                            document.IsModifiable
                        );
                        transaction.RollBack();
                    }
                    phase = 2;
                    return;
                }
                if (phase == 2)
                {
                    if (waiting != null)
                    {
                        if (manager.Current.Manifest.Id != waiting)
                            return;
                        Check(
                            "Previous runtime released windows/events",
                            (string)previous.Call("Diagnostics") != null
                                && DiagnosticsClean(previous),
                            previous.Call("Diagnostics")
                        );
                        waiting = null;
                        host.Open(ui);
                        Forms.Application.DoEvents();
                        var current = manager.Current;
                        modules.Add(current.Assembly.ManifestModule.ModuleVersionId);
                        var metadata = UpdateJson.Read<Dictionary<string, object>>(
                            Path.Combine(manager.Store.Folder(current.Manifest.Id), "update.json")
                        );
                        Check(
                            "Source fingerprint matches tested snapshot " + index,
                            (string)metadata["SourceFingerprint"] == request.SourceFingerprint,
                            metadata["SourceFingerprint"]
                        );
                        Check(
                            "Real runtime build ID " + index,
                            (string)current.Call("Probe") == request.Ids[index],
                            current.Call("Diagnostics")
                        );
                        var geometry = (string)
                            current
                                .Assembly.GetType("SectionCheck.Engine")
                                .GetMethod("SelfTest")
                                .Invoke(null, null);
                        var parsed = new JavaScriptSerializer().Deserialize<
                            Dictionary<string, object>
                        >(geometry);
                        Check(
                            "Native geometry code executes in new assembly " + index,
                            Convert.ToInt32(parsed["Passed"]) == Convert.ToInt32(parsed["Checks"]),
                            geometry
                        );
                        var regression = (string)
                            current
                                .Assembly.GetType("SectionCheck.Engine")
                                .GetMethod("GeometryRegressionTests")
                                .Invoke(null, new object[] { document });
                        var regressionData = new JavaScriptSerializer().Deserialize<
                            Dictionary<string, object>
                        >(regression);
                        Check(
                            "Native Solid and resolved-history regressions " + index,
                            Convert.ToInt32(regressionData["Passed"])
                                == Convert.ToInt32(regressionData["Checks"]),
                            regression
                        );
                        Check(
                            "Only one coordination button exists " + index,
                            ui.GetRibbonPanels()
                                .SelectMany(p => p.GetItems())
                                .Count(i => i.Name == "SectionCheck") == 1,
                            null
                        );
                        Check(
                            "Only one update button exists " + index,
                            ui.GetRibbonPanels()
                                .SelectMany(p => p.GetItems())
                                .Count(i => i.Name == "SectionCheckUpdates") == 1,
                            null
                        );
                        var forms = Forms
                            .Application.OpenForms.Cast<Forms.Form>()
                            .Where(f => f.GetType().Assembly == current.Assembly)
                            .ToArray();
                        Check(
                            "Only one active runtime window " + index,
                            forms.Length == 1,
                            forms.Length
                        );
                        if (index == request.Ids.Length - 1)
                        {
                            TestSelectors(forms[0]);
                            TestComparisons(current);
                        }
                        Shot(forms[0], "runtime-" + (index + 1));
                        samples.Add(
                            new
                            {
                                Build = current.Manifest.Id,
                                Process = Process.GetCurrentProcess().Id,
                                Mvid = current.Assembly.ManifestModule.ModuleVersionId,
                                Managed = GC.GetTotalMemory(true),
                                PrivateBytes = Process.GetCurrentProcess().PrivateMemorySize64,
                                Loaded = manager.LoadedCount,
                                Diagnostics = current.Call("Diagnostics"),
                            }
                        );
                        Save("samples.json", samples);
                    }
                    if (index + 1 < request.Ids.Length)
                    {
                        previous = manager.Current;
                        waiting = request.Ids[++index];
                        host.Request(waiting, false);
                        return;
                    }
                    Check(
                        "Five distinct business assemblies in one Revit process",
                        modules.Count >= 5,
                        modules.Count
                    );
                    memoryBefore = GC.GetTotalMemory(true);
                    privateBefore = Process.GetCurrentProcess().PrivateMemorySize64;
                    phase = 3;
                    previous = manager.Current;
                    host.Request(null, true);
                    return;
                }
                if (phase == 3)
                {
                    if (manager.Current == previous)
                        return;
                    Check(
                        "Rollback cleans previous resources " + rollbacks,
                        DiagnosticsClean(previous),
                        previous.Call("Diagnostics")
                    );
                    host.Open(ui);
                    rollbacks++;
                    if (rollbacks < 20)
                    {
                        previous = manager.Current;
                        host.Request(null, true);
                        return;
                    }
                    long managed = GC.GetTotalMemory(true) - memoryBefore,
                        privateGrowth =
                            Process.GetCurrentProcess().PrivateMemorySize64 - privateBefore;
                    Check(
                        "Cached rollback does not load more assemblies",
                        manager.LoadedCount == request.Ids.Length + 1,
                        manager.LoadedCount
                    );
                    Check(
                        "Managed memory after twenty rollbacks is bounded",
                        managed < 32L * 1024 * 1024,
                        managed
                    );
                    Check(
                        "Private memory after twenty rollbacks is bounded",
                        privateGrowth < 96L * 1024 * 1024,
                        privateGrowth
                    );
                    Check(
                        "Model has no committed changes",
                        changes == 0 && document.IsModified == beforeModified,
                        new { Changes = changes, Modified = document.IsModified }
                    );
                    Check(
                        "User settings preserved",
                        settingsHash == UpdateJson.Hash(Path.Combine(host.Root, "settings.json")),
                        null
                    );
                    manager.Current.Call("Stop");
                    Check(
                        "Final runtime cleanup",
                        DiagnosticsClean(manager.Current),
                        manager.Current.Call("Diagnostics")
                    );
                    manager.Current.Call("Configure", new Action(host.ShowUpdates));
                    host.ShowUpdates();
                    var window = Forms
                        .Application.OpenForms.Cast<Forms.Form>()
                        .Single(f => f.GetType().FullName == "SectionCheck.Loader.UpdateWindow");
                    Shot(window, "updates-window");
                    Save(
                        "result.json",
                        new
                        {
                            Success = true,
                            Checks = checks.Count,
                            Versions = request.Ids,
                            SourceFingerprint = request.SourceFingerprint,
                            RuntimeHashes = request
                                .Ids.Select(id => manager.Store.Get(id).Sha256)
                                .ToArray(),
                            Process = Process.GetCurrentProcess().Id,
                            Loaded = manager.LoadedCount,
                            ManagedRollbackGrowth = managed,
                            PrivateRollbackGrowth = privateGrowth,
                            Model = document.PathName,
                            SettingsPreserved = true,
                        }
                    );
                    Finish(true);
                }
            }
            catch (Exception ex)
            {
                Save(
                    "error.json",
                    new
                    {
                        Error = ex.ToString(),
                        Phase = phase,
                        Index = index,
                    }
                );
                Finish(false);
            }
            finally
            {
                executing = false;
            }
        }

        void TestSelectors(Forms.Form form)
        {
            var resultGrid = (Forms.DataGridView)
                form.GetType()
                    .GetField("grid", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(form);
            var ownerColumn =
                resultGrid.Columns["Кто_исправляет"] as Forms.DataGridViewComboBoxColumn;
            Check(
                "Responsible department is an editable dropdown",
                !resultGrid.ReadOnly
                    && ownerColumn != null
                    && !ownerColumn.ReadOnly
                    && ((string[])ownerColumn.DataSource).SequenceEqual(
                        new[] { "", "ВК", "ОВ", "ЭО" }
                    ),
                null
            );
            Check(
                "Collision number binds to pair identity, not row position",
                resultGrid.Columns["Номер"].DataPropertyName == "Номер"
                    && resultGrid.Columns["Номер"].ReadOnly,
                null
            );
            Check(
                "Geometry evidence columns remain read only",
                new[] { "Результат_проверки", "Первый_элемент", "Второй_элемент" }.All(name =>
                    resultGrid.Columns[name].ReadOnly
                ),
                null
            );
            var type = form.GetType();
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var primarySection = (Forms.ComboBox)type.GetField("section", flags).GetValue(form);
            primarySection.Text = "1";
            type.GetMethod("AddSection", flags)
                .Invoke(form, new object[] { null, EventArgs.Empty });
            var sections = (Forms.FlowLayoutPanel)
                type.GetField("sectionTags", flags).GetValue(form);
            var sectionBox = sections.Controls[0].Controls.OfType<Forms.ComboBox>().Single();
            sectionBox.Text = "2";
            type.GetMethod("AddFloor", flags).Invoke(form, new object[] { null, EventArgs.Empty });
            var floors = (Forms.FlowLayoutPanel)type.GetField("floorTags", flags).GetValue(form);
            var floorBox = floors.Controls[0].Controls.OfType<Forms.ComboBox>().Single();
            var primaryFloor = (Forms.ComboBox)type.GetField("floorList", flags).GetValue(form);
            if (floorBox.Items.Count > 0)
                floorBox.SelectedIndex = 0;
            Forms.Application.DoEvents();
            Check(
                "Additional section dropdown appears below main section",
                sectionBox.PointToScreen(System.Drawing.Point.Empty).Y
                    > primarySection.PointToScreen(System.Drawing.Point.Empty).Y,
                sectionBox.Bounds.ToString()
            );
            Check(
                "Additional floor dropdown appears below main floor",
                floorBox.PointToScreen(System.Drawing.Point.Empty).Y
                    > primaryFloor.PointToScreen(System.Drawing.Point.Empty).Y,
                floorBox.Bounds.ToString()
            );
            var requested = (System.Collections.IEnumerable)
                type.GetMethod("RequestedSections", flags).Invoke(form, null);
            Check(
                "Two selected sections reach the command request",
                requested
                    .Cast<object>()
                    .Select(v => v.ToString())
                    .SequenceEqual(new[] { "1", "2" }),
                requested.Cast<object>().Select(v => v.ToString()).ToArray()
            );
            Shot(form, "multiple-sections-floors");
            sections.Controls[0].Controls.OfType<Forms.Button>().Single().PerformClick();
            floors.Controls[0].Controls.OfType<Forms.Button>().Single().PerformClick();
            Check(
                "Crosses remove additional sections and floors",
                sections.Controls.Count == 0 && floors.Controls.Count == 0,
                null
            );
        }

        static IEnumerable<Forms.Control> Descendants(Forms.Control parent)
        {
            foreach (Forms.Control child in parent.Controls)
            {
                yield return child;
                foreach (var nested in Descendants(child))
                    yield return nested;
            }
        }

        void TestComparisons(RuntimeHandle runtime)
        {
            var assembly = runtime.Assembly;
            Check(
                "GMEX developer in runtime and loader",
                assembly
                    .GetCustomAttributes(typeof(AssemblyCompanyAttribute), false)
                    .Cast<AssemblyCompanyAttribute>()
                    .Single()
                    .Company == "GMEX"
                    && typeof(App)
                        .Assembly.GetCustomAttributes(typeof(AssemblyCompanyAttribute), false)
                        .Cast<AssemblyCompanyAttribute>()
                        .Single()
                        .Company == "GMEX",
                null
            );
            var snapshotType = assembly.GetType("SectionCheck.ModelSourceSnapshot");
            var sourceType = assembly.GetType("SectionCheck.ModelSource");
            var snapshot = Activator.CreateInstance(snapshotType);
            var sources = (System.Collections.IList)
                snapshotType.GetField("Sources").GetValue(snapshot);
            foreach (string role in new[] { "ЭОМ", "ОВ2", "ВК", "АР", "РБФ" })
            {
                var source = Activator.CreateInstance(sourceType);
                sourceType.GetField("Key").SetValue(source, role);
                sourceType.GetField("File").SetValue(source, role + "_Приёмка.rvt");
                sourceType.GetField("Loaded").SetValue(source, true);
                sourceType.GetField("Included").SetValue(source, true);
                sourceType.GetField("IsHost").SetValue(source, role == "ВК");
                sources.Add(source);
            }
            using (
                var form = (Forms.Form)
                    Activator.CreateInstance(
                        assembly.GetType("SectionCheck.SourceSelectionForm"),
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                        null,
                        new object[]
                        {
                            snapshot,
                            Activator.CreateInstance(assembly.GetType("SectionCheck.Settings")),
                        },
                        null
                    )
            )
            {
                form.Show();
                Forms.Application.DoEvents();
                var controls = Descendants(form).ToArray();
                Check(
                    "Common confirmation has no old tabs or tables",
                    !controls.OfType<Forms.TabControl>().Any()
                        && !controls.OfType<Forms.DataGridView>().Any(),
                    null
                );
                var links = controls.OfType<Forms.ListView>().Single();
                var missing = links
                    .Items.Cast<Forms.ListViewItem>()
                    .Single(i => i.Text.Contains("ОВ1"));
                Check(
                    "Absent OV1 displayed once in red",
                    missing.Text == "ОВ1 (связь отсутствует)"
                        && missing.ForeColor == System.Drawing.Color.DarkRed
                        && !missing.Checked,
                    missing.Text
                );
                missing.Checked = true;
                Forms.Application.DoEvents();
                Check("Absent link cannot be checked as available", !missing.Checked, null);
                var systems = controls.OfType<Forms.CheckedListBox>().Single();
                Check(
                    "Engineering labels include Lotki EO",
                    systems
                        .Items.Cast<object>()
                        .Select(o => o.ToString())
                        .SequenceEqual(
                            new[]
                            {
                                "Канализация",
                                "Водопровод",
                                "Лотки ЭО",
                                "Отопление",
                                "Воздуховоды",
                                "Пути эвакуации",
                            }
                        ),
                    null
                );
                Action<bool> evacuation = on => systems.SetItemChecked(5, on);
                var panel = controls.Single(c => c.GetType().Name == "ComparisonChoicePanel");
                Func<System.Collections.ICollection> selected = () =>
                    (System.Collections.ICollection)
                        panel.GetType().GetMethod("SelectedSystems").Invoke(panel, null);
                Check(
                    "All mandatory system comparisons selected by default",
                    selected().Count == 20 && systems.Items.Count == 6 && systems.GetItemChecked(5),
                    null
                );
                Check(
                    "User must confirm before running",
                    form.DialogResult == Forms.DialogResult.None,
                    null
                );
                Shot(form, "common-confirmation");
                for (int i = 0; i < systems.Items.Count; i++)
                    systems.SetItemChecked(i, false);
                evacuation(true);
                Forms.Application.DoEvents();
                Check(
                    "Evacuation alone selects no engineering groups",
                    selected().Count == 0,
                    null
                );
                systems.SetItemChecked(0, true);
                systems.SetItemChecked(1, true);
                Forms.Application.DoEvents();
                Check(
                    "Evacuation includes only the two selected engineering groups",
                    selected().Count == 5,
                    null
                );
                evacuation(false);
                Check(
                    "Evacuation independent toggle leaves ordinary comparisons",
                    selected().Count == 3,
                    null
                );
                systems.SetItemChecked(0, false);
                systems.SetItemChecked(5, true);
                Forms.Application.DoEvents();
                Check(
                    "Ordinary evacuation item is limited to selected water system",
                    selected().Count == 2,
                    null
                );
                Shot(form, "partial-confirmation");
            }
        }

        static bool DiagnosticsClean(RuntimeHandle runtime)
        {
            var data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(
                (string)runtime.Call("Diagnostics")
            );
            return Convert.ToInt32(data["Sessions"]) == 0
                && Convert.ToInt32(data["Windows"]) == 0
                && !(bool)data["EscapeHook"]
                && !(bool)data["Overlay"]
                && !(bool)data["Busy"];
        }

        void Finish(bool success)
        {
            controlled.Idling -= Idle;
            controlled.ControlledApplication.DocumentChanged -= Changed;
            File.WriteAllText(
                Path.Combine(
                    Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location),
                    "done.json"
                ),
                UpdateJson.Write(new { Success = success, Output = request.Output })
            );
        }

        bool promotionPending;

        void PromoteIdle(object sender, Autodesk.Revit.UI.Events.IdlingEventArgs args)
        {
            var ui = sender as UIApplication;
            if (
                ui == null
                || App.Instance == null
                || !App.Safe(ui)
                || App.Instance.Manager.Current.Busy
            )
                return;
            string path = Path.Combine(request.Output, "promotion-request.json");
            if (!File.Exists(path))
                return;
            try
            {
                var host = App.Instance;
                var manager = host.Manager;
                var promote = UpdateJson.Read<Dictionary<string, string>>(path);
                if (!promotionPending)
                {
                    var manifest = manager.Store.Stage(promote["Folder"]);
                    var metadata = UpdateJson.Read<Dictionary<string, object>>(
                        Path.Combine(promote["Folder"], "update.json")
                    );
                    if (
                        manifest.Id != promote["Id"]
                        || manifest.Channel != "RELEASE"
                        || manifest.Sha256 != promote["Sha256"]
                        || (string)metadata["SourceFingerprint"] != request.SourceFingerprint
                    )
                        throw new InvalidOperationException(
                            "Promotion does not match tested source snapshot"
                        );
                    if (host.NeedsRestart(manifest))
                        throw new InvalidOperationException("Promotion requires restart");
                    var state = manager.Store.Read();
                    state.Channel = "RELEASE";
                    state.AutoDev = false;
                    state.Feed = Path.GetDirectoryName(promote["Folder"]);
                    manager.Store.Save(state);
                    host.Request(manifest.Id, false);
                    promotionPending = true;
                    return;
                }
                if (manager.Current.Manifest.Id != promote["Id"])
                    return;
                host.Open(ui);
                Forms.Application.DoEvents();
                var form = Forms
                    .Application.OpenForms.Cast<Forms.Form>()
                    .Single(f => f.GetType().Assembly == manager.Current.Assembly);
                Shot(form, "release-applied");
                Save(
                    "promotion-applied.json",
                    new
                    {
                        Success = true,
                        Build = manager.Current.Call("Probe"),
                        Version = manager.Current.Manifest.Version,
                        Mvid = manager.Current.Assembly.ManifestModule.ModuleVersionId,
                        Process = Process.GetCurrentProcess().Id,
                        Loaded = manager.LoadedCount,
                        Model = document.PathName,
                        Modified = document.IsModified,
                        SettingsPreserved = settingsHash
                            == UpdateJson.Hash(Path.Combine(host.Root, "settings.json")),
                        Diagnostics = manager.Current.Call("Diagnostics"),
                    }
                );
                controlled.Idling -= PromoteIdle;
            }
            catch (Exception ex)
            {
                Save("promotion-error.json", new { Error = ex.ToString() });
                controlled.Idling -= PromoteIdle;
            }
        }

        public Result OnShutdown(UIControlledApplication app)
        {
            app.Idling -= Idle;
            app.Idling -= PromoteIdle;
            app.ControlledApplication.DocumentChanged -= Changed;
            if (harnessLock != null)
                harnessLock.Dispose();
            return Result.Succeeded;
        }
    }
}
