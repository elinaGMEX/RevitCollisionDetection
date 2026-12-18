using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using SectionCheck;

class RequiredSourcesTests
{
    static int checks;

    static void Check(bool value, string name)
    {
        checks++;
        if (!value)
            throw new Exception(name);
    }

    static ModelSourceSnapshot Complete()
    {
        var snapshot = new ModelSourceSnapshot();
        int index = 0;
        foreach (var role in RequiredSources.Roles)
            snapshot.Sources.Add(
                new ModelSource
                {
                    Key = "source-" + (index++),
                    File = role + "_Проект.rvt",
                    Loaded = true,
                    Included = true,
                    IsHost = role == "ВК",
                }
            );
        snapshot.Signature = RequiredSources.Signature(snapshot.Sources, "context");
        return snapshot;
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

    static IEnumerable<Control> Descendants(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        Check(
            RequiredSources.Roles.SequenceEqual(new[] { "ЭОМ", "ОВ1", "ОВ2", "ВК", "АР", "РБФ" }),
            "All six requested roles are mandatory"
        );
        foreach (
            var example in new[]
            {
                new[] { "ЭОМ_Проект.rvt", "ЭОМ" },
                new[] { "ROM_Project.rvt", "ЭОМ" },
                new[] { "eom_Project.rvt", "ЭОМ" },
                new[] { "OV1_Project.rvt", "ОВ1" },
                new[] { "ОВ2_Проект.rvt", "ОВ2" },
                new[] { "VK_Project_Elina_20261213.rvt", "ВК" },
                new[] { "АР_Проект.rvt", "АР" },
                new[] { "AR_Project.rvt", "АР" },
                new[] { "РБФ_Проект.rvt", "РБФ" },
                new[] { "RBF_Project.rvt", "РБФ" },
            }
        )
            Check(RequiredSources.Role(example[0]) == example[1], "Recognize " + example[0]);
        Check(RequiredSources.Role("ОВ10_Проект.rvt") == null, "OV10 is not OV1");
        Check(
            RequiredSources.Role("Проект_ОВ1.rvt") == null,
            "Do not guess a role from arbitrary text"
        );
        var snapshot = Complete();
        var choices = RequiredSources.Suggest(snapshot, new string[0]);
        Check(
            choices.Count == 6 && RequiredSources.Errors(snapshot, choices).Length == 0,
            "Six loaded roles are ready for confirmation"
        );
        Check(
            RequiredSources.Files(snapshot, choices).Length == 6,
            "Host VK counts once, no self link required"
        );
        Check(
            RequiredSources.State(snapshot, "ВК", choices["ВК"]).Contains("Основная модель"),
            "Host source is clearly labeled"
        );
        Check(
            !RequiredSources.ConfirmationValid(snapshot, choices, null),
            "Presence alone is not confirmation"
        );
        Check(
            RequiredSources.ConfirmationValid(snapshot, choices, snapshot.Signature),
            "Explicit unchanged confirmation accepted"
        );
        var rbf = snapshot.Sources.Single(s => RequiredSources.Role(s.File) == "РБФ");
        snapshot.Sources.Remove(rbf);
        Check(
            RequiredSources.Errors(snapshot, choices).Any(s => s.StartsWith("РБФ:")),
            "Missing RBF remains a coverage warning"
        );
        var partial = RequiredSources.Suggest(snapshot, new string[0]);
        Check(
            RequiredSources.SelectionErrors(snapshot, partial).Length == 0,
            "Missing role is not an invalid selection"
        );
        Check(
            RequiredSources.Files(snapshot, partial).Length == 5,
            "Available file manifest can be saved without RBF"
        );
        Check(
            RequiredSources.ConfirmationValid(snapshot, partial, snapshot.Signature),
            "Partial composition can be explicitly confirmed"
        );
        Check(
            RequiredSources
                .MissingRoles(snapshot.Sources, RequiredSources.RoleFiles(snapshot, partial))
                .SequenceEqual(new[] { "РБФ" }),
            "Missing role persists independently of available file list"
        );
        snapshot.Sources.Add(rbf);
        var ov1 = snapshot.Sources.Single(s => RequiredSources.Role(s.File) == "ОВ1");
        ov1.Loaded = false;
        Check(
            RequiredSources.Errors(snapshot, choices).Any(s => s.StartsWith("ОВ1:")),
            "Unloaded OV1 blocks confirmation"
        );
        Check(
            RequiredSources.State(snapshot, "ОВ1", ov1.Key).Contains("Не загружена"),
            "Unavailable role explained"
        );
        Check(
            !RequiredSources.ConfirmationValid(snapshot, choices, snapshot.Signature),
            "Old signature cannot bypass current availability check"
        );
        ov1.Loaded = true;
        ov1.Included = false;
        Check(
            RequiredSources.Errors(snapshot, choices).Length == 1,
            "Loaded but excluded overlay cannot satisfy requirement"
        );
        Check(
            RequiredSources.State(snapshot, "ОВ1", ov1.Key).Contains("не передаётся"),
            "Overlay exclusion explained"
        );
        ov1.Included = true;
        var wrong = new Dictionary<string, string>(choices);
        wrong["ОВ1"] = choices["ОВ2"];
        Check(
            RequiredSources.Errors(snapshot, wrong).Any(s => s.StartsWith("ОВ1:")),
            "OV2 cannot substitute for OV1"
        );
        var unfamiliar = new ModelSource
        {
            Key = "custom",
            File = "МодельБезПрефикса.rvt",
            Loaded = true,
            Included = true,
        };
        snapshot.Sources.Add(unfamiliar);
        wrong = new Dictionary<string, string>(choices);
        wrong["ЭОМ"] = unfamiliar.Key;
        wrong["АР"] = unfamiliar.Key;
        Check(
            RequiredSources.Errors(snapshot, wrong).Any(s => s.Contains("нескольким")),
            "One manually assigned file cannot satisfy multiple roles"
        );
        snapshot.Sources.Remove(unfamiliar);
        var duplicate = new ModelSource
        {
            Key = "other-ov1",
            File = "ОВ1_ДругаяМодель.rvt",
            Loaded = true,
            Included = true,
        };
        snapshot.Sources.Add(duplicate);
        var suggested = RequiredSources.Suggest(snapshot, new string[0]);
        Check(
            !String.IsNullOrEmpty(suggested["ОВ1"]),
            "Any available source satisfies the role when multiple candidates are loaded"
        );
        suggested = RequiredSources.Suggest(snapshot, new[] { ov1.File });
        Check(
            suggested["ОВ1"] == ov1.Key,
            "Prior valid choice is suggested but still needs confirmation"
        );
        snapshot.Sources.Remove(duplicate);
        string original = RequiredSources.Signature(snapshot.Sources, "context");
        Check(
            original
                == RequiredSources.Signature(snapshot.Sources.AsEnumerable().Reverse(), "context"),
            "Source enumeration order does not invalidate composition"
        );
        Check(
            original != RequiredSources.Signature(snapshot.Sources, "another-context"),
            "Different project or link context invalidates confirmation"
        );
        rbf.Loaded = false;
        Check(
            original != RequiredSources.Signature(snapshot.Sources, "context"),
            "Unloading changes composition signature"
        );
        rbf.Loaded = true;
        var formType = typeof(Engine).Assembly.GetType("SectionCheck.SourceSelectionForm");
        using (
            var form = (Form)
                Activator.CreateInstance(
                    formType,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    new object[] { snapshot, new Settings() },
                    null
                )
        )
        {
            var links = Descendants(form).OfType<ListView>().Single();
            Check(links.Items.Count == 6, "Dialog displays all six required sources");
            Check(
                !Descendants(form).OfType<TabControl>().Any()
                    && !Descendants(form).OfType<DataGridView>().Any(),
                "One common confirmation screen"
            );
            Check(
                Descendants(form)
                    .OfType<Button>()
                    .Single(b => b.Text == "Подтвердить состав")
                    .Enabled,
                "Complete composition requires explicit confirmation"
            );
        }
        rbf.Loaded = false;
        using (
            var form = (Form)
                Activator.CreateInstance(
                    formType,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    new object[] { snapshot, new Settings() },
                    null
                )
        )
        {
            var proceed = Descendants(form)
                .OfType<Button>()
                .Single(b => b.Text == "Продолжить с доступными моделями");
            Check(proceed.Enabled, "Missing role allows dialog confirmation");
            var links = Descendants(form).OfType<ListView>().Single();
            var missing = links.Items.Cast<ListViewItem>().Single(i => i.Text.Contains("РБФ"));
            Check(
                missing.Text.EndsWith("(связь отсутствует)"),
                "Missing source described in the source list"
            );
            Check(
                missing.ForeColor == System.Drawing.Color.DarkRed && !missing.Checked,
                "Missing source is red and unchecked"
            );
            typeof(Button)
                .GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(proceed, new object[] { EventArgs.Empty });
            Check(
                form.DialogResult == DialogResult.OK
                    && ((string[])formType.GetProperty("Value").GetValue(form, null)).Length == 5,
                "Continue confirms five available sources"
            );
        }
        rbf.Loaded = true;
        var missingOv1 = Complete();
        missingOv1.Sources.RemoveAll(s => RequiredSources.Role(s.File) == "ОВ1");
        var available = RequiredSources.Suggest(missingOv1, new string[0]);
        var assigned = RequiredSources.RoleFiles(missingOv1, available);
        Check(
            RequiredSources.ConfirmationValid(missingOv1, available, missingOv1.Signature),
            "Missing OV1 does not block launch"
        );
        Check(
            RequiredSources
                .MissingRoles(missingOv1.Sources, assigned)
                .SequenceEqual(new[] { "ОВ1" }),
            "OV2 does not hide missing OV1 warning"
        );
        Check(
            !RequiredSources.ConfirmationValid(missingOv1, available, "different"),
            "Partial runs still require current source confirmation"
        );
        missingOv1.Sources.Add(
            new ModelSource
            {
                Key = "custom",
                File = "НеобычнаяМодель.rvt",
                Loaded = true,
                Included = true,
            }
        );
        assigned["ОВ1"] = "НеобычнаяМодель.rvt";
        Check(
            RequiredSources.MissingRoles(missingOv1.Sources, assigned).Length == 0,
            "Explicit role assignment survives nonstandard filename"
        );
        var settingsRoundtrip = Json.Read<Settings>(
            Json.Write(new Settings { SourceRoleFiles = assigned })
        );
        Check(
            settingsRoundtrip.SourceRoleFiles["ОВ1"] == assigned["ОВ1"],
            "Role assignments roundtrip in settings"
        );
        var warning = new CheckReport();
        warning.CoverageIssues.Add(
            new CoverageIssue
            {
                Code = "required_source_missing_ОВ1",
                Description = "Связь ОВ1 не загружена — не проверена.",
            }
        );
        var messages = (string[])
            typeof(Engine)
                .Assembly.GetType("SectionCheck.MissingLinks")
                .GetMethod("Messages")
                .Invoke(null, new object[] { warning });
        Check(
            messages.Any(m => m.Contains("ОВ1") && m.Contains("не проверена")),
            "Report warning reaches the visible missing sources banner"
        );
        var actualReport = new CheckReport { ScopeConfirmed = true };
        var five = Complete();
        five.Sources.RemoveAll(s => RequiredSources.Role(s.File) == "ОВ1");
        typeof(Engine)
            .Assembly.GetType("SectionCheck.Coverage")
            .GetMethod("CheckSources")
            .Invoke(null, new object[] { five.Sources, new Settings(), actualReport });
        Check(
            actualReport.CoverageIssues.Single().Code == "required_source_missing_ОВ1"
                && actualReport.Limitations.Count == 1,
            "Calculation records missing OV1 even with OV2 loaded"
        );
        typeof(Engine)
            .GetMethod("Finish", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { actualReport });
        Check(
            actualReport.Status == "Проверка неполная",
            "Missing source cannot become a complete successful result"
        );
        using (var panel = new FlowLayoutPanel())
        {
            var render = typeof(Engine)
                .Assembly.GetType("SectionCheck.SourceWarningBanner")
                .GetMethod("Render");
            render.Invoke(null, new object[] { panel, actualReport, 800 });
            Check(
                panel.Visible
                    && panel
                        .Controls.OfType<Label>()
                        .Any(l =>
                            l.ForeColor == System.Drawing.Color.DarkRed
                            && l.Text.Contains("ОВ1")
                            && l.Text.Contains("не проверена")
                        ),
                "Actual results banner renders OV1 warning in red"
            );
            render.Invoke(null, new object[] { panel, new CheckReport(), 800 });
            Check(
                !panel.Visible && panel.Controls.Count == 0,
                "Loading source later clears stale red warnings"
            );
        }
        actualReport = new CheckReport { ScopeConfirmed = true };
        typeof(Engine)
            .Assembly.GetType("SectionCheck.Coverage")
            .GetMethod("CheckSources")
            .Invoke(null, new object[] { Complete().Sources, new Settings(), actualReport });
        Check(
            actualReport.CoverageIssues.Count == 0,
            "Full source set produces no missing-source warnings"
        );
        var duplicateWarning = new CheckReport();
        duplicateWarning.Links.Add(
            new LinkInfo
            {
                Name = "OV1_Project.rvt",
                FilePath = "OV1_Project.rvt",
                RequiredForHost = true,
            }
        );
        duplicateWarning.CoverageIssues.Add(
            new CoverageIssue
            {
                Code = "expected_link_missing",
                Details = "OV1_Project.rvt",
                Description = "Связь не загружена: OV1_Project.rvt",
            }
        );
        duplicateWarning.CoverageIssues.Add(
            new CoverageIssue
            {
                Code = "required_source_missing_ОВ1",
                Description = "Связь ОВ1 не загружена или недоступна — не проверена.",
            }
        );
        duplicateWarning.CoverageIssues.Add(new CoverageIssue { Code = "group_missing_Отопление" });
        var warningMethod = typeof(Engine)
            .Assembly.GetType("SectionCheck.MissingLinks")
            .GetMethod("Messages");
        messages = (string[])warningMethod.Invoke(null, new object[] { duplicateWarning });
        Check(
            messages.Length == 1
                && messages[0].Contains("ОВ1")
                && messages[0].Contains("OV1_Project.rvt"),
            "One role warning merges link, expected file and role diagnostics"
        );
        duplicateWarning.CoverageIssues.Add(
            new CoverageIssue
            {
                Code = "required_source_missing_ОВ2",
                Description = "Связь ОВ2 не загружена — не проверена.",
            }
        );
        messages = (string[])warningMethod.Invoke(null, new object[] { duplicateWarning });
        Check(messages.Length == 2, "OV1 and OV2 are not merged");
        duplicateWarning.Links.Add(
            new LinkInfo { Name = "ОВ1_Другой.rvt", RequiredForHost = true }
        );
        messages = (string[])warningMethod.Invoke(null, new object[] { duplicateWarning });
        Check(
            messages.Length == 2
                && messages.Single(m => m.Contains("Связь ОВ1")).Contains("ОВ1_Другой.rvt"),
            "Several missing files listed once under their role"
        );
        var anonymousWarning = new CheckReport();
        anonymousWarning.Links.Add(
            new LinkInfo { Name = "ФайлПервый.rvt", RequiredForHost = true }
        );
        anonymousWarning.Links.Add(
            new LinkInfo { Name = "ФайлВторой.rvt", RequiredForHost = true }
        );
        messages = (string[])warningMethod.Invoke(null, new object[] { anonymousWarning });
        Check(messages.Length == 2, "Unrecognized filenames are not merged");
        foreach (var role in RequiredSources.Roles)
        {
            var variant = Complete();
            var current = variant.Sources.Single(x => RequiredSources.Role(x.File) == role);
            current.File = role + "_Новый_2026.rvt";
            var stale = new Dictionary<string, string> { { role, role + "_Старый.rvt" } };
            Check(
                !RequiredSources.MissingRoles(variant.Sources, stale).Contains(role),
                "Loaded alternative satisfies role despite saved filename: " + role
            );
            Check(
                RequiredSources.ExpectedPresent(variant.Sources, role + "_Старый.rvt", stale),
                "Old expected filename accepts current role: " + role
            );
            current.Loaded = false;
            Check(
                RequiredSources.MissingRoles(variant.Sources, stale).Contains(role),
                "Role is missing only with no available alternative: " + role
            );
        }
        var sameRole = Complete();
        sameRole.Sources.Single(x => RequiredSources.Role(x.File) == "АР").File =
            "AR_Проект_Новый.rvt";
        sameRole.Sources.Add(new ModelSource { Key = "ar-old", File = "AR_Проект.rvt" });
        sameRole.Sources.Add(new ModelSource { Key = "rbf-old", File = "RBF_Старый.rvt" });
        sameRole.Sources.Add(new ModelSource { Key = "ov2-old", File = "OV2_Старый.rvt" });
        using (
            var form = (Form)
                Activator.CreateInstance(
                    formType,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    new object[] { sameRole, new Settings() },
                    null
                )
        )
        {
            var items = Descendants(form)
                .OfType<ListView>()
                .Single()
                .Items.Cast<ListViewItem>()
                .ToArray();
            Check(
                items.Length == 6 && !items.Any(i => i.Text.Contains("отсутствует")),
                "Unloaded alternatives are hidden when each role already has an available source"
            );
            Check(
                items.Any(i => i.Text.Contains("AR_Проект_Новый")),
                "Current new AR remains the available source"
            );
        }
        var superseded = new CheckReport
        {
            AvailableSourceRoles = new List<string> { "АР", "РБФ", "ОВ2" },
        };
        foreach (var file in new[] { "AR_Старый.rvt", "RBF_Старый.rvt", "OV2_Старый.rvt" })
        {
            superseded.Links.Add(new LinkInfo { Name = file, RequiredForHost = true });
            superseded.CoverageIssues.Add(
                new CoverageIssue { Code = "expected_link_missing", Details = file }
            );
        }
        Check(
            ((string[])warningMethod.Invoke(null, new object[] { superseded })).Length == 0,
            "Old AR/RBF/OV2 filenames do not produce missing warnings when roles are available"
        );
        var unclassifiedHeating = new CheckReport
        {
            AvailableSourceRoles = new List<string>(RequiredSources.Roles),
        };
        unclassifiedHeating.Links.Add(
            new LinkInfo { Name = "ОВ_Проект_расчет_общий.rvt", RequiredForHost = false }
        );
        unclassifiedHeating.CoverageIssues.Add(
            new CoverageIssue { Code = "group_missing_Отопление" }
        );
        messages = (string[])warningMethod.Invoke(null, new object[] { unclassifiedHeating });
        Check(
            messages.Length == 1
                && messages[0].Contains("классификацию")
                && !messages[0].Contains("расчет_общий")
                && !messages[0].Contains("не загружена"),
            "Missing group does not invent a required nested OV link when all roles are loaded"
        );
        var missingOnlyGroup = new CheckReport();
        missingOnlyGroup.CoverageIssues.Add(new CoverageIssue { Code = "group_missing_Отопление" });
        messages = (string[])warningMethod.Invoke(null, new object[] { missingOnlyGroup });
        Check(
            messages.Length == 1
                && messages[0].Contains("распознанные элементы")
                && !messages[0].Contains("Не найдена связь"),
            "A missing engineering group is not proof of a missing file"
        );
        Console.WriteLine(
            "Required source checks passed: "
                + checks
                + ". Native Revit loading still requires UI acceptance."
        );
    }
}
