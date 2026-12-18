using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace SectionCheck
{
    internal sealed class CheckController : IExternalEventHandler, IDisposable
    {
        static readonly Dictionary<Document, CheckController> sessions =
            new Dictionary<Document, CheckController>();
        public static bool AnyBusy
        {
            get { return sessions.Values.Any(s => s.IsBusy || s.HasPendingExclusions); }
        }
        public static int SessionCount
        {
            get { return sessions.Count; }
        }
        public static long LastOpenMilliseconds { get; private set; }
        readonly Document document;
        Autodesk.Revit.ApplicationServices.Application application;
        ExternalEvent externalEvent;
        Action<UIApplication> pending;
        bool disposed,
            closing;
        bool pendingRequiresActiveDocument = true;
        public ProjectExclusionState SharedExclusions { get; private set; }
        ExclusionDraft exclusionDraft;
        public bool HasPendingExclusions
        {
            get { return exclusionDraft != null && exclusionDraft.Dirty; }
        }
        public int PendingExclusionCount
        {
            get { return exclusionDraft == null ? 0 : exclusionDraft.Count; }
        }

        Settings SavedProjectSettings(string path)
        {
            var settings = Settings.Load(path);
            ProjectExclusionData.Apply(settings, Identity.Model(document), SharedExclusions);
            return settings;
        }

        public Settings ProjectSettings(string path)
        {
            var settings = SavedProjectSettings(path);
            if (exclusionDraft != null)
            {
                string model = Identity.Model(document);
                var merged = exclusionDraft.Merge(
                    settings.Exclusions.Where(e => e.Model == model),
                    false
                );
                settings.Exclusions.RemoveAll(e => e.Model == model);
                settings.Exclusions.AddRange(merged);
            }
            return settings;
        }

        public void StageProjectExclusions(Settings settings)
        {
            string model = Identity.Model(document);
            if (exclusionDraft == null)
                exclusionDraft = new ExclusionDraft(
                    SavedProjectSettings(Form.ConfigPath).Exclusions.Where(e => e.Model == model)
                );
            exclusionDraft.Stage(settings.Exclusions.Where(e => e.Model == model));
            Form.UpdateExclusionState();
        }

        public void CommitExclusions()
        {
            if (!HasPendingExclusions)
                return;
            SharedExclusions = ProjectExclusions.Read(document);
            string model = Identity.Model(document);
            var merged = exclusionDraft.Merge(
                SavedProjectSettings(Form.ConfigPath).Exclusions.Where(e => e.Model == model),
                true
            );
            SharedExclusions = ProjectExclusions.Write(
                document,
                SharedExclusions,
                ProjectExclusionData.Replace(SharedExclusions, model, merged)
            );
            exclusionDraft = null;
            Form.UpdateExclusionState();
            Form.RefreshProjectExclusions();
        }

        public int MigrateLocalExclusions(string path)
        {
            if (document.IsReadOnly || document.IsLinked)
                throw new InvalidOperationException(
                    "Перенос исключений доступен только в основной модели с правом записи."
                );
            var settings = Settings.Load(path);
            var legacy = new ProjectExclusionState { Model = Identity.LegacyModel(document) };
            legacy.Decisions = settings
                .Exclusions.Where(e => e.Model == legacy.Model)
                .Select(e => new ProjectExclusionDecision
                {
                    Pair = e,
                    Excluded = true,
                    ChangedUtc = e.CreatedUtc,
                    ChangedBy = e.Author,
                })
                .ToList();
            var rebased = ProjectExclusionData.Rebase(
                legacy,
                legacy.Model,
                Identity.Model(document)
            );
            var next = ProjectExclusionData.Migrate(
                SharedExclusions,
                Identity.Model(document),
                settings.Exclusions.Concat(rebased.Decisions.Select(d => d.Pair))
            );
            int count =
                next.Decisions.Count
                - (SharedExclusions == null ? 0 : SharedExclusions.Decisions.Count);
            if (count > 0)
            {
                var current = ProjectSettings(path);
                var merged = ProjectExclusionData.Migrate(
                    ProjectExclusionData.Replace(
                        SharedExclusions,
                        Identity.Model(document),
                        current.Exclusions
                    ),
                    Identity.Model(document),
                    next.Decisions.Where(d => d.Excluded).Select(d => d.Pair)
                );
                ProjectExclusionData.Apply(current, Identity.Model(document), merged);
                StageProjectExclusions(current);
            }
            return count;
        }

        public int ImportProjectExclusions(string json)
        {
            var settings = ProjectSettings(Form.ConfigPath);
            string model = Identity.Model(document);
            var current = ProjectExclusionData.Replace(
                SharedExclusions,
                model,
                settings.Exclusions
            );
            var next = ProjectExclusionData.Import(current, model, json);
            int count = next.Decisions.Count - current.Decisions.Count;
            if (count > 0)
            {
                ProjectExclusionData.Apply(settings, model, next);
                StageProjectExclusions(settings);
            }
            return count;
        }

        public CheckForm Form { get; private set; }
        public bool IsBusy
        {
            get { return pending != null || executing; }
        }
        bool executing;

        CheckController(Document doc)
        {
            document = doc;
        }

        public static CheckController Open(UIApplication app, string configPath)
        {
            var startup = System.Diagnostics.Stopwatch.StartNew();
            configPath = ResolveConfigPath(configPath);
            EscapeReset.Start();
            var doc = app.ActiveUIDocument.Document;
            CheckController existing;
            if (sessions.TryGetValue(doc, out existing) && !existing.Form.IsDisposed)
            {
                existing.SharedExclusions = ProjectExclusions.Read(doc);
                existing.Form.RefreshProjectExclusions();
                if (existing.Form.WindowState == FormWindowState.Minimized)
                    existing.Form.WindowState = FormWindowState.Normal;
                existing.Form.Show();
                existing.Form.Activate();
                WindowLayout.Restore(existing.Form);
                LastOpenMilliseconds = startup.ElapsedMilliseconds;
                return existing;
            }
            Visualization.Clear(doc);
            var controller = new CheckController(doc);
            try
            {
                controller.externalEvent = ExternalEvent.Create(controller);
                controller.SharedExclusions = ProjectExclusions.Read(doc);
                controller.application = app.Application;
                controller.application.DocumentClosing += controller.OnDocumentClosing;
                controller.application.DocumentSavingAs += controller.OnDocumentSavingAs;
                controller.application.DocumentSavedAs += controller.OnDocumentSavedAs;
                controller.Form = new CheckForm(app, controller, configPath);
                sessions[doc] = controller;
                controller.Form.Show(new RevitOwner(app.MainWindowHandle));
                LastOpenMilliseconds = startup.ElapsedMilliseconds;
                return controller;
            }
            catch
            {
                if (controller.Form != null)
                    controller.Form.Dispose();
                controller.Dispose();
                if (sessions.Count == 0 && !Visualization.HasDisplay)
                    EscapeReset.Stop();
                throw;
            }
        }

        internal static string ResolveConfigPath(string path)
        {
            return path
                ?? System.IO.Path.Combine(
                    System.IO.Path.GetDirectoryName(typeof(CheckController).Assembly.Location),
                    "settings.json"
                );
        }

        void OnDocumentSavedAs(
            object sender,
            Autodesk.Revit.DB.Events.DocumentSavedAsEventArgs args
        )
        {
            if (args.Document.Equals(document))
                CloseSession();
        }

        void OnDocumentSavingAs(
            object sender,
            Autodesk.Revit.DB.Events.DocumentSavingAsEventArgs args
        )
        {
            if (args.Document.Equals(document) && HasPendingExclusions)
            {
                args.Cancel();
                Form.SetMessage(
                    "Сначала сохраните изменения исключений кнопкой «Сохранить исключения» в окне координации, затем повторите «Сохранить как»."
                );
            }
        }

        void OnDocumentClosing(
            object sender,
            Autodesk.Revit.DB.Events.DocumentClosingEventArgs args
        )
        {
            if (!args.Document.Equals(document))
                return;
            if (HasPendingExclusions)
            {
                args.Cancel();
                Form.SetMessage(
                    "Закрытие документа отменено: сохраните изменения исключений в окне координации."
                );
                return;
            }
            CloseSession();
        }

        void CloseSession()
        {
            Visualization.Clear(document);
            Form.AllowClose = true;
            Form.Close();
            Dispose();
        }

        public bool Submit(Action<UIApplication> action, bool requireActiveDocument = true)
        {
            if (disposed || IsBusy)
                return false;
            pending = action;
            pendingRequiresActiveDocument = requireActiveDocument;
            Form.SetBusy(true);
            try
            {
                var result = externalEvent.Raise();
                if (
                    result == ExternalEventRequest.Accepted
                    || result == ExternalEventRequest.Pending
                )
                    return true;
                pending = null;
                Form.SetBusy(false);
                Form.SetMessage(
                    "Revit пока не принял команду. Повторите после завершения текущего действия."
                );
                return false;
            }
            catch (Exception ex)
            {
                pending = null;
                Form.SetBusy(false);
                Form.SetMessage(ex.Message);
                return false;
            }
        }

        public void Execute(UIApplication app)
        {
            if (disposed || pending == null)
                return;
            var action = pending;
            bool requireActiveDocument = pendingRequiresActiveDocument;
            pending = null;
            executing = true;
            try
            {
                if (
                    !document.IsValidObject
                    || requireActiveDocument
                        && (
                            app.ActiveUIDocument == null
                            || !app.ActiveUIDocument.Document.Equals(document)
                        )
                )
                {
                    Form.SetMessage("Для этой проверки активируйте исходный проект Revit.");
                    return;
                }
                if (!closing)
                    SharedExclusions = ProjectExclusions.Read(document);
                action(app);
            }
            catch (Exception ex)
            {
                Form.SetMessage(
                    "Не удалось выполнить команду: " + (ex.InnerException ?? ex).Message
                );
            }
            finally
            {
                executing = false;
                closing = false;
                if (!Form.IsDisposed)
                    Form.SetBusy(false);
            }
        }

        public void RequestClose()
        {
            if (disposed)
                return;
            if (IsBusy)
            {
                Form.SetMessage("Дождитесь завершения команды или нажмите «Отменить проверку».");
                return;
            }
            if (HasPendingExclusions && !Form.ConfirmSaveExclusions())
                return;
            closing = true;
            if (
                !Submit(
                    ui =>
                    {
                        CommitExclusions();
                        CloseSession();
                    },
                    false
                )
            )
                closing = false;
        }

        public string GetName()
        {
            return "Координация инженерных сетей";
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            if (application != null)
            {
                application.DocumentClosing -= OnDocumentClosing;
                application.DocumentSavingAs -= OnDocumentSavingAs;
                application.DocumentSavedAs -= OnDocumentSavedAs;
                application = null;
            }
            pending = null;
            sessions.Remove(document);
            Visualization.Clear(document);
            if (externalEvent != null)
            {
                externalEvent.Dispose();
                externalEvent = null;
            }
        }

        public static void CloseAll()
        {
            foreach (var session in sessions.Values.ToList())
            {
                session.Form.AllowClose = true;
                session.Form.Close();
                session.Dispose();
            }
            sessions.Clear();
        }

        public static void DisplayError(Document doc, string error)
        {
            CheckController session;
            if (sessions.TryGetValue(doc, out session) && !session.Form.IsDisposed)
                session.Form.SetMessage(error);
        }

        public static void DisplayCleared(Document doc)
        {
            CheckController session;
            if (sessions.TryGetValue(doc, out session) && !session.Form.IsDisposed)
                session.Form.SetMessage(
                    "Подсветка сброшена клавишей Escape. Список коллизий сохранён."
                );
        }

        sealed class RevitOwner : IWin32Window
        {
            public IntPtr Handle { get; private set; }

            public RevitOwner(IntPtr handle)
            {
                Handle = handle;
            }
        }
    }
}
