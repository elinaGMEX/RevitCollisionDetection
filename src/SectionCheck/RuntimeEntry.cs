using System;
using System.Linq;
using System.Reflection;
using Autodesk.Revit.UI;

namespace SectionCheck
{
    // Stable reflection boundary. No ribbon registration or event subscription in Probe/Configure.
    public static class RuntimeEntry
    {
        public static Action ShowUpdates;
        static int uiDepth;

        public static void BeginUi()
        {
            uiDepth++;
        }

        public static void EndUi()
        {
            uiDepth--;
        }

        public static string Probe()
        {
            return Assembly
                .GetExecutingAssembly()
                .GetName()
                .Name.Replace("SectionCheck.Runtime.", "");
        }

        public static bool Busy()
        {
            return uiDepth > 0
                || CheckController.AnyBusy
                || EscapeReset.IsPending
                || System
                    .Windows.Forms.Application.OpenForms.Cast<System.Windows.Forms.Form>()
                    .Any(f =>
                        f.Modal
                        && (
                            f.GetType().Assembly == typeof(RuntimeEntry).Assembly
                            || f.Owner != null
                                && f.Owner.GetType().Assembly == typeof(RuntimeEntry).Assembly
                        )
                    );
        }

        public static void Configure(Action showUpdates)
        {
            ShowUpdates = showUpdates;
        }

        public static void Open(UIApplication application, string settingsPath)
        {
            if (application.ActiveUIDocument == null)
            {
                TaskDialog.Show("Координация инженерных сетей", "Откройте проект Revit.");
                return;
            }
            CheckController.Open(application, settingsPath);
        }

        public static void Stop()
        {
            if (Busy())
                throw new InvalidOperationException("Выполняется команда плагина.");
            CheckController.CloseAll();
            Visualization.ClearAll();
            EscapeReset.Stop();
            ShowUpdates = null;
        }

        public static string Diagnostics()
        {
            return Json.Write(
                new
                {
                    Build = Probe(),
                    Version = Assembly.GetExecutingAssembly().GetName().Version.ToString(),
                    Mvid = Assembly
                        .GetExecutingAssembly()
                        .ManifestModule.ModuleVersionId.ToString(),
                    Sessions = CheckController.SessionCount,
                    LastOpenMilliseconds = CheckController.LastOpenMilliseconds,
                    Busy = Busy(),
                    EscapeHook = EscapeReset.IsRunning,
                    Overlay = Visualization.HasDisplay,
                    Windows = System
                        .Windows.Forms.Application.OpenForms.Cast<System.Windows.Forms.Form>()
                        .Count(f => f.GetType().Assembly == Assembly.GetExecutingAssembly()),
                }
            );
        }
    }
}
