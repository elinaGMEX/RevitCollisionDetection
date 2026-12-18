using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace PendingAcceptance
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
            return "Pending connected assembly and fourth floor acceptance";
        }

        object New(string name)
        {
            return Activator.CreateInstance(product.GetType("SectionCheck." + name), true);
        }

        object Get(object value, string name)
        {
            return value.GetType().GetField(name).GetValue(value);
        }

        void Set(object value, string name, object data)
        {
            value.GetType().GetField(name).SetValue(value, data);
        }

        int Count(object value, string name)
        {
            return ((IList)Get(value, name)).Count;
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
            Save("acceptance-checks.json", checks);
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
                var settings = product
                    .GetType("SectionCheck.Settings")
                    .GetMethod("Load")
                    .Invoke(
                        null,
                        new object[]
                        {
                            Path.Combine(
                                Path.GetDirectoryName(
                                    AppDomain
                                        .CurrentDomain.GetAssemblies()
                                        .Single(a => a.GetName().Name == "SectionCheck")
                                        .Location
                                ),
                                "settings.json"
                            ),
                        }
                    );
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
                Save("fourth-floor-report.json", report);
                Check(
                    "Only fourth floor was checked",
                    ((IList)Get(report, "SelectedFloors")).Count == 1
                        && ((IList)Get(report, "SelectedFloors"))
                            .Cast<object>()
                            .All(f => (string)Get(f, "Key") == floor.UniqueId),
                    Get(report, "SelectedFloors")
                );
                Check(
                    "Fourth floor scope exists",
                    (bool)Get(report, "ScopeConfirmed"),
                    Get(report, "ScopeSource")
                );
                Check(
                    "Fourth floor run completed",
                    !(bool)Get(report, "Cancelled"),
                    Get(report, "Status")
                );
                var pair = ((IList)Get(report, "Remaining"))
                    .Cast<object>()
                    .Concat(((IList)Get(report, "Unverified")).Cast<object>())
                    .Concat(((IList)Get(report, "Touches")).Cast<object>())
                    .FirstOrDefault(i => Get(i, "A") != null && Get(i, "B") != null);
                if (pair == null)
                    throw new InvalidOperationException(
                        "No actual pair available for fourth floor navigation test."
                    );
                var view = new FilteredElementCollector(source)
                    .OfClass(typeof(ViewPlan))
                    .Cast<ViewPlan>()
                    .Single(v => !v.IsTemplate && v.GenLevel != null && v.GenLevel.Id == floor.Id);
                bool wasOpen = app.ActiveUIDocument.GetOpenUIViews().Any(v => v.ViewId == view.Id);
                Save(
                    "navigation-before.json",
                    new
                    {
                        Active = source.ActiveView.Name,
                        Target = view.Name,
                        WasOpen = wasOpen,
                    }
                );
                bool shown = (bool)
                    product
                        .GetType("SectionCheck.Visualization")
                        .GetMethod("Show")
                        .Invoke(null, new object[] { app, pair, report, settings });
                Check(
                    "Fourth floor plan activated",
                    shown && source.ActiveView.Id == view.Id,
                    source.ActiveView.Name
                );
                Check(
                    "Fourth floor UI view opened",
                    app.ActiveUIDocument.GetOpenUIViews().Any(v => v.ViewId == view.Id),
                    new { WasOpen = wasOpen, NowOpen = true }
                );
                product
                    .GetType("SectionCheck.Visualization")
                    .GetMethod("Clear")
                    .Invoke(null, new object[] { source });
            }
            catch (Exception ex)
            {
                Check("Acceptance execution", false, ex.ToString());
            }
            finally
            {
                app.Application.DocumentChanged -= Changed;
                Check("No working model change events", changes == 0, changes);
                Check(
                    "Element count unchanged",
                    elements == new FilteredElementCollector(source).GetElementCount(),
                    elements
                );
                Check("Modified flag unchanged", modified == source.IsModified, source.IsModified);
            }
        }
    }
}
