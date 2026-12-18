using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using SectionCheck.Updater;
using SectionCheck.Updates;

class UpdateInstallerTests
{
    static int checks;

    static void Check(bool value, string name)
    {
        checks++;
        if (!value)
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

    static void Main(string[] args)
    {
        string root = args[1];
        var store = new UpdateStore(Path.Combine(root, "SectionCheck"));
        string settings = Path.Combine(store.Root, "settings.json");
        File.WriteAllText(settings, "user config");
        string legacy =
            "<RevitAddIns><AddIn><FullClassName>SectionCheck.App</FullClassName></AddIn></RevitAddIns>";
        File.WriteAllText(Path.Combine(root, "SectionCheck.addin"), legacy);
        File.WriteAllText(Path.Combine(store.Root, "SectionCheck.dll"), "old version bytes");
        var version = Installer.Import(args[0], store);
        Check(
            store.Get(version.Id).Sha256 == version.Sha256,
            "Archive imported with SHA verification"
        );
        Installer.Apply(store, version.Id);
        Check(File.ReadAllText(settings) == "user config", "Existing settings preserved");
        Check(
            File.Exists(Path.Combine(store.Root, "SectionCheck.Loader.dll")),
            "Permanent loader installed"
        );
        Check(
            File.Exists(Path.Combine(store.Root, "UpdateAssistant.exe")),
            "Separate updater installed"
        );
        string manifest = File.ReadAllText(Path.Combine(root, "SectionCheck.addin"));
        Check(
            manifest.Contains("SectionCheck.Loader.App")
                && !manifest.Contains("<FullClassName>SectionCheck.App<"),
            "Single manifest migrated to loader"
        );
        Check(store.Read().Current == version.Id, "Current pointer set");
        Installer.Apply(store, version.Id);
        Check(
            Directory.GetDirectories(Path.Combine(store.Root, "Backups")).Length == 2,
            "Reinstall retains previous files"
        );
        Check(File.ReadAllText(settings) == "user config", "Reinstall preserves settings");
        for (int attempt = 0; attempt < 10; attempt++)
            Installer.Apply(store, version.Id);
        Check(
            Directory.GetDirectories(Path.Combine(store.Root, "Backups")).Length == 12,
            "Rapid repeated installs create distinct backup folders"
        );
        string crafted = Path.Combine(root, "crafted.zip");
        using (var source = ZipFile.OpenRead(args[0]))
        using (var target = ZipFile.Open(crafted, ZipArchiveMode.Create))
        {
            foreach (var entry in source.Entries.Where(e => !String.IsNullOrEmpty(e.Name)))
            {
                var copy = target.CreateEntry(entry.FullName);
                using (var input = entry.Open())
                using (var output = copy.Open())
                    input.CopyTo(output);
            }
            using (var writer = new StreamWriter(target.CreateEntry("../../outside.txt").Open()))
                writer.Write("must never extract");
        }
        var another = new UpdateStore(Path.Combine(root, "Another"));
        Installer.Import(crafted, another);
        Check(
            !File.Exists(Path.Combine(root, "outside.txt"))
                && !File.Exists(Path.Combine(Directory.GetParent(root).FullName, "outside.txt")),
            "Unexpected traversal entries are never extracted"
        );
        string invalid = Path.Combine(root, "duplicate.zip");
        using (var zip = ZipFile.Open(invalid, ZipArchiveMode.Create))
        {
            zip.CreateEntry("one/update.json");
            zip.CreateEntry("two/update.json");
        }
        Reject(() => Installer.Import(invalid, another), "Duplicate manifests rejected");
        string legacyBackup = Directory
            .GetDirectories(Path.Combine(store.Root, "Backups"))
            .Single(d => File.ReadAllText(Path.Combine(d, "SectionCheck.addin")) == legacy);
        Installer.RestoreBackup(store, Path.GetFileName(legacyBackup));
        Check(
            File.ReadAllText(Path.Combine(root, "SectionCheck.addin")) == legacy,
            "Initial migration can restore old registration"
        );
        Check(
            File.ReadAllText(Path.Combine(store.Root, "SectionCheck.dll")) == "old version bytes",
            "Old DLL preserved through migration and rollback"
        );
        Check(
            File.ReadAllText(settings) == "user config",
            "Legacy rollback preserves user settings"
        );
        Check(store.Read().Current == null, "Legacy rollback archives version pointer");
        Reject(() => Installer.RestoreBackup(store, "../escape"), "Backup traversal rejected");
        Installer.Apply(store, version.Id);
        var current = store.Read();
        var broken = store.Get(version.Id);
        File.AppendAllText(Path.Combine(store.Folder(version.Id), broken.RuntimeFile), "tamper");
        string previousManifest = UpdateJson.Hash(Path.Combine(root, "SectionCheck.addin"));
        Reject(() => Installer.Apply(store, version.Id), "Corrupt payload blocks installation");
        Check(
            store.Read().Current == current.Current
                && previousManifest == UpdateJson.Hash(Path.Combine(root, "SectionCheck.addin")),
            "Failed validation leaves pointer and registration intact"
        );
        Console.WriteLine("Update installer checks passed: " + checks);
    }
}
