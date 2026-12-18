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

namespace Ux16Acceptance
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
            return "UX 0.1.16: actual section 9 and view navigation acceptance";
        }

        object Get(object value, string name)
        {
            return value.GetType().GetField(name).GetValue(value);
        }

        void Set(object value, string name, object data)
        {
            value.GetType().GetField(name).SetValue(value, data);
        }

        object Private(object value, string name)
        {
            return value
                .GetType()
                .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(value);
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
            Forms.Form form = null;
            try
            {
                var installed = AppDomain
                    .CurrentDomain.GetAssemblies()
                    .Single(a => a.GetName().Name == "SectionCheck");
                var config = Path.Combine(folder, "isolated-settings.json");
                File.Copy(
                    Path.Combine(Path.GetDirectoryName(installed.Location), "settings.json"),
                    config,
                    true
                );
                var settings = product
                    .GetType("SectionCheck.Settings")
                    .GetMethod("Load")
                    .Invoke(null, new object[] { config });
                var level = new FilteredElementCollector(source)
                    .OfClass(typeof(Level))
                    .Cast<Level>()
                    .Single(l => l.Name == "-01_Подвал(-3,050)");
                Set(settings, "SelectedLevelKeys", new List<string> { level.UniqueId });
                Set(settings, "CheckAllFloors", false);
                Set(settings, "MaxRunSeconds", 120);
                object report;
                var saved = Path.Combine(folder, "section-9-report.json");
                if (File.Exists(saved))
                    report = product
                        .GetType("SectionCheck.Json")
                        .GetMethod("Read")
                        .MakeGenericMethod(product.GetType("SectionCheck.CheckReport"))
                        .Invoke(null, new object[] { File.ReadAllText(saved) });
                else
                {
                    report = product
                        .GetType("SectionCheck.Engine")
                        .GetMethod("Run")
                        .Invoke(null, new object[] { source, "9", settings, null, null });
                    Save("section-9-report.json", report);
                }
                Check(
                    "Full section 9 calculation completed",
                    !(bool)Get(report, "Cancelled"),
                    Get(report, "Status")
                );
                Check(
                    "Section 9 geometry was checked",
                    (int)Get(report, "TestedPairs") > 0,
                    Get(report, "TestedPairs")
                );
                var controller = Activator.CreateInstance(
                    product.GetType("SectionCheck.CheckController"),
                    BindingFlags.Instance | BindingFlags.NonPublic,
                    null,
                    new object[] { source },
                    null
                );
                var type = product.GetType("SectionCheck.CheckForm");
                form = (Forms.Form)
                    Activator.CreateInstance(type, new object[] { app, controller, config });
                form.Show();
                Forms.Application.DoEvents();
                type.GetMethod("LoadReport").Invoke(form, new object[] { report, null });
                form.PerformLayout();
                form.Refresh();
                Forms.Application.DoEvents();
                var buttons = (IList)Private(form, "categoryButtons");
                Check("All ten groups visible", buttons.Count == 10, buttons.Count);
                Check("Groups start collapsed", (int)Private(form, "expanded") == -1, null);
                Check(
                    "Counts use emphasis renderer",
                    buttons.Cast<object>().All(b => b.GetType().Name == "CategoryHeaderButton"),
                    null
                );
                Check(
                    "Evacuation heading simplified",
                    buttons
                        .Cast<Forms.Button>()
                        .Single(b => (int)b.Tag == 8)
                        .Text.Contains("Пути эвакуации")
                        && !buttons
                            .Cast<Forms.Button>()
                            .Single(b => (int)b.Tag == 8)
                            .Text.Contains("Коллизии с"),
                    null
                );
                var allControls = Descendants(form).ToList();
                var run = allControls
                    .OfType<Forms.Button>()
                    .Single(b => b.Text == "Запустить проверку");
                var selectors = ((Forms.Control)Private(form, "floorList")).Parent;
                Check(
                    "Main buttons below selectors",
                    run.PointToScreen(System.Drawing.Point.Empty).Y
                        >= selectors.PointToScreen(new System.Drawing.Point(0, selectors.Height)).Y,
                    null
                );
                var warnings = (Forms.FlowLayoutPanel)Private(form, "missingSystems");
                var results = (Forms.SplitContainer)Private(form, "resultSplit");
                Check(
                    "Warnings below results",
                    warnings.PointToScreen(System.Drawing.Point.Empty).Y
                        >= results.PointToScreen(new System.Drawing.Point(0, results.Height)).Y,
                    null
                );
                var ov1 = warnings
                    .Controls.OfType<Forms.Label>()
                    .Where(l => l.Text.Contains("ОВ1"))
                    .ToList();
                Check(
                    "OV1 warning appears once",
                    ov1.Count <= 1,
                    ov1.Select(l => l.Text).ToArray()
                );
                Check(
                    "Warnings remain red",
                    warnings
                        .Controls.OfType<Forms.Label>()
                        .All(l => l.ForeColor == System.Drawing.Color.DarkRed),
                    null
                );
                var tabs = (Forms.TabControl)Private(form, "specialistTabs");
                for (int index = 1; index < 4; index++)
                {
                    tabs.SelectedIndex = index;
                    Forms.Application.DoEvents();
                    Check(
                        "All specialist groups visible " + tabs.SelectedTab.Text,
                        ((IList)Private(form, "categoryButtons")).Count == 7,
                        ((IList)Private(form, "categoryButtons")).Count
                    );
                }
                tabs.SelectedIndex = 0;
                Forms.Application.DoEvents();
                using (var bitmap = new System.Drawing.Bitmap(form.Width, form.Height))
                {
                    form.DrawToBitmap(
                        bitmap,
                        new System.Drawing.Rectangle(0, 0, bitmap.Width, bitmap.Height)
                    );
                    bitmap.Save(
                        Path.Combine(folder, "window-after.png"),
                        System.Drawing.Imaging.ImageFormat.Png
                    );
                }
                var issue = ((IList)Get(report, "Remaining"))
                    .Cast<object>()
                    .First(i => Get(i, "A") != null && Get(i, "B") != null);
                int before = ((IList)Private(form, "allRows")).Count;
                string finished = (string)Get(report, "FinishedUtc");
                var exclusions = product.GetType("SectionCheck.UxExclusions");
                var added = exclusions
                    .GetMethod("Add")
                    .Invoke(
                        null,
                        new object[]
                        {
                            settings,
                            report,
                            issue,
                            "Контрольный тест — только в изолированном файле",
                        }
                    );
                product
                    .GetType("SectionCheck.StateStore")
                    .GetMethod("SaveSettings")
                    .Invoke(null, new object[] { config, settings });
                type.GetMethod(
                        "RefreshDisplayedExclusions",
                        BindingFlags.Instance | BindingFlags.NonPublic
                    )
                    .Invoke(form, new object[] { settings });
                Check(
                    "Exclude removes one row without recheck",
                    ((IList)Private(form, "allRows")).Count == before - 1
                        && finished == (string)Get(report, "FinishedUtc"),
                    new { Before = before, After = ((IList)Private(form, "allRows")).Count }
                );
                type.GetField("lastExclusions", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(form, added);
                type.GetMethod("UndoLastExclusion", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(form, new object[] { form, EventArgs.Empty });
                Check(
                    "Undo restores cached row without recheck",
                    ((IList)Private(form, "allRows")).Count == before
                        && finished == (string)Get(report, "FinishedUtc"),
                    null
                );
                ((IDictionary)Get(settings, "SummaryPlans")).Clear();
                var point = (double[])Get(issue, "PointMm");
                if (point == null)
                    throw new InvalidOperationException(
                        "Reference collision has no navigation point."
                    );
                var xyz = new XYZ(point[0] / 304.8, point[1] / 304.8, point[2] / 304.8);
                var visualization = product.GetType("SectionCheck.Visualization");
                var target = (ViewPlan)
                    visualization
                        .GetMethod("FindPlanForLevel", BindingFlags.Static | BindingFlags.NonPublic)
                        .Invoke(
                            null,
                            new object[]
                            {
                                app.ActiveUIDocument,
                                xyz,
                                "9",
                                settings,
                                level.UniqueId,
                            }
                        );
                Check(
                    "Actual coordination plan selected via metadata",
                    target.Id.IntegerValue == 1289600,
                    target.Name
                );
                var general = source.GetElement(new ElementId(1622763)) as ViewPlan;
                app.ActiveUIDocument.ActiveView = general;
                foreach (
                    var view in app
                        .ActiveUIDocument.GetOpenUIViews()
                        .Where(v => v.ViewId == target.Id)
                        .ToList()
                )
                    view.Close();
                bool wasClosed = !app
                    .ActiveUIDocument.GetOpenUIViews()
                    .Any(v => v.ViewId == target.Id);
                Check("Summary deliberately closed before navigation", wasClosed, null);
                bool shown = (bool)
                    visualization
                        .GetMethod("Show")
                        .Invoke(null, new object[] { app, issue, report, settings });
                Check(
                    "Closed summary opened instead of formatted general",
                    shown && source.ActiveView.Id == target.Id,
                    source.ActiveView.Name
                );
                visualization.GetMethod("Clear").Invoke(null, new object[] { source });
                source.ExportImage(
                    new ImageExportOptions
                    {
                        ExportRange = ExportRange.CurrentView,
                        FilePath = Path.Combine(folder, "summary-opened"),
                        HLRandWFViewsFileType = ImageFileType.PNG,
                        ShadowViewsFileType = ImageFileType.PNG,
                        ZoomType = ZoomFitType.FitToPage,
                        ImageResolution = ImageResolution.DPI_150,
                        PixelSize = 1400,
                    }
                );
            }
            catch (Exception ex)
            {
                Check("Native acceptance execution", false, ex.ToString());
            }
            finally
            {
                if (form != null)
                {
                    form.GetType().GetField("AllowClose").SetValue(form, true);
                    form.Dispose();
                }
                app.Application.DocumentChanged -= Changed;
                Check(
                    "No working model modifications",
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
