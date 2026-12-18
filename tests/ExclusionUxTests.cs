using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using SectionCheck;

class ExclusionUxTests
{
    static int count;

    static void Check(bool value, string name)
    {
        count++;
        if (!value)
            throw new Exception(name);
    }

    static IEnumerable<Control> Descendants(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var next in Descendants(child))
                yield return next;
        }
    }

    [STAThread]
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            var file = Path.Combine(args[0], new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(file) ? Assembly.LoadFrom(file) : null;
        };
        Run();
    }

    static void Run()
    {
        var settings = new Settings();
        var issue = new Issue
        {
            A = new ElementInfo
            {
                Key = "first",
                Id = 1,
                Group = "Канализация",
            },
            B = new ElementInfo
            {
                Key = "second",
                Id = 2,
                Group = "Канализация",
            },
            Key = Identity.Pair("first", "second"),
            Sections = new[] { "11" },
        };
        var report = new CheckReport
        {
            Model = "model",
            SourceContext = "sources",
            Section = "11",
            FinishedUtc = "original-time",
        };
        report.Remaining.Add(issue);
        string original = Json.Write(report);
        var added = UxExclusions.Add(settings, report, issue, " Согласовано инженером ");
        Check(
            UxExclusions.Rows(report, settings.Exclusions).Count == 0,
            "Exclude removes cached row immediately"
        );
        Check(
            Json.Write(report) == original,
            "Filtering preserves raw geometry, timestamps and resolved evidence"
        );
        Check(report.Resolved.Count == 0, "Exclude is not a geometric resolution");
        Check(
            UxExclusions.Reasons(settings).First() == "Согласовано инженером",
            "New reason remembered and trimmed"
        );
        var roundtrip = Json.Read<Settings>(Json.Write(settings));
        Check(
            UxExclusions.Rows(report, roundtrip.Exclusions).Count == 0,
            "Saved exclusion applies on reopening cached result"
        );
        Check(
            UxExclusions.Reasons(roundtrip).First() == "Согласовано инженером",
            "History survives settings serialization"
        );
        var otherContext = Json.Read<CheckReport>(original);
        otherContext.SourceContext = "other";
        Check(
            UxExclusions.Rows(otherContext, settings.Exclusions).Count == 0,
            "Same stable pair stays excluded after source context changes"
        );
        otherContext.SourceContext = report.SourceContext;
        otherContext.Model = "other";
        Check(
            UxExclusions.Rows(otherContext, settings.Exclusions).Count == 1,
            "Other model remains visible"
        );
        var changedLink = Json.Read<Issue>(Json.Write(issue));
        changedLink.A.Key = "other-instance|first";
        Check(
            !UxExclusions.Hides(report, changedLink, settings.Exclusions),
            "Another link instance is not excluded"
        );
        var changedElement = Json.Read<Issue>(Json.Write(issue));
        changedElement.B.Key = "replacement-unique-id";
        Check(
            !UxExclusions.Hides(report, changedElement, settings.Exclusions),
            "Recreated element does not inherit exclusion"
        );
        Check(
            ExclusionRules.Pairs(settings.Exclusions, report.Model, "11").Contains(issue.Key),
            "Engine uses the same durable pair rule"
        );
        Check(
            !ExclusionRules.Pairs(settings.Exclusions, report.Model, "12").Contains(issue.Key),
            "Another section remains checked"
        );
        var restarted = Json.Read<CheckReport>(original);
        restarted.SourceContext = "reopened-file-and-links";
        Check(
            UxExclusions.Add(roundtrip, restarted, issue, "already excluded").Count == 0,
            "Restart does not create duplicate exclusions for the same pair"
        );
        var legacy = new Exclusion
        {
            Model = report.Model,
            Section = "11",
            A = issue.A.Key,
            B = issue.B.Key,
            SourceContext = null,
            Reason = "legacy",
        };
        Check(
            UxExclusions.Hides(restarted, issue, new[] { legacy }),
            "Historical stable-key exclusions without context still work"
        );
        var both = Json.Read<Issue>(Json.Write(issue));
        both.Sections = new[] { "11", "12" };
        Check(
            !UxExclusions.Hides(report, both, settings.Exclusions),
            "Other nonexcluded section remains visible"
        );
        UxExclusions.Add(settings, report, both, "Другой раздел");
        Check(
            UxExclusions.Hides(report, both, settings.Exclusions),
            "All selected section exclusions hide merged row"
        );
        Check(
            UxExclusions.Reasons(settings).First() == "Другой раздел",
            "Most recent reason offered first"
        );
        UxExclusions.Undo(settings, added);
        Check(
            UxExclusions.Rows(report, settings.Exclusions).Count == 1,
            "Undo restores original cached row without recomputation"
        );
        Check(
            UxExclusions.Reasons(settings).Contains("Согласовано инженером"),
            "Undo keeps reason history"
        );
        settings.ExclusionReasonsHistory = new List<string> { "Причина", " причина ", "ПРИЧИНА" };
        Check(
            UxExclusions
                .Reasons(settings)
                .Count(r => r.Equals("Причина", StringComparison.OrdinalIgnoreCase)) == 1,
            "Reason history has no case or whitespace duplicates"
        );
        settings.ExclusionReasonsHistory = Enumerable
            .Range(0, 30)
            .Select(i => "Причина " + i)
            .ToList();
        Check(UxExclusions.Reasons(settings).Length == 20, "History suggestions are bounded");
        var formType = typeof(Engine).Assembly.GetType("SectionCheck.ExclusionReasonForm");
        using (
            var form = (Form)
                Activator.CreateInstance(
                    formType,
                    new object[] { issue, new[] { "Готовая причина", "Другая причина" } }
                )
        )
        {
            var combo = Descendants(form).OfType<ComboBox>().Single();
            var text = Descendants(form).OfType<TextBox>().Single();
            Check(combo.Items.Count == 3, "Dialog offers history alongside new text input");
            combo.SelectedIndex = 1;
            Check(text.Text == "Готовая причина", "History selection fills reason editor");
            text.Text = "Новая причина";
            var apply = Descendants(form)
                .OfType<Button>()
                .Single(b => b.Text == "Исключить из проверки");
            typeof(Button)
                .GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(apply, new object[] { EventArgs.Empty });
            Check(
                (string)formType.GetProperty("Reason").GetValue(form, null) == "Новая причина",
                "A selected reason can be edited before confirmation"
            );
        }
        using (
            var form = (Form)
                Activator.CreateInstance(formType, new object[] { issue, new string[0] })
        )
        {
            Check(
                !Descendants(form).OfType<ComboBox>().Single().Enabled,
                "First exclusion still permits typing without history"
            );
            Check(
                Descendants(form).OfType<TextBox>().Single().Enabled,
                "New reason entry remains enabled"
            );
        }
        Console.WriteLine("Exclusion UX checks passed: " + count);
    }
}
