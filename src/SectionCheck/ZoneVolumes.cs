using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.DB;
using Control = System.Windows.Forms.Control;
using Form = System.Windows.Forms.Form;

namespace SectionCheck
{
    internal static class ZoneVolumes
    {
        public static string Group(
            Element element,
            Settings settings,
            string hostModel = null,
            string hostFile = null
        )
        {
            var family = element as FamilyInstance;
            if (family == null)
                return null;
            var rule = settings.ZoneFamilies.FirstOrDefault(r =>
                Names.Contains(r.Group)
                && Matches(r, hostModel, hostFile, element.Document)
                && r.Family == family.Symbol.FamilyName
                && (String.IsNullOrEmpty(r.Type) || r.Type == family.Symbol.Name)
            );
            return rule == null ? null : rule.Group;
        }

        public static bool Matches(
            ZoneFamilyRule rule,
            string hostModel,
            string hostFile,
            Document source
        )
        {
            return (String.IsNullOrEmpty(rule.HostModel) || rule.HostModel == hostModel)
                && (
                    String.IsNullOrEmpty(rule.HostFile)
                    || String.Equals(rule.HostFile, hostFile, StringComparison.OrdinalIgnoreCase)
                )
                && (
                    String.IsNullOrEmpty(rule.SourceModel)
                    || rule.SourceModel == Identity.Model(source)
                )
                && (
                    String.IsNullOrEmpty(rule.SourceFile)
                    || String.Equals(
                        rule.SourceFile,
                        source.Title,
                        StringComparison.OrdinalIgnoreCase
                    )
                );
        }

        public static bool IsZone(string group)
        {
            return group == Groups.Evacuation;
        }

        public static string[] Names = { Groups.Evacuation };
    }

    internal sealed class ZoneSelectionForm : Form
    {
        readonly DataGridView grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            AutoGenerateColumns = false,
            AllowUserToAddRows = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        };
        public List<ZoneFamilyRule> Value { get; private set; }

        public ZoneSelectionForm(Document document, Settings settings)
        {
            Text = "Пути эвакуации";
            Width = 1000;
            Height = 650;
            StartPosition = FormStartPosition.CenterParent;
            var options = new List<string> { "Не проверять" };
            options.AddRange(ZoneVolumes.Names);
            grid.Columns.Add(
                new DataGridViewTextBoxColumn
                {
                    DataPropertyName = "Family",
                    HeaderText = "Семейство",
                    ReadOnly = true,
                }
            );
            grid.Columns.Add(
                new DataGridViewTextBoxColumn
                {
                    DataPropertyName = "Type",
                    HeaderText = "Тип",
                    ReadOnly = true,
                }
            );
            grid.Columns.Add(
                new DataGridViewTextBoxColumn
                {
                    DataPropertyName = "Category",
                    HeaderText = "Категория",
                    ReadOnly = true,
                }
            );
            grid.Columns.Add(
                new DataGridViewComboBoxColumn
                {
                    DataPropertyName = "Group",
                    HeaderText = "Назначение объёма",
                    DataSource = options,
                }
            );
            string hostModel = Identity.Model(document),
                hostFile = document.Title;
            grid.Columns.Insert(
                0,
                new DataGridViewTextBoxColumn
                {
                    DataPropertyName = "SourceFile",
                    HeaderText = "Модель",
                    ReadOnly = true,
                }
            );
            var rows = new List<ZoneRow>();
            foreach (var context in Links.Collect(document, new CheckReport(), settings))
            foreach (
                var family in new FilteredElementCollector(context.Doc)
                    .OfClass(typeof(FamilyInstance))
                    .Cast<FamilyInstance>()
            )
            {
                var rule = settings.ZoneFamilies.FirstOrDefault(r =>
                    ZoneVolumes.Matches(r, hostModel, hostFile, context.Doc)
                    && r.Family == family.Symbol.FamilyName
                    && (String.IsNullOrEmpty(r.Type) || r.Type == family.Symbol.Name)
                );
                rows.Add(
                    new ZoneRow
                    {
                        SourceModel = Identity.Model(context.Doc),
                        SourceFile = context.Doc.Title,
                        Family = family.Symbol.FamilyName,
                        Type = family.Symbol.Name,
                        Category = family.Category == null ? "" : family.Category.Name,
                        Group = rule == null ? "Не проверять" : rule.Group,
                    }
                );
            }
            foreach (
                var rule in settings.ZoneFamilies.Where(r =>
                    (String.IsNullOrEmpty(r.HostModel) || r.HostModel == hostModel)
                    && (String.IsNullOrEmpty(r.HostFile) || r.HostFile == hostFile)
                    && !rows.Any(x =>
                        x.Family == r.Family
                        && x.Type == r.Type
                        && (String.IsNullOrEmpty(r.SourceModel) || r.SourceModel == x.SourceModel)
                        && (String.IsNullOrEmpty(r.SourceFile) || r.SourceFile == x.SourceFile)
                    )
                )
            )
                rows.Add(
                    new ZoneRow
                    {
                        SourceModel = rule.SourceModel,
                        SourceFile = rule.SourceFile,
                        Family = rule.Family,
                        Type = rule.Type,
                        Category = "Семейство сейчас недоступно",
                        Group = rule.Group,
                    }
                );
            rows = rows.GroupBy(r => new
                {
                    r.SourceModel,
                    r.SourceFile,
                    r.Family,
                    r.Type,
                })
                .Select(g => g.First())
                .OrderBy(r => r.Group == "Не проверять" ? 1 : 0)
                .ThenBy(r => r.Family)
                .ThenBy(r => r.Type)
                .ToList();
            grid.DataSource = rows;
            var hint = new Label
            {
                Dock = DockStyle.Top,
                Height = 70,
                Text =
                    "Назначьте семейства, содержащие Solid-объёмы путей эвакуации.\nЗоны открывания дверей и обслуживания не проверяются. Семейства собираются из основной и загруженных связанных моделей.",
                Padding = new Padding(10),
            };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
            var save = new Button { Text = "Применить", AutoSize = true };
            var cancel = new Button
            {
                Text = "Отмена",
                DialogResult = DialogResult.Cancel,
                AutoSize = true,
            };
            save.Click += (s, e) =>
            {
                grid.EndEdit();
                Value = rows.Where(r => r.Group != "Не проверять")
                    .Select(r => new ZoneFamilyRule
                    {
                        HostModel = hostModel,
                        HostFile = hostFile,
                        SourceModel = r.SourceModel,
                        SourceFile = r.SourceFile,
                        Family = r.Family,
                        Type = r.Type,
                        Group = r.Group,
                    })
                    .Concat(
                        settings.ZoneFamilies.Where(r =>
                            !String.IsNullOrEmpty(r.HostModel) && r.HostModel != hostModel
                            || !String.IsNullOrEmpty(r.HostFile) && r.HostFile != hostFile
                        )
                    )
                    .ToList();
                DialogResult = DialogResult.OK;
            };
            buttons.Controls.AddRange(new Control[] { save, cancel });
            Controls.Add(grid);
            Controls.Add(hint);
            Controls.Add(buttons);
            CancelButton = cancel;
        }

        sealed class ZoneRow
        {
            public string SourceModel { get; set; }
            public string SourceFile { get; set; }
            public string Family { get; set; }
            public string Type { get; set; }
            public string Category { get; set; }
            public string Group { get; set; }
        }
    }
}
