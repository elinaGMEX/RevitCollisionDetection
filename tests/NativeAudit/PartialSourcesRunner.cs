using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Forms = System.Windows.Forms;

namespace PartialSourceAcceptance
{
    public sealed class Runner : IExternalEventHandler
    {
        public static Runner Last;
        ExternalEvent pending;
        Assembly product;
        string folder;
        readonly List<object> checks = new List<object>();
        Document source;
        int changes;

        public static string Start(string folder, string assemblyName)
        {
            Last = new Runner
            {
                folder = folder,
                product = AppDomain
                    .CurrentDomain.GetAssemblies()
                    .Single(a => a.GetName().Name == assemblyName),
            };
            Directory.CreateDirectory(folder);
            Last.pending = ExternalEvent.Create(Last);
            return Last.pending.Raise().ToString();
        }

        public string GetName()
        {
            return "Partial sources: real OV1 warning and available model run";
        }

        object Get(object value, string name)
        {
            return value.GetType().GetField(name).GetValue(value);
        }

        void Set(object value, string name, object data)
        {
            value.GetType().GetField(name).SetValue(value, data);
        }

        void Save(string name, object data)
        {
            File.WriteAllText(
                Path.Combine(folder, name),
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
        }

        void Changed(object sender, Autodesk.Revit.DB.Events.DocumentChangedEventArgs e)
        {
            if (e.GetDocument().Equals(source))
                changes++;
        }

        public void Execute(UIApplication app)
        {
            source = app.ActiveUIDocument.Document;
            bool modified = source.IsModified;
            int elements = new FilteredElementCollector(source).GetElementCount();
            app.Application.DocumentChanged += Changed;
            try
            {
                var config = Path.Combine(
                    Path.GetDirectoryName(
                        AppDomain
                            .CurrentDomain.GetAssemblies()
                            .Single(a => a.GetName().Name == "SectionCheck")
                            .Location
                    ),
                    "settings.json"
                );
                var settings = product
                    .GetType("SectionCheck.Settings")
                    .GetMethod("Load")
                    .Invoke(null, new object[] { config });
                var snapshot = product
                    .GetType("SectionCheck.SourceCatalog")
                    .GetMethod("Collect")
                    .Invoke(null, new object[] { source, settings });
                var required = product.GetType("SectionCheck.RequiredSources");
                var choices = required
                    .GetMethod("Suggest")
                    .Invoke(null, new object[] { snapshot, Get(settings, "ExpectedLinks") });
                var valid = (bool)
                    required
                        .GetMethod("ConfirmationValid")
                        .Invoke(
                            null,
                            new object[] { snapshot, choices, Get(snapshot, "Signature") }
                        );
                Check("Available composition can be confirmed", valid, null);
                Set(
                    settings,
                    "ExpectedLinks",
                    required.GetMethod("Files").Invoke(null, new[] { snapshot, choices })
                );
                Set(
                    settings,
                    "SourceRoleFiles",
                    required.GetMethod("RoleFiles").Invoke(null, new[] { snapshot, choices })
                );
                var sourceFormType = product.GetType("SectionCheck.SourceSelectionForm");
                using (
                    var dialog = (Forms.Form)
                        Activator.CreateInstance(
                            sourceFormType,
                            new object[] { snapshot, settings }
                        )
                )
                {
                    var buttons = Descendants(dialog).OfType<Forms.Button>().ToList();
                    Check(
                        "Continue button enabled with missing OV1",
                        buttons.Any(b => b.Text == "Продолжить с доступными моделями" && b.Enabled),
                        buttons.Select(b => b.Text).ToArray()
                    );
                }
                var floor = new FilteredElementCollector(source)
                    .OfClass(typeof(Level))
                    .Cast<Level>()
                    .Single(l => l.Name == "04_Этаж(+10,200)");
                Set(settings, "SelectedLevelKeys", new List<string> { floor.UniqueId });
                Set(settings, "CheckAllFloors", false);
                Set(settings, "MaxRunSeconds", 120);
                var report = product
                    .GetType("SectionCheck.Engine")
                    .GetMethod("Run")
                    .Invoke(null, new object[] { source, "11", settings, null, null });
                Save("report.json", report);
                Check(
                    "Calculation completed with missing source",
                    !(bool)Get(report, "Cancelled"),
                    Get(report, "Status")
                );
                Check(
                    "Available geometry was checked",
                    (int)Get(report, "TestedPairs") > 0,
                    Get(report, "TestedPairs")
                );
                var missing = ((IList)Get(report, "CoverageIssues"))
                    .Cast<object>()
                    .Where(i => (string)Get(i, "Code") == "required_source_missing_ОВ1")
                    .ToList();
                Check(
                    "OV1 explicitly not loaded and not checked",
                    missing.Count == 1
                        && ((string)Get(missing[0], "Description")).Contains("не проверена"),
                    missing
                );
                Check(
                    "Partial result is not reported as complete",
                    (string)Get(report, "Status") == "Проверка неполная",
                    Get(report, "Status")
                );
                var controller = Activator.CreateInstance(
                    product.GetType("SectionCheck.CheckController"),
                    BindingFlags.Instance | BindingFlags.NonPublic,
                    null,
                    new object[] { source },
                    null
                );
                var formType = product.GetType("SectionCheck.CheckForm");
                var form = (Forms.Form)
                    Activator.CreateInstance(formType, new object[] { app, controller, config });
                try
                {
                    formType.GetMethod("LoadReport").Invoke(form, new object[] { report, null });
                    var panel = (Forms.FlowLayoutPanel)
                        formType
                            .GetField(
                                "missingSystems",
                                BindingFlags.Instance | BindingFlags.NonPublic
                            )
                            .GetValue(form);
                    Check(
                        "Result banner contains red OV1 warning",
                        panel
                            .Controls.OfType<Forms.Label>()
                            .Any(l =>
                                l.Text.Contains("ОВ1")
                                && l.Text.Contains("не проверена")
                                && l.ForeColor == System.Drawing.Color.DarkRed
                            ),
                        panel.Controls.OfType<Forms.Label>().Select(l => l.Text).ToArray()
                    );
                }
                finally
                {
                    formType.GetField("AllowClose").SetValue(form, true);
                    form.Dispose();
                }
            }
            catch (Exception ex)
            {
                Check("Native partial source acceptance", false, ex.ToString());
            }
            finally
            {
                app.Application.DocumentChanged -= Changed;
                Check(
                    "Working model unchanged",
                    changes == 0
                        && elements == new FilteredElementCollector(source).GetElementCount()
                        && modified == source.IsModified,
                    new { changes, Modified = source.IsModified }
                );
            }
        }

        static IEnumerable<Forms.Control> Descendants(Forms.Control root)
        {
            foreach (Forms.Control child in root.Controls)
            {
                yield return child;
                foreach (var nested in Descendants(child))
                    yield return nested;
            }
        }
    }
}
