using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SectionCheck.Updates;

namespace SectionCheck.Loader
{
    public sealed class App : IExternalApplication, IExternalEventHandler
    {
        public static App Instance;
        public UpdateManager Manager;
        public string Root;
        public string LoaderHash;
        string restartNotice;
        System.Threading.Tasks.Task<PollResult> poll;
        DateTime pollStarted;
        bool pollExpired;

        sealed class PollResult
        {
            public UpdateManifest Manifest;
            public string Fingerprint;
        }

        ExternalEvent wake;
        UpdateWindow window;
        string pending;
        bool rollback;
        DateTime nextPoll;
        bool switching;
        PushButton mainButton;

        public Result OnStartup(UIControlledApplication application)
        {
            if (Instance != null)
                return Result.Succeeded;
            Root = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            LoaderHash = UpdateJson.Hash(Assembly.GetExecutingAssembly().Location);
            Manager = new UpdateManager(new UpdateStore(Root))
            {
                ConfigureCallback = new Action(ShowUpdates),
            };
            try
            {
                Manager.Start();
                var panel = application
                    .GetRibbonPanels()
                    .FirstOrDefault(p => p.Name == "Координация инженерных сетей")
                    ?? application.CreateRibbonPanel("Координация инженерных сетей");
                if (panel.GetItems().Any(i => i.Name == "SectionCheck"))
                    throw new InvalidOperationException(
                        "Уже зарегистрирована прежняя кнопка плагина. Оставьте один SectionCheck.addin и перезапустите Revit."
                    );
                var button = (PushButton)
                    panel.AddItem(
                        new PushButtonData(
                            "SectionCheck",
                            "\u200B",
                            Assembly.GetExecutingAssembly().Location,
                            typeof(OpenCommand).FullName
                        )
                    );
                mainButton = button;
                button.ToolTip =
                    "Координация инженерных сетей — " + Manager.Current.Manifest.Version;
                button.LargeImage = Icon(112);
                button.Image = Icon(16);
                var updatesPanel = application
                    .GetRibbonPanels()
                    .FirstOrDefault(p => p.Name == RibbonButtons.UpdatesPanelName)
                    ?? application.CreateRibbonPanel(RibbonButtons.UpdatesPanelName);
                RibbonButtons.AddUpdatesButton(
                    updatesPanel,
                    Assembly.GetExecutingAssembly().Location
                );
                Instance = this;
                wake = ExternalEvent.Create(this);
                application.Idling += OnIdle;
                SectionCheck.RibbonAppearance.Configure();
                Configure();
                Log("START " + Manager.Current.Manifest.Id);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                Log("START ERROR " + ex);
                TaskDialog.Show("Загрузчик координации", ex.Message);
                return Result.Failed;
            }
        }

        static System.Windows.Media.ImageSource Icon(int width)
        {
            using (
                var stream = Assembly
                    .GetExecutingAssembly()
                    .GetManifestResourceStream("SectionCheck.ButtonIcon.png")
            )
            {
                var icon = new System.Windows.Media.Imaging.BitmapImage();
                icon.BeginInit();
                icon.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                icon.DecodePixelWidth = width;
                icon.StreamSource = stream;
                icon.EndInit();
                icon.Freeze();
                return icon;
            }
        }

        public static bool Safe(UIApplication ui)
        {
            return ui != null
                && UpdateSafety.CanSwitch(
                    ui.Application.Documents.Cast<Document>()
                        .Select(d => new DocumentState
                        {
                            Linked = d.IsLinked,
                            Modifiable = d.IsModifiable,
                            ReadOnly = d.IsReadOnly,
                        })
                );
        }

        void Configure()
        {
            if (mainButton != null)
                mainButton.ToolTip =
                    "Координация инженерных сетей — " + Manager.Current.Manifest.Version;
        }

        public void Open(UIApplication ui)
        {
            if (switching)
                return;
            Manager.Current.Call("Open", ui, Path.Combine(Root, "settings.json"));
        }

        public void ShowUpdates()
        {
            if (window == null || window.IsDisposed)
                window = new UpdateWindow(this);
            window.Show();
            window.Activate();
            window.RefreshStatus();
        }

        public bool NeedsRestart(UpdateManifest m)
        {
            return m.RequiresRestart
                || m.LoaderApi != UpdateManager.Api
                || !String.IsNullOrEmpty(m.LoaderSha256)
                    && !String.Equals(
                        m.LoaderSha256,
                        LoaderHash,
                        StringComparison.OrdinalIgnoreCase
                    )
                || Manager.LoadedCount >= UpdateManager.MaximumLoads && Manager.WouldLoad(m);
        }

        public void Request(string id, bool undo)
        {
            if (pending != null || rollback)
                throw new InvalidOperationException(
                    "Обновление уже ожидает безопасного состояния Revit."
                );
            pending = id;
            rollback = undo;
            wake.Raise();
        }

        public void Execute(
            UIApplication ui
        ) { /* Activation occurs only on the next Idling callback, outside active native commands. */
        }

        public string GetName()
        {
            return "Безопасное переключение версии координации";
        }

