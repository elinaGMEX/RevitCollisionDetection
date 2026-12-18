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
    // Called through MCP; actual version switches remain in the loader's safe Idling queue.
    public static class HotAcceptance
    {
        static Document document;
        static string output,
            fingerprint,
            settingsHash;
        static string[] ids;
        static bool modified,
            tracking;
        static int changes,
            index;
        static RuntimeHandle previous;
        static long memory,
            privateBytes;
        static readonly List<object> checks = new List<object>(),
            samples = new List<object>();
        static readonly HashSet<Guid> modules = new HashSet<Guid>();

        static void Changed(object sender, Autodesk.Revit.DB.Events.DocumentChangedEventArgs args)
        {
            if (document != null && args.GetDocument().Equals(document))
                changes++;
        }

        static void Save(string file, object value)
        {
            File.WriteAllText(
                Path.Combine(output, file),
                new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 }.Serialize(value)
            );
        }

        static void Check(string name, bool pass, object actual)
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
                throw new InvalidOperationException(name);
        }

        public static string Start(UIApplication ui, string requestPath)
        {
            if (tracking)
                throw new InvalidOperationException("Acceptance already running");
            var request = UpdateJson.Read<Request>(requestPath);
            output = request.Output;
            Directory.CreateDirectory(output);
            ids = request.Ids;
            fingerprint = request.SourceFingerprint;
            var host = App.Instance;
            var manager = host.Manager;
            if (
                !App.Safe(ui)
                || manager.Current.Busy
                || manager.LoadedCount + ids.Length + 1 > UpdateManager.MaximumLoads
            )
                throw new InvalidOperationException(
                    "Revit is not ready or has insufficient version capacity"
                );
            var test = ui.ActiveUIDocument.Document;
            if (
                test.IsWorkshared
                || String.IsNullOrEmpty(test.PathName)
                || !Path.GetFullPath(test.PathName)
                    .StartsWith(
                        Path.GetFullPath(output) + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase
                    )
            )
                throw new InvalidOperationException(
                    "Acceptance requires its separate non-workshared test project in the output folder"
                );
            foreach (var id in ids)
            {
                var m = manager.Store.Stage(Path.Combine(request.Feed, id));
                if (host.NeedsRestart(m))
                    throw new InvalidOperationException("Candidate requires restart: " + id);
            }
            var channel = manager.Store.Read();
            channel.Channel = "DEV";
            channel.AutoDev = false;
            channel.Feed = request.Feed;
            manager.Store.Save(channel);
            checks.Clear();
            samples.Clear();
            modules.Clear();
            index = 0;
            changes = 0;
            document = ui.ActiveUIDocument.Document;
            modified = document.IsModified;
            settingsHash = UpdateJson.Hash(Path.Combine(host.Root, "settings.json"));
            memory = GC.GetTotalMemory(true);
            privateBytes = Process.GetCurrentProcess().PrivateMemorySize64;
            ui.Application.DocumentChanged += Changed;
            tracking = true;
            previous = manager.Current;
            host.Request(ids[0], false);
            return "Queued " + ids[0];
        }

        public static string Next(UIApplication ui)
        {
            try
            {
                var host = App.Instance;
                var manager = host.Manager;
                if (!tracking)
                    throw new InvalidOperationException("Acceptance is not running");
                if (manager.Current.Manifest.Id != ids[index])
                    return "Waiting " + ids[index];
                var runtime = manager.Current;
                Check(
                    "Correct build " + index,
                    (string)runtime.Call("Probe") == ids[index],
                    runtime.Call("Probe")
                );
                var metadata = UpdateJson.Read<Dictionary<string, object>>(
                    Path.Combine(manager.Store.Folder(ids[index]), "update.json")
                );
                Check(
                    "Same tested source " + index,
                    (string)metadata["SourceFingerprint"] == fingerprint,
                    metadata["SourceFingerprint"]
                );
                var old = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(
                    (string)previous.Call("Diagnostics")
                );
                Check(
                    "Old runtime resources released " + index,
                    Convert.ToInt32(old["Sessions"]) == 0
                        && Convert.ToInt32(old["Windows"]) == 0
                        && !(bool)old["Busy"]
                        && !(bool)old["EscapeHook"]
                        && !(bool)old["Overlay"],
                    null
                );
                foreach (var name in new[] { "SelfTest", "GeometryRegressionTests" })
                {
                    var method = runtime.Assembly.GetType("SectionCheck.Engine").GetMethod(name);
                    var json = (string)
                        method.Invoke(null, name == "SelfTest" ? null : new object[] { document });
                    var data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(
                        json
                    );
                    Check(
                        name + " " + index,
                        Convert.ToInt32(data["Passed"]) == Convert.ToInt32(data["Checks"]),
                        json
                    );
                }
                host.Open(ui);
                Forms.Application.DoEvents();
                Check(
                    "One main button " + index,
                    ui.GetRibbonPanels()
                        .SelectMany(p => p.GetItems())
                        .Count(i => i.Name == "SectionCheck") == 1,
                    null
                );
                Check(
                    "One update button " + index,
                    ui.GetRibbonPanels()
                        .SelectMany(p => p.GetItems())
                        .Count(i => i.Name == "SectionCheckUpdates") == 1,
                    null
                );
                var forms = Forms
                    .Application.OpenForms.Cast<Forms.Form>()
                    .Where(f => f.GetType().Assembly == runtime.Assembly)
                    .ToArray();
                Check("One runtime window " + index, forms.Length == 1, forms.Length);
                using (var bitmap = new System.Drawing.Bitmap(forms[0].Width, forms[0].Height))
                {
                    forms[0]
                        .DrawToBitmap(
                            bitmap,
                            new System.Drawing.Rectangle(0, 0, bitmap.Width, bitmap.Height)
                        );
                    bitmap.Save(Path.Combine(output, "runtime-" + (index + 1) + ".png"));
                }
                modules.Add(runtime.Assembly.ManifestModule.ModuleVersionId);
                samples.Add(
                    new
                    {
                        Build = ids[index],
                        Mvid = runtime.Assembly.ManifestModule.ModuleVersionId,
                        Process = Process.GetCurrentProcess().Id,
                        Managed = GC.GetTotalMemory(true),
                        PrivateBytes = Process.GetCurrentProcess().PrivateMemorySize64,
                        Loaded = manager.LoadedCount,
                    }
                );
                Save("samples.json", samples);
                if (index + 1 < ids.Length)
                {
                    previous = runtime;
                    host.Request(ids[++index], false);
                    return "Queued " + ids[index];
                }
                var fixture = new Driver();
                typeof(Driver)
                    .GetField("request", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(fixture, new Request { Output = output });
                typeof(Driver)
                    .GetMethod("TestComparisons", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(fixture, new object[] { runtime });
                var fixtureChecks =
                    (List<object>)
                        typeof(Driver)
                            .GetField("checks", BindingFlags.Instance | BindingFlags.NonPublic)
                            .GetValue(fixture);
                checks.AddRange(fixtureChecks);
                Save("checks.json", checks);
                Check("Five distinct business modules", modules.Count == 5, modules.Count);
                Check(
                    "No model changes",
                    changes == 0 && document.IsModified == modified,
                    new
                    {
                        Changes = changes,
                        ModifiedBefore = modified,
                        ModifiedAfter = document.IsModified,
                    }
                );
                Check(
                    "Settings preserved",
                    UpdateJson.Hash(Path.Combine(host.Root, "settings.json")) == settingsHash,
                    null
                );
                long managed = GC.GetTotalMemory(true) - memory,
                    growth = Process.GetCurrentProcess().PrivateMemorySize64 - privateBytes;
                Check("Managed growth bounded", managed < 64L * 1024 * 1024, managed);
                Check("Private growth bounded", growth < 192L * 1024 * 1024, growth);
                ui.Application.DocumentChanged -= Changed;
                tracking = false;
                Save(
                    "result.json",
                    new
                    {
                        Success = true,
                        Checks = checks.Count,
                        Versions = ids,
                        RuntimeHashes = ids.Select(id => manager.Store.Get(id).Sha256).ToArray(),
                        SourceFingerprint = fingerprint,
                        Process = Process.GetCurrentProcess().Id,
                        Loaded = manager.LoadedCount,
                        ManagedGrowth = managed,
                        PrivateGrowth = growth,
                        ModelModifiedBefore = modified,
                        ModelModifiedAfter = document.IsModified,
                        ModelChanges = changes,
                        SettingsPreserved = true,
                    }
                );
                return "PASS: " + checks.Count + " checks";
            }
            catch (Exception ex)
            {
                if (tracking)
                {
                    ui.Application.DocumentChanged -= Changed;
                    tracking = false;
                }
                Save("error.json", new { Error = ex.ToString(), Index = index });
                throw;
            }
        }
    }

    // MCP wraps its code in a transaction. These fixed actions run later via ExternalEvent.
    public sealed class HotBridge : IExternalEventHandler
    {
        static ExternalEvent signal;
        static HotBridge instance;
        static string operation,
            payload,
            requestPath,
            folder;
        static Document original;
        static ElementId originalView;

        public static string Queue(string action, string value)
        {
            if (operation != null)
                throw new InvalidOperationException("Bridge action already pending");
            if (!new[] { "Prepare", "Start", "Next", "Apply", "Finish" }.Contains(action))
                throw new ArgumentException("action");
            if (signal == null)
            {
                instance = new HotBridge();
                signal = ExternalEvent.Create(instance);
            }
            operation = action;
            payload = value;
            signal.Raise();
            return "Queued " + action;
        }

        public static void Dispose()
        {
            if (signal != null)
            {
                signal.Dispose();
                signal = null;
            }
            instance = null;
        }

        public string GetName()
        {
            return "Isolated 0.1.22 acceptance and authorized update";
        }

        public void Execute(UIApplication ui)
        {
            string action = operation,
                value = payload;
            operation = null;
            payload = null;
            try
            {
                object result;
                if (action == "Prepare")
                {
                    requestPath = value;
                    var request = UpdateJson.Read<Request>(requestPath);
                    folder = request.Output;
                    original = String.IsNullOrEmpty(request.WorkingPath)
                        ? ui.ActiveUIDocument.Document
                        : ui
                            .Application.Documents.Cast<Document>()
                            .Single(d =>
                                String.Equals(
                                    d.PathName,
                                    request.WorkingPath,
                                    StringComparison.OrdinalIgnoreCase
                                )
                            );
                    originalView =
                        original.ActiveView == null
                            ? ElementId.InvalidElementId
                            : original.ActiveView.Id;
                    if (original.IsModified || !App.Safe(ui))
                        throw new InvalidOperationException(
                            "Save the working model before isolated acceptance"
                        );
                    string path = Path.Combine(folder, "hot-test-model.rvt");
                    if (File.Exists(path))
                        throw new IOException("Test project already exists");
                    var fresh = ui.Application.NewProjectDocument(UnitSystem.Metric);
                    fresh.SaveAs(path);
                    fresh.Close(false);
                    ui.OpenAndActivateDocument(path);
                    result = new { TestProject = path, WorkingModelSaved = !original.IsModified };
                }
                else if (action == "Start")
                    result = HotAcceptance.Start(ui, requestPath);
                else if (action == "Next")
                    result = HotAcceptance.Next(ui);
                else if (action == "Apply")
                {
                    var host = App.Instance;
                    var manager = host.Manager;
                    var manifest = manager.Store.Stage(value);
                    var proof = UpdateJson.Read<Dictionary<string, object>>(
                        Path.Combine(folder, "result.json")
                    );
                    var metadata = UpdateJson.Read<Dictionary<string, object>>(
                        Path.Combine(value, "update.json")
                    );
                    if (
                        manifest.Id != "release-0.1.22"
                        || manifest.Channel != "RELEASE"
                        || !(bool)proof["Success"]
                        || (string)metadata["SourceFingerprint"]
                            != (string)proof["SourceFingerprint"]
                        || host.NeedsRestart(manifest)
                    )
                        throw new InvalidOperationException(
                            "RELEASE differs from tested code or requires restart"
                        );
                    var state = manager.Store.Read();
                    state.Channel = "RELEASE";
                    state.AutoDev = false;
                    state.Feed = Path.GetDirectoryName(value);
                    manager.Store.Save(state);
                    host.Request(manifest.Id, false);
                    result = "Queued release-0.1.22";
                }
                else if (action == "Finish")
                {
                    var host = App.Instance;
                    var runtime = host.Manager.Current;
                    if (runtime.Manifest.Id != "release-0.1.22")
                        throw new InvalidOperationException("RELEASE has not become active");
                    if (original.IsModified)
                        throw new InvalidOperationException(
                            "Working model changed during acceptance"
                        );
                    var test = ui.ActiveUIDocument.Document;
                    runtime.Call("Stop");
                    runtime.Call("Configure", new Action(host.ShowUpdates));
                    ui.OpenAndActivateDocument(original.PathName);
                    if (original.GetElement(originalView) is View)
                        ui.ActiveUIDocument.ActiveView = (View)original.GetElement(originalView);
                    if (
                        !test.Equals(original)
                        && !test.IsWorkshared
                        && test.PathName.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
                        && !test.IsModified
                    )
                        test.Close(false);
                    host.Open(ui);
                    Forms.Application.DoEvents();
                    var form = Forms
                        .Application.OpenForms.Cast<Forms.Form>()
                        .Single(f => f.GetType().Assembly == runtime.Assembly);
                    using (var bitmap = new System.Drawing.Bitmap(form.Width, form.Height))
                    {
                        form.DrawToBitmap(
                            bitmap,
                            new System.Drawing.Rectangle(0, 0, bitmap.Width, bitmap.Height)
                        );
                        bitmap.Save(Path.Combine(folder, "release-applied.png"));
                    }
                    result = new
                    {
                        Success = true,
                        Build = runtime.Call("Probe"),
                        Version = runtime.Manifest.Version,
                        Mvid = runtime.Assembly.ManifestModule.ModuleVersionId,
                        Process = Process.GetCurrentProcess().Id,
                        Loaded = host.Manager.LoadedCount,
                        WorkingModel = original.Title,
                        WorkingModelModified = original.IsModified,
                        Diagnostics = runtime.Call("Diagnostics"),
                    };
                    File.WriteAllText(
                        Path.Combine(folder, "release-applied.json"),
                        UpdateJson.Write(result)
                    );
                }
                else
                    throw new ArgumentException("Unknown bridge action");
                File.WriteAllText(
                    Path.Combine(folder, "bridge-result.json"),
                    UpdateJson.Write(
                        new
                        {
                            Action = action,
                            Success = true,
                            Result = result,
                        }
                    )
                );
            }
            catch (Exception ex)
            {
                if (folder != null)
                    File.WriteAllText(
                        Path.Combine(folder, "bridge-result.json"),
                        UpdateJson.Write(
                            new
                            {
                                Action = action,
                                Success = false,
                                Error = ex.ToString(),
                            }
                        )
                    );
            }
        }
    }
}
