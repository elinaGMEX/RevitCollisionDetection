using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
using Autodesk.Revit.UI;

namespace PendingFormAcceptance
{
    public sealed class Runner : IExternalEventHandler
    {
        public static Runner Last;
        ExternalEvent pending;
        Assembly product;
        string folder;
        readonly List<object> checks = new List<object>();

        public static string Start(string folder, string assemblyName)
        {
            Last = new Runner
            {
                folder = folder,
                product = AppDomain
                    .CurrentDomain.GetAssemblies()
                    .Single(a => a.GetName().Name == assemblyName),
            };
            Last.pending = ExternalEvent.Create(Last);
            return Last.pending.Raise().ToString();
        }

        public string GetName()
        {
            return "Collapsed results and evacuation tab acceptance";
        }

        void Check(string name, bool pass)
        {
            checks.Add(new { Name = name, Pass = pass });
            File.WriteAllText(
                Path.Combine(folder, "form-checks.json"),
                new JavaScriptSerializer().Serialize(checks)
            );
        }

        public void Execute(UIApplication app)
        {
            object form = null;
            var type = product.GetType("SectionCheck.CheckForm");
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            try
            {
                var controller = Activator.CreateInstance(
                    product.GetType("SectionCheck.CheckController"),
                    flags,
                    null,
                    new object[] { app.ActiveUIDocument.Document },
                    null
                );
                var config = Path.Combine(
                    Path.GetDirectoryName(
                        AppDomain
                            .CurrentDomain.GetAssemblies()
                            .Single(a => a.GetName().Name == "SectionCheck")
                            .Location
                    ),
                    "settings.json"
                );
                form = Activator.CreateInstance(type, new object[] { app, controller, config });
                var report = product
                    .GetType("SectionCheck.Json")
                    .GetMethod("Read")
                    .MakeGenericMethod(product.GetType("SectionCheck.CheckReport"))
                    .Invoke(
                        null,
                        new object[]
                        {
                            File.ReadAllText(
                                Path.Combine(folder, "fourth-floor", "fourth-floor-report.json")
                            ),
                        }
                    );
                var load = type.GetMethod("LoadReport");
                var expanded = type.GetField("expanded", flags);
                load.Invoke(form, new object[] { report, null });
                Check("All groups collapsed after result", (int)expanded.GetValue(form) == -1);
                var buttons = (IList)type.GetField("categoryButtons", flags).GetValue(form);
                int index = (int)buttons[0].GetType().GetProperty("Tag").GetValue(buttons[0], null);
                type.GetMethod("ToggleCategory").Invoke(form, new object[] { index });
                Check("User can expand a group", (int)expanded.GetValue(form) == index);
                type.GetMethod("ApplyFilters", flags).Invoke(form, null);
                Check(
                    "Filter preserves manually opened group",
                    (int)expanded.GetValue(form) == index
                );
                load.Invoke(form, new object[] { report, null });
                Check("Repeat result collapses old group", (int)expanded.GetValue(form) == -1);
                type.GetMethod("ApplyFilters", flags).Invoke(form, null);
                Check("Filters retain collapsed state", (int)expanded.GetValue(form) == -1);
                var tabs = type.GetField("specialistTabs", flags).GetValue(form);
                for (int tab = 0; tab < 4; tab++)
                {
                    tabs.GetType().GetProperty("SelectedIndex").SetValue(tabs, tab, null);
                    buttons = (IList)type.GetField("categoryButtons", flags).GetValue(form);
                    Check(
                        "Evacuation group present in tab " + tab,
                        buttons
                            .Cast<object>()
                            .Any(b => (int)b.GetType().GetProperty("Tag").GetValue(b, null) == 8)
                    );
                    Check("Tab groups stay collapsed " + tab, (int)expanded.GetValue(form) == -1);
                }
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(folder, "form-error.txt"), ex.ToString());
                Check("Form acceptance execution", false);
            }
            finally
            {
                if (form != null)
                {
                    type.GetField("AllowClose").SetValue(form, true);
                    ((IDisposable)form).Dispose();
                }
            }
        }
    }
}
