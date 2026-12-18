using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using SectionCheck;

class ComparisonSelectionTests
{
    static int checks;
    static string pictures;
    static Assembly Product
    {
        get { return typeof(Engine).Assembly; }
    }

    static void Shot(Form form, string name)
    {
        if (String.IsNullOrEmpty(pictures))
            return;
        Directory.CreateDirectory(pictures);
        Application.DoEvents();
        using (var bitmap = new System.Drawing.Bitmap(form.Width, form.Height))
        {
            form.DrawToBitmap(bitmap, new System.Drawing.Rectangle(0, 0, form.Width, form.Height));
            bitmap.Save(
                Path.Combine(pictures, name + ".png"),
                System.Drawing.Imaging.ImageFormat.Png
            );
        }
    }

    static void Check(bool value, string name)
    {
        checks++;
        if (!value)
            throw new Exception(name);
    }

    static IEnumerable<Control> Controls(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            yield return child;
            foreach (var item in Controls(child))
                yield return item;
        }
    }

    static ModelSourceSnapshot Complete()
    {
        var s = new ModelSourceSnapshot();
        foreach (var role in RequiredSources.Roles)
            s.Sources.Add(
                new ModelSource
                {
                    Key = role,
                    File = role + "_Проект.rvt",
                    Loaded = true,
                    Included = true,
                    IsHost = role == "ВК",
                }
            );
        return s;
    }

    static List<ModelComparisonRule> Matrix(ModelSourceSnapshot snapshot)
    {
        return ComparisonSelection.Build(
            snapshot,
            new Settings(),
            RequiredSources.Suggest(snapshot, new string[0]),
            false
        );
    }

    static object Call(string type, string method, params object[] args)
    {
        return Product
            .GetType("SectionCheck." + type)
            .GetMethod(method, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Invoke(null, args);
    }

    static Form Form(ModelSourceSnapshot snapshot, Settings settings)
    {
        return (Form)
            Activator.CreateInstance(
                Product.GetType("SectionCheck.SourceSelectionForm"),
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new object[] { snapshot, settings },
                null
            );
    }

    [STAThread]
    static void Main(string[] args)
    {
        pictures = args.Length > 1 ? args[1] : null;
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            string path = Path.Combine(args[0], new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
        Run();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        var snapshot = Complete();
        var defaults = Matrix(snapshot);
        Check(
            defaults.Count == 21,
            "Six files include fifteen cross-file and six internal comparisons"
        );
        Check(
            defaults.All(r => r.Enabled && r.Available && r.Mandatory),
            "Every mandatory file comparison is selected by default"
        );
        Check(
            ((string[])Call("SystemPairs", "Selected", new Settings())).Length == 20,
            "Every engineering comparison is selected by default"
        );
        Check(
            ComparisonSelection.Allows(new Settings(), "a", "b"),
            "Existing configuration retains full scope"
        );
        Check(
            ComparisonSelection.Key("a", "b") == ComparisonSelection.Key("b", "a"),
            "Pair direction does not change selection"
        );
        var duplicate = Complete();
        duplicate.Sources.Add(duplicate.Sources[0]);
        Check(
            Matrix(duplicate).Count == 21,
            "Repeated instances of one file do not duplicate pair rows"
        );
        var partial = new Settings
        {
            ModelComparisons = defaults,
            SelectedSystemComparisons = new List<string>(),
        };
        foreach (var row in defaults)
            row.Enabled = false;
        Check(
            !ComparisonSelection.Allows(partial, "ВК", "ОВ2")
                && !ComparisonSelection.IncludesModel(partial, "ВК"),
            "Unchecked models never enter pair work"
        );
        var cross = defaults.Single(r =>
            ComparisonSelection.Key(r.FirstKey, r.SecondKey) == ComparisonSelection.Key("ВК", "ОВ2")
        );
        cross.Enabled = true;
        Check(
            ComparisonSelection.Allows(partial, "ОВ2", "ВК"),
            "Selected cross-file comparison works in either direction"
        );
        Check(
            !ComparisonSelection.Allows(partial, "ВК", "ВК")
                && !ComparisonSelection.Allows(partial, "ВК", "АР"),
            "Cross-file selection does not silently include internal or third-file work"
        );
        Check(
            ComparisonSelection.IncludesModel(partial, "ВК")
                && ComparisonSelection.IncludesModel(partial, "ОВ2")
                && !ComparisonSelection.IncludesModel(partial, "АР"),
            "Only participating files are collected"
        );
        Check(
            ((string[])Call("SystemPairs", "Selected", partial)).Length == 0,
            "Empty engineering selection is preserved"
        );
        var report = new CheckReport { ScopeConfirmed = true };
        ComparisonSelection.Record(snapshot.Sources, partial, report);
        Check(
            report.ModelComparisons.Count(r => r.Enabled) == 1,
            "Report preserves exact file selection"
        );
        Check(
            report.CoverageIssues.Any(i =>
                i.Code == "comparison_models_skipped" && i.Description.Contains("ВК_Проект")
            ),
            "Skipped mandatory file comparisons are named"
        );
        Check(
            report.CoverageIssues.Any(i => i.Code == "comparison_systems_skipped"),
            "Skipped engineering comparisons are named"
        );
        Call("Engine", "Finish", report);
        Check(report.Status == "Проверка неполная", "Partial scope cannot be reported complete");
        var messages = (string[])Call("MissingLinks", "Messages", report);
        Check(
            messages.Length == 2 && messages.All(m => m.Contains("Не проверены")),
            "Both omissions reach footer messages"
        );
        using (var panel = new FlowLayoutPanel())
        {
            Call("SourceWarningBanner", "Render", panel, report, 900);
            Check(
                panel
                    .Controls.OfType<Label>()
                    .Count(l => l.ForeColor == System.Drawing.Color.DarkRed) == 2,
                "Both omissions render red"
            );
        }
        var missing = Complete();
        missing.Sources.RemoveAll(s => s.Key == "ОВ1");
        var missingRows = Matrix(missing);
        Check(
            missingRows.Count == 21 && missingRows.Count(r => !r.Available) == 6,
            "Absent required file remains visible with unavailable pairs"
        );
        Check(
            missingRows.All(r => r.Enabled),
            "Missing source does not clear default requested comparisons"
        );
        var roundtrip = Json.Read<Settings>(Json.Write(partial));
        Check(
            roundtrip.ModelComparisons.Count(r => r.Enabled) == 1
                && roundtrip.SelectedSystemComparisons.Count == 0,
            "Selections survive settings serialization"
        );
        string mode = (string)Call("CheckSignature", "For", partial);
        cross.Enabled = false;
        Check(
            mode != (string)Call("CheckSignature", "For", partial),
            "Changed file scope invalidates recheck equivalence"
        );
        cross.Enabled = true;
        partial.ModelComparisons.Reverse();
        Check(
            mode == (string)Call("CheckSignature", "For", partial),
            "File row order does not invalidate equivalent recheck"
        );
        using (var form = Form(snapshot, partial))
        {
            form.Show();
            Application.DoEvents();
            Check(
                !Controls(form).OfType<TabControl>().Any(),
                "One common confirmation window without tabs"
            );
            Check(
                !Controls(form).OfType<DataGridView>().Any(),
                "Old role table and pair table removed"
            );
            var panel = Controls(form).Single(c => c.GetType().Name == "ComparisonChoicePanel");
            Func<List<ModelComparisonRule>> selectedModels = () =>
                (List<ModelComparisonRule>)
                    panel.GetType().GetMethod("SelectedModels").Invoke(panel, null);
            Func<List<string>> selectedSystems = () =>
                (List<string>)panel.GetType().GetMethod("SelectedSystems").Invoke(panel, null);
            Check(
                !Controls(panel).OfType<DataGridView>().Any(),
                "Pair table removed from simplified selection"
            );
            var models = Controls(form)
                .OfType<ListView>()
                .Single(c => c.Name == "ComparisonModels");
            var systems = Controls(form)
                .OfType<CheckedListBox>()
                .Single(c => c.Name == "SystemComparisons");
            Action<bool> evacuation = on => systems.SetItemChecked(5, on);
            Check(
                selectedModels().Count == 21 && selectedModels().All(r => r.Enabled),
                "Opening preflight resets previous partial file choice to all mandatory defaults"
            );
            Check(
                systems.CheckedItems.Count == 6
                    && systems.Items.Count == 6
                    && selectedSystems().Count == 20,
                "Opening preflight resets previous partial system choice to all mandatory defaults"
            );
            Shot(form, "all-defaults");
            form.Size = new System.Drawing.Size(840, 560);
            Shot(form, "minimum-window");
            form.Size = new System.Drawing.Size(1200, 760);
            Application.DoEvents();
            for (int i = 2; i < models.Items.Count; i++)
                models.Items[i].Checked = false;
            Application.DoEvents();
            Check(
                selectedModels().Count(r => r.Enabled && r.Available) == 3,
                "Two selected files generate their cross pair and internal pairs"
            );
            models.Items[2].Checked = true;
            Application.DoEvents();
            Check(
                selectedModels().Count(r => r.Enabled && r.Available) == 6,
                "Three selected files generate six comparisons"
            );
            Check(
                !Controls(form).OfType<Button>().Any(b => b.Text == "Только между моделями"),
                "Pair-specific action removed"
            );
            evacuation(false);
            for (int i = 2; i < systems.Items.Count; i++)
                systems.SetItemChecked(i, false);
            Application.DoEvents();
            Check(
                selectedSystems().Count == 3
                    && selectedSystems()
                        .Any(p => p.Contains("Водопровод") && p.Contains("Канализация")),
                "Sewer and water select their supported comparisons"
            );
            Check(
                selectedSystems().All(p => !p.Contains("Кабельные лотки")),
                "Unchecked trays do not participate"
            );
            systems.SetItemChecked(2, true);
            Application.DoEvents();
            Check(
                selectedSystems().Count == 6
                    && selectedSystems().Any(p => p.Contains("Кабельные лотки")),
                "Adding trays expands comparisons to three groups"
            );
            Check(
                systems
                    .Items.Cast<object>()
                    .Select(o => o.ToString())
                    .SequenceEqual(
                        new[]
                        {
                            "Канализация",
                            "Водопровод",
                            "Лотки ЭО",
                            "Отопление",
                            "Воздуховоды",
                            "Пути эвакуации",
                        }
                    ),
                "One checkbox per engineering group"
            );
            Check(
                Controls(panel)
                    .OfType<GroupBox>()
                    .Select(g => g.Text)
                    .OrderBy(t => t)
                    .SequenceEqual(
                        new[] { "Инженерные системы", "Связи для проверки" }.OrderBy(t => t)
                    ),
                "Requested group headings"
            );
            evacuation(true);
            Application.DoEvents();
            Check(
                selectedSystems().Count == 9
                    && selectedSystems().Count(p => p.Contains("Пути эвакуации")) == 3,
                "Evacuation checks only the three selected engineering groups"
            );
            Shot(form, "three-models");
            for (int i = 0; i < systems.Items.Count; i++)
                systems.SetItemChecked(i, false);
            Application.DoEvents();
            evacuation(true);
            Application.DoEvents();
            Check(
                selectedSystems().Count == 0,
                "Evacuation alone does not silently select engineering systems"
            );
            evacuation(false);
            Application.DoEvents();
            Check(selectedSystems().Count == 0, "Turning evacuation off preserves empty selection");
            systems.SetItemChecked(1, true);
            systems.SetItemChecked(5, true);
            Application.DoEvents();
            Check(
                selectedSystems().Count == 2
                    && selectedSystems().Count(p => p.Contains("Пути эвакуации")) == 1
                    && selectedSystems().All(p => p.Contains("Водопровод")),
                "Ordinary evacuation item checks only selected water group"
            );
            Shot(form, "water-and-evacuation");
            systems.SetItemChecked(5, false);
            Check(
                selectedSystems().Count == 1,
                "Turning ordinary evacuation off removes only its comparison"
            );
            systems.SetItemChecked(1, false);
            var confirm = Controls(form)
                .OfType<Button>()
                .Single(b => b.Text == "Подтвердить состав");
            Check(confirm.Enabled, "Partial comparison selection does not block confirmation");
            confirm.PerformClick();
            Check(
                form.DialogResult == DialogResult.OK,
                "Partial selection can actually be confirmed"
            );
            Check(
                (
                    (List<ModelComparisonRule>)
                        form.GetType().GetProperty("ModelPairs").GetValue(form, null)
                ).Count(r => r.Enabled) == 6,
                "Confirmed dialog captures selected file pairs"
            );
            Check(
                (
                    (List<string>)
                        form.GetType().GetProperty("SystemComparisons").GetValue(form, null)
                ).Count == 0,
                "Confirmed dialog captures empty engineering scope"
            );
        }
        using (var missingForm = Form(missing, new Settings()))
        {
            missingForm.Show();
            Application.DoEvents();
            var links = Controls(missingForm).OfType<ListView>().Single();
            var unavailable = links.Items.Cast<ListViewItem>().Single(i => i.Text.Contains("ОВ1"));
            Check(
                unavailable.Text == "ОВ1 (связь отсутствует)"
                    && unavailable.ForeColor == System.Drawing.Color.DarkRed
                    && !unavailable.Checked,
                "Missing mandatory link is shown once in red with requested suffix"
            );
            unavailable.Checked = true;
            Application.DoEvents();
            Check(!unavailable.Checked, "Missing link cannot be checked as available");
            Check(
                !Controls(missingForm).OfType<TabControl>().Any(),
                "Partial composition uses the same common window"
            );
            Shot(missingForm, "missing-link");
        }
        Console.WriteLine(
            "Comparison selection checks passed: "
                + checks
                + ". Native Revit validation remains separate."
        );
    }
}
