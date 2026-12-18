using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using SectionCheck.Updates;

namespace SectionCheck.Updater
{
    public static class Installer
    {
        public static void RestoreBackup(UpdateStore store, string backupId)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(backupId ?? "", @"^[0-9a-f-]+$"))
                throw new InvalidDataException("Некорректная резервная копия.");
            if (Process.GetProcessesByName("Revit").Any())
                throw new InvalidOperationException("Дождитесь штатного завершения Revit.");
            string backup = Path.Combine(store.Root, "Backups", backupId),
                manifest = Path.Combine(Path.GetDirectoryName(store.Root), "SectionCheck.addin");
            if (!File.Exists(Path.Combine(backup, "SectionCheck.addin")))
                throw new FileNotFoundException("Резервная регистрация не найдена.");
            using (
                var gate = new FileStream(
                    Path.Combine(store.Root, "activation.lock"),
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None
                )
            )
            {
                if (Process.GetProcessesByName("Revit").Any())
                    throw new InvalidOperationException("Revit был запущен.");
                string safety = Path.Combine(
                    store.Root,
                    "Backups",
                    DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff")
                        + "-"
                        + Guid.NewGuid().ToString("N")
                );
                Directory.CreateDirectory(safety);
                if (File.Exists(manifest))
                    File.Copy(manifest, Path.Combine(safety, "SectionCheck.addin"));
                foreach (
                    string name in new[]
                    {
                        "SectionCheck.Loader.dll",
                        "UpdateAssistant.exe",
                        "active.json",
                    }
                )
                {
                    string target = Path.Combine(store.Root, name);
                    if (File.Exists(target))
                        File.Copy(target, Path.Combine(safety, name));
                    string original = Path.Combine(backup, name);
                    if (File.Exists(original))
                        File.Copy(original, target, true);
                    else if (name == "active.json" && File.Exists(target))
                        File.Move(
                            target,
                            target + ".before-legacy-restore-" + Guid.NewGuid().ToString("N")
                        );
                }
                File.Copy(Path.Combine(backup, "SectionCheck.addin"), manifest, true);
            }
        }

        public static UpdateManifest Import(string archive, UpdateStore store)
        {
            string temporary = Path.Combine(store.Root, "Incoming", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temporary);
            using (var zip = ZipFile.OpenRead(archive))
            {
                var entries = zip.Entries.Where(e => e.Name == "update.json").ToArray();
                if (entries.Length != 1)
                    throw new InvalidDataException("В архиве должен быть один update.json.");
                var manifestEntry = entries[0];
                if (manifestEntry.Length > 1024 * 1024)
                    throw new InvalidDataException("Слишком большой манифест.");
                string prefix = manifestEntry.FullName.Substring(
                    0,
                    manifestEntry.FullName.Length - "update.json".Length
                );
                string manifest = Path.Combine(temporary, "update.json");
                manifestEntry.ExtractToFile(manifest);
                var m = UpdateJson.Read<UpdateManifest>(manifest);
                UpdateStore.Validate(m);
                foreach (
                    string name in new[]
                    {
                        m.RuntimeFile,
                        "SectionCheck.Loader.dll",
                        "UpdateAssistant.exe",
                        "settings.json",
                    }
                )
                {
                    var entry = zip.GetEntry(prefix + name);
                    if (entry == null)
                    {
                        if (
                            name == m.RuntimeFile
                            || name == "SectionCheck.Loader.dll"
                                && !String.IsNullOrEmpty(m.LoaderSha256)
                        )
                            throw new InvalidDataException("Файл отсутствует: " + name);
                        continue;
                    }
                    if (entry.Length > 100 * 1024 * 1024)
                        throw new InvalidDataException("Превышен размер файла обновления.");
                    entry.ExtractToFile(Path.Combine(temporary, name));
                }
                var staged = store.Stage(temporary);
                if (File.Exists(Path.Combine(temporary, "settings.json")))
                    File.Copy(
                        Path.Combine(temporary, "settings.json"),
                        Path.Combine(store.Folder(staged.Id), "default-settings.json"),
                        true
                    );
                return staged;
            }
        }

        static void Write(string path, string text)
        {
            string pending = path + ".new-" + Guid.NewGuid().ToString("N");
            File.WriteAllText(pending, text, new UTF8Encoding(false));
            if (File.Exists(path))
                File.Replace(pending, path, path + ".previous", true);
            else
                File.Move(pending, path);
        }

        public static void Apply(UpdateStore store, string id)
        {
            if (Process.GetProcessesByName("Revit").Any())
                throw new InvalidOperationException(
                    "Revit ещё работает. Завершите его штатно после сохранения модели."
                );
            var m = store.Get(id);
            string folder = store.Folder(id),
                loader = Path.Combine(folder, "SectionCheck.Loader.dll"),
                target = Path.Combine(store.Root, "SectionCheck.Loader.dll"),
                manifest = Path.Combine(Path.GetDirectoryName(store.Root), "SectionCheck.addin");
            using (
                var gate = new FileStream(
                    Path.Combine(store.Root, "activation.lock"),
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None
                )
            )
            {
                if (Process.GetProcessesByName("Revit").Any())
                    throw new InvalidOperationException("Revit был запущен. Установка отложена.");
                string backup = Path.Combine(
                    store.Root,
                    "Backups",
                    DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff")
                        + "-"
                        + Guid.NewGuid().ToString("N")
                );
                Directory.CreateDirectory(backup);
                string helper = Path.Combine(store.Root, "UpdateAssistant.exe");
                bool hadHelper = File.Exists(helper);
                if (hadHelper)
                    File.Copy(helper, Path.Combine(backup, "UpdateAssistant.exe"));
                bool hadLoader = File.Exists(target),
                    hadManifest = File.Exists(manifest);
                if (hadLoader)
                    File.Copy(target, Path.Combine(backup, "SectionCheck.Loader.dll"));
                if (hadManifest)
                    File.Copy(manifest, Path.Combine(backup, "SectionCheck.addin"));
                if (File.Exists(store.StatePath))
                    File.Copy(store.StatePath, Path.Combine(backup, "active.json"));
                try
                {
                    if (File.Exists(loader))
                    {
                        if (
                            String.IsNullOrEmpty(m.LoaderSha256)
                            || !String.Equals(
                                UpdateJson.Hash(loader),
                                m.LoaderSha256,
                                StringComparison.OrdinalIgnoreCase
                            )
                        )
                            throw new InvalidDataException(
                                "Неверная контрольная сумма загрузчика."
                            );
                        string next = target + ".new";
                        File.Copy(loader, next, true);
                        if (hadLoader)
                            File.Replace(next, target, target + ".previous", true);
                        else
                            File.Move(next, target);
                    }
                    else if (!hadLoader)
                        throw new InvalidDataException(
                            "Первичная установка требует загрузчик в комплекте."
                        );
                    string assistant = Path.Combine(folder, "UpdateAssistant.exe");
                    if (File.Exists(assistant))
                    {
                        if (
                            String.IsNullOrEmpty(m.AssistantSha256)
                            || !String.Equals(
                                UpdateJson.Hash(assistant),
                                m.AssistantSha256,
                                StringComparison.OrdinalIgnoreCase
                            )
                        )
                            throw new InvalidDataException("Неверная контрольная сумма помощника.");
                        File.Copy(assistant, helper, true);
                    }
                    string settings = Path.Combine(store.Root, "settings.json");
                    if (!File.Exists(settings))
                    {
                        string defaults = Path.Combine(folder, "default-settings.json");
                        if (!File.Exists(defaults))
                            throw new FileNotFoundException(
                                "Нет исходных настроек для первичной установки."
                            );
                        File.Copy(defaults, settings);
                    }
                    string escaped = System.Security.SecurityElement.Escape(target);
                    Write(
                        manifest,
                        "<?xml version=\"1.0\" encoding=\"utf-8\"?><RevitAddIns><AddIn Type=\"Application\"><Name>Координация инженерных сетей</Name><Assembly>"
                            + escaped
                            + "</Assembly><AddInId>507D20BF-836B-4DA7-BD95-D45149E4A0C2</AddInId><FullClassName>SectionCheck.Loader.App</FullClassName><VendorId>GMEX</VendorId><VendorDescription>GMEX</VendorDescription></AddIn></RevitAddIns>"
                    );
                    var state = store.Read();
                    if (state.Current != id)
                        state.Previous = state.Current;
                    state.Current = id;
                    state.Channel = m.Channel;
                    state.History.Add(
                        DateTime.UtcNow.ToString("o") + " установлено после завершения Revit: " + id
                    );
                    store.Save(state);
                }
                catch
                {
                    if (hadHelper)
                        File.Copy(Path.Combine(backup, "UpdateAssistant.exe"), helper, true);
                    else if (File.Exists(helper))
                        File.Delete(helper);
                    if (hadLoader)
                        File.Copy(Path.Combine(backup, "SectionCheck.Loader.dll"), target, true);
                    else if (File.Exists(target))
                        File.Delete(target);
                    if (hadManifest)
                        File.Copy(Path.Combine(backup, "SectionCheck.addin"), manifest, true);
                    else if (File.Exists(manifest))
                        File.Delete(manifest);
                    throw;
                }
            }
        }
    }

    internal sealed class AssistantWindow : Form
    {
        readonly UpdateStore store;
        readonly string id,
            restore;
        readonly int hostPid;
        readonly CheckBox restart = new CheckBox
        {
            Text = "После установки запустить Revit (без открытия модели)",
            AutoSize = true,
        };
        readonly Label status = new Label { AutoSize = true, Dock = DockStyle.Fill };
        readonly Timer timer = new Timer { Interval = 1000 };
        readonly string revit;

        public AssistantWindow(
            UpdateStore target,
            string version,
            int pid,
            string exe,
            bool relaunch,
            string backup = null
        )
        {
            store = target;
            id = version;
            restore = backup;
            hostPid = pid;
            revit = exe;
            Text = "Обновление Revit — ожидание завершения";
            Width = 640;
            Height = 260;
            MinimumSize = new System.Drawing.Size(600, 250);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new System.Drawing.Font("Segoe UI", 10);
            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(16),
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            status.MaximumSize = new System.Drawing.Size(Width - 60, 0);
            SizeChanged += (s, e) =>
                status.MaximumSize = new System.Drawing.Size(
                    Math.Max(300, ClientSize.Width - 48),
                    0
                );
            status.Text =
                "Сохраните или синхронизируйте изменения и закройте Revit обычным способом. Помощник не закрывает Revit и не сохраняет модель. Ожидание можно отменить.";
            body.Controls.Add(status, 0, 0);
            restart.Checked = relaunch;
            body.Controls.Add(restart, 0, 1);
            var cancel = new Button { Text = "Отменить ожидание", AutoSize = true };
            cancel.Click += (s, e) => Close();
            body.Controls.Add(cancel, 0, 2);
            Controls.Add(body);
            timer.Tick += (s, e) => Tick();
            FormClosed += (s, e) => timer.Dispose();
            timer.Start();
        }

        void Tick()
        {
            try
            {
                bool running = Process.GetProcessesByName("Revit").Any();
                if (hostPid > 0)
                    try
                    {
                        running |= !Process.GetProcessById(hostPid).HasExited;
                    }
                    catch (ArgumentException) { }
                if (running)
                    return;
                timer.Stop();
                if (restore == null)
                    Installer.Apply(store, id);
                else
                    Installer.RestoreBackup(store, restore);
                if (restart.Checked)
                {
                    if (!File.Exists(revit))
                        throw new FileNotFoundException("Revit.exe не найден.");
                    Process.Start(
                        new ProcessStartInfo(revit)
                        {
                            UseShellExecute = true,
                            WindowStyle = ProcessWindowStyle.Hidden,
                        }
                    );
                }
                MessageBox.Show(
                    this,
                    "Версия установлена. Пользовательские настройки сохранены.",
                    "Обновление завершено"
                );
                Close();
            }
            catch (Exception ex)
            {
                timer.Stop();
                status.Text = "Установка не выполнена: " + ex.Message;
            }
        }
    }

    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                Func<string, string> value = name =>
                {
                    int index = Array.IndexOf(args, name);
                    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
                };
                var store = new UpdateStore(
                    value("--root")
                        ?? Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                            "Autodesk",
                            "Revit",
                            "Addins",
                            "2023",
                            "SectionCheck"
                        )
                );
                string id = value("--id");
                if (value("--zip") != null)
                    id = Installer.Import(value("--zip"), store).Id;
                if (id == null && value("--restore-backup") == null)
                {
                    using (
                        var embedded = System
                            .Reflection.Assembly.GetExecutingAssembly()
                            .GetManifestResourceStream("SectionCheck.InitialUpdate.zip")
                    )
                    {
                        if (embedded == null)
                            throw new ArgumentException("Укажите --id или --zip.");
                        string archive = Path.Combine(
                            Path.GetTempPath(),
                            "SectionCheck-" + Guid.NewGuid().ToString("N") + ".zip"
                        );
                        using (var output = File.Create(archive))
                            embedded.CopyTo(output);
                        try
                        {
                            id = Installer.Import(archive, store).Id;
                        }
                        finally
                        {
                            File.Delete(archive);
                        }
                    }
                }
                if (args.Contains("--apply-now"))
                {
                    if (value("--restore-backup") == null)
                        Installer.Apply(store, id);
                    else
                        Installer.RestoreBackup(store, value("--restore-backup"));
                    Console.WriteLine("Installed: " + id);
                    return 0;
                }
                Application.EnableVisualStyles();
                int pid;
                Int32.TryParse(value("--pid"), out pid);
                Application.Run(
                    new AssistantWindow(
                        store,
                        id,
                        pid,
                        value("--revit") ?? @"C:\Program Files\Autodesk\Revit 2023\Revit.exe",
                        args.Contains("--restart"),
                        value("--restore-backup")
                    )
                );
                return 0;
            }
            catch (Exception ex)
            {
                if (args.Contains("--apply-now"))
                    Console.Error.WriteLine(ex);
                else
                    MessageBox.Show(ex.Message, "Обновление не выполнено");
                return 1;
            }
        }
    }
}