        void OnIdle(object sender, Autodesk.Revit.UI.Events.IdlingEventArgs args)
        {
            SectionCheck.RibbonAppearance.OnIdle(sender, args);
            var ui = sender as UIApplication;
            if (ui == null || switching || !Safe(ui) || Manager.Current.Busy)
                return;
            if (poll != null)
            {
                if (DateTime.UtcNow - pollStarted > TimeSpan.FromSeconds(10) && !pollExpired)
                {
                    pollExpired = true;
                    Log(
                        "POLL TIMEOUT: результат будет отброшен; новый опрос ждёт завершения текущего."
                    );
                }
                if (poll.IsCompleted)
                {
                    var completed = poll;
                    poll = null;
                    try
                    {
                        var result = completed.GetAwaiter().GetResult();
                        if (
                            !pollExpired
                            && result != null
                            && pending == null
                            && !rollback
                            && Manager.Store.Read().LoadedFingerprint == result.Fingerprint
                            && Manager.IsNewer(result.Manifest)
                        )
                        {
                            if (NeedsRestart(result.Manifest))
                            {
                                if (restartNotice != result.Manifest.Id)
                                {
                                    restartNotice = result.Manifest.Id;
                                    Log("AVAILABLE RESTART REQUIRED " + restartNotice);
                                }
                            }
                            else
                                pending = result.Manifest.Id;
                        }
                    }
                    catch (Exception ex)
                    {
                        Log("POLL ERROR " + ex.Message);
                    }
                }
            }
            if (poll == null && DateTime.UtcNow >= nextPoll && pending == null && !rollback)
            {
                nextPoll = DateTime.UtcNow.AddSeconds(30);
                pollStarted = DateTime.UtcNow;
                pollExpired = false;
                var store = Manager.Store;
                poll = System.Threading.Tasks.Task.Factory.StartNew(() =>
                {
                    var state = store.Read();
                    if (state.Channel != "DEV" || !state.AutoDev)
                        return null;
                    var next = store.Available(state).FirstOrDefault();
                    if (next == null)
                        return null;
                    UpdateTrust.Verify(next, true);
                    next = store.Stage(Path.Combine(state.Feed, next.Id));
                    UpdateTrust.Verify(next, true);
                    return new PollResult
                    {
                        Manifest = next,
                        Fingerprint = state.LoadedFingerprint,
                    };
                });
            }
            if (pending == null && !rollback)
                return;
            string id = pending;
            bool undo = rollback;
            pending = null;
            rollback = false;
            switching = true;
            try
            {
                if (undo)
                    Manager.Rollback(() => Safe(ui));
                else
                {
                    if (NeedsRestart(Manager.Store.Get(id)))
                        throw new InvalidOperationException(
                            "Этот комплект требует помощника перезапуска."
                        );
                    Manager.Activate(id, true, () => Safe(ui));
                }
                Configure();
                Log("ACTIVE " + Manager.Current.Call("Diagnostics"));
                if (window != null && !window.IsDisposed)
                {
                    window.Message = "Версия применена. Откройте инструмент кнопкой координации.";
                    window.RefreshStatus();
                }
            }
            catch (Exception ex)
            {
                Log("SWITCH ERROR " + ex);
                if (window != null && !window.IsDisposed)
                {
                    window.Message = ex.Message;
                    window.RefreshStatus();
                }
                else
                    TaskDialog.Show("Обновление координации", ex.Message);
            }
            finally
            {
                switching = false;
            }
        }

        public void StartAssistant(string id, bool restart, bool backup = false)
        {
            string exe = Path.Combine(Root, "UpdateAssistant.exe");
            if (!File.Exists(exe))
                throw new FileNotFoundException("Помощник обновления не установлен.");
            if (id.IndexOf('"') >= 0)
                throw new ArgumentException("id");
            string helperFolder = Path.Combine(Root, "Helpers", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(helperFolder);
            string helperCopy = Path.Combine(helperFolder, "UpdateAssistant.exe");
            File.Copy(exe, helperCopy);
            string option = backup ? "--restore-backup" : "--id";
            var start = new System.Diagnostics.ProcessStartInfo(
                helperCopy,
                "--root \""
                    + Root
                    + "\" "
                    + option
                    + " \""
                    + id
                    + "\" --pid "
                    + System.Diagnostics.Process.GetCurrentProcess().Id
                    + (restart ? " --restart" : "")
            )
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            System.Diagnostics.Process.Start(start);
        }

        void Log(string message)
        {
            try
            {
                File.AppendAllText(
                    Path.Combine(Root, "updates.log"),
                    DateTime.UtcNow.ToString("o") + " " + message + Environment.NewLine
                );
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public Result OnShutdown(UIControlledApplication app)
        {
            app.Idling -= OnIdle;
            if (window != null)
                window.Dispose();
            if (Manager != null && Manager.Current != null)
                try
                {
                    Manager.Current.Call("Stop");
                }
                catch (Exception ex)
                {
                    Log("STOP ERROR " + ex);
                }
            if (wake != null)
                wake.Dispose();
            Instance = null;
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class OpenCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            try
            {
                App.Instance.Open(data.Application);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class UpdatesCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            App.Instance.ShowUpdates();
            return Result.Succeeded;
        }
    }
}
