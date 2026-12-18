using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SectionCheck.Updates;

class UpdateLifecycleTests
{
    static readonly System.Security.Cryptography.RSACryptoServiceProvider signing =
        new System.Security.Cryptography.RSACryptoServiceProvider(2048);
    static int checks;

    static void Check(bool pass, string name)
    {
        checks++;
        if (!pass)
            throw new Exception(name);
    }

    static void Reject(Action action, string name)
    {
        bool failed = false;
        try
        {
            action();
        }
        catch
        {
            failed = true;
        }
        Check(failed, name);
    }

    static UpdateManifest Manifest(string folder, string id, string channel = "DEV")
    {
        return new UpdateManifest
        {
            Id = id,
            Version = "0.1.18." + id.Substring(1),
            Channel = channel,
            RuntimeFile = "SectionCheck.Runtime." + id + ".dll",
            Sha256 = UpdateJson.Hash(Path.Combine(folder, "SectionCheck.Runtime." + id + ".dll")),
            CreatedUtc = DateTime.UtcNow.AddSeconds(Int32.Parse(id.Substring(1))).ToString("o"),
            Changes = "Test " + id,
        };
    }

    static void Main(string[] args)
    {
        UpdateTrust.TestPublicKey = signing.ToXmlString(false);
        string feed = args[0],
            root = args[1];
        var store = new UpdateStore(root);
        string settings = Path.Combine(root, "settings.json");
        File.WriteAllText(settings, "user settings must survive");
        string settingsHash = UpdateJson.Hash(settings);
        for (int n = 1; n <= 11; n++)
        {
            string id = "v" + n;
            string folder = Path.Combine(feed, id);
            var manifest = Manifest(folder, id, n == 10 ? "RELEASE" : "DEV");
            if (n == 11)
                manifest.RequiresRestart = true;
            manifest.Signature = Convert.ToBase64String(
                signing.SignData(
                    UpdateTrust.Payload(manifest),
                    System.Security.Cryptography.CryptoConfig.MapNameToOID("SHA256")
                )
            );
            UpdateJson.Atomic(Path.Combine(folder, "update.json"), manifest);
            store.Stage(folder);
            Check(store.Get(id).Id == id, "Immutable stage " + id);
        }
        var valid = store.Get("v1");
        using (var foreign = new System.Security.Cryptography.RSACryptoServiceProvider(2048))
        {
            UpdateTrust.TestPublicKey = foreign.ToXmlString(false);
            Reject(() => UpdateTrust.Verify(valid, true), "Foreign signing key is rejected");
        }
        UpdateTrust.TestPublicKey = signing.ToXmlString(false);
        var signed = store.Get("v1");
        signed.Changes = "tampered";
        Reject(() => UpdateTrust.Verify(signed, true), "Changed signed metadata is rejected");
        signed.Signature = null;
        Reject(() => UpdateTrust.Verify(signed, true), "Unsigned automatic update is rejected");
        Check(
            UpdateSafety.CanSwitch(
                new[]
                {
                    new DocumentState(),
                    new DocumentState { Linked = true, ReadOnly = true },
                }
            ),
            "Normal read-only linked document does not block every update"
        );
        Check(
            !UpdateSafety.CanSwitch(new[] { new DocumentState { Modifiable = true } }),
            "Any transaction blocks switching"
        );
        Check(
            !UpdateSafety.CanSwitch(new[] { new DocumentState { ReadOnly = true } }),
            "Transient read-only host blocks switching"
        );
        var state = store.Read();
        Check(
            state.Channel == "RELEASE" && !state.AutoDev,
            "Colleagues default to RELEASE without automatic activation"
        );
        state.Channel = "DEV";
        state.Current = "v1";
        state.Feed = feed;
        store.Save(state);
        var manager = new UpdateManager(store);
        manager.Start();
        Check(manager.Current.Manifest.Id == "v1", "Startup uses persisted version");
        Reject(
            () => manager.Activate("v2", false, () => true),
            "DEV needs explicit automation opt-in or consent"
        );
        state = store.Read();
        state.AutoDev = true;
        store.Save(state);
        var handles = new List<RuntimeHandle> { manager.Current };
        var mvids = new HashSet<Guid> { manager.Current.Assembly.ManifestModule.ModuleVersionId };
        manager.Current.Call("Open", null, "");
        for (int n = 2; n <= 5; n++)
        {
            var previous = manager.Current;
            manager.Activate("v" + n, false, () => true);
            Check(
                (string)manager.Current.Call("Execute") == "code-v" + n,
                "Actual new assembly executes " + n
            );
            Check((int)previous.Call("Resources") == 0, "Previous UI/events released " + n);
            manager.Current.Call("Open", null, "");
            Check((int)manager.Current.Call("Resources") == 1, "One active resource owner " + n);
            mvids.Add(manager.Current.Assembly.ManifestModule.ModuleVersionId);
            handles.Add(manager.Current);
        }
        Check(
            mvids.Count == 5 && manager.LoadedCount == 5,
            "Five distinct modules loaded once in one process"
        );
        Check(
            handles.Sum(h => (int)h.Call("Resources")) == 1,
            "No duplicate active resources after five updates"
        );
        Check(!manager.IsNewer(store.Get("v1")), "Old version is not advertised as an update");
        var fifth = manager.Current;
        manager.Rollback(() => true);
        Check(
            manager.Current.Manifest.Id == "v4" && manager.LoadedCount == 5,
            "Rollback uses cached assembly"
        );
        manager.Rollback(() => true);
        Check(
            Object.ReferenceEquals(manager.Current, fifth),
            "Rollback can return to previous known module"
        );
        Reject(
            () => manager.Activate("v6", true, () => false),
            "Unsafe API context blocks activation"
        );
        Check(manager.Current == fifth, "Blocked switch retains current version");
        manager.Current.Call("SetBusy", true);
        Reject(() => manager.Activate("v6", true, () => true), "Busy command blocks activation");
        manager.Current.Call("SetBusy", false);
        Reject(() => manager.Activate("v10", true, () => true), "Channel cannot silently change");
        Reject(
            () => manager.Activate("v11", true, () => true),
            "Restart-only build cannot activate hot"
        );
        Check(manager.Current == fifth, "Restart-only rejection retains active version");
        using (
            var gate = new FileStream(
                Path.Combine(root, "activation.lock"),
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.None
            )
        )
            Reject(
                () => manager.Activate("v6", true, () => true),
                "Concurrent activation is rejected"
            );
        var corrupt = store.Get("v6");
        string dll = Path.Combine(store.Folder("v6"), corrupt.RuntimeFile);
        byte[] original = File.ReadAllBytes(dll);
        File.AppendAllText(dll, "broken");
        Reject(
            () => manager.Activate("v6", true, () => true),
            "Corrupt file fails before code load"
        );
        File.WriteAllBytes(dll, original);
        Check(manager.Current == fifth, "Integrity failure retains current version");
        var bad = new UpdateManifest
        {
            Id = "../escape",
            Version = "1.0",
            RuntimeFile = "escape.dll",
            Channel = "DEV",
            Sha256 = new string('0', 64),
        };
        Reject(() => UpdateStore.Validate(bad), "Traversal manifest rejected");
        Reject(() => store.Folder("../escape"), "Traversal version lookup rejected");
        state = store.Read();
        state.Channel = "RELEASE";
        state.Current = "v5";
        state.AutoDev = false;
        store.Save(state);
        var release = new UpdateManager(store);
        release.Start();
        Reject(() => release.Activate("v10", false, () => true), "RELEASE always requires consent");
        release.Activate("v10", true, () => true);
        Check(release.Current.Manifest.Id == "v10", "RELEASE applies after explicit consent");
        state = store.Read();
        state.Channel = "DEV";
        store.Save(state);
        Reject(
            () => release.Activate("v6", false, () => true),
            "Cross-session saved opt-in test is explicit"
        );
        state = store.Read();
        state.Channel = "DEV";
        state.AutoDev = true;
        state.Current = "v5";
        store.Save(state);
        for (int n = 6; n <= 8; n++)
            manager.Activate("v" + n, true, () => true);
        Check(manager.LoadedCount == 8, "Eight loads are the bounded session limit");
        Reject(
            () => manager.Activate("v9", true, () => true),
            "Ninth distinct assembly requires restart"
        );
        Check(
            manager.Current.Manifest.Id == "v8" && manager.LoadedCount == 8,
            "Limit does not load a ninth module"
        );
        manager.Rollback(() => true);
        Check(
            manager.Current.Manifest.Id == "v7" && manager.LoadedCount == 8,
            "Cached rollback works after load limit"
        );
        state = store.Read();
        state.Current = "v6";
        state.Previous = "v5";
        store.Save(state);
        File.AppendAllText(dll, "broken");
        var recovery = new UpdateManager(store);
        recovery.Start();
        Check(
            recovery.Current.Manifest.Id == "v5" && store.Read().Current == "v5",
            "Corrupted startup version automatically falls back"
        );
        File.WriteAllBytes(dll, original);
        state = store.Read();
        state.Current = "v11";
        state.Previous = "v5";
        store.Save(state);
        var restarted = new UpdateManager(store);
        restarted.Start();
        Check(
            restarted.Current.Manifest.Id == "v11",
            "Restart-only payload may start in a new process"
        );
        var stale = store.Read();
        var latest = store.Read();
        latest.History.Add("concurrent edit");
        store.Save(latest);
        stale.History.Add("stale write");
        Reject(() => store.Save(stale), "Stale process cannot overwrite current update state");
        var checkpoint = store.Read();
        store.Save(checkpoint);
        File.WriteAllText(store.StatePath, "{broken json");
        var recoveredState = store.Read();
        Check(
            recoveredState.Current == "v11"
                && recoveredState.History.Any(h => h.Contains("Восстановлено")),
            "Damaged active state uses last atomic backup"
        );
        store.Save(recoveredState);
        Check(store.Read().Current == "v11", "Recovered state may be persisted atomically");
        var configureFailure = new UpdateManager(store);
        configureFailure.Start();
        string retained = configureFailure.Current.Manifest.Id;
        Reject(
            () => configureFailure.Activate("v9", true, () => true),
            "Configure failure is caught before old runtime stops"
        );
        Check(
            configureFailure.Current.Manifest.Id == retained && store.Read().Current == retained,
            "Configure failure preserves current pointer and runtime"
        );
        var failedStart = store.Read();
        failedStart.Current = "v9";
        failedStart.Previous = retained;
        store.Save(failedStart);
        var startupRecovery = new UpdateManager(store);
        startupRecovery.Start();
        Check(
            startupRecovery.Current.Manifest.Id == retained,
            "Startup configure error falls back to working runtime"
        );
        Check(
            startupRecovery.Current.Call("Probe").Equals(retained),
            "Fallback executes retained runtime code"
        );
        Check(
            settingsHash == UpdateJson.Hash(settings),
            "User settings never changed across staging/switch/rollback/recovery"
        );
        Console.WriteLine(
            "Update lifecycle checks passed: "
                + checks
                + ". Five-version process test uses fixture DLLs, not Revit."
        );
    }
}
