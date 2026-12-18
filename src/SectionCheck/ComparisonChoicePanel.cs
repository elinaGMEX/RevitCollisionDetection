using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace SectionCheck
{
    internal sealed class ComparisonChoicePanel : UserControl
    {
        sealed class GroupChoice
        {
            public string Group;

            public override string ToString()
            {
                return Group == Groups.Trays ? "Лотки ЭО" : Group;
            }
        }

        readonly ModelSourceSnapshot snapshot;
        readonly Settings settings;
        Dictionary<string, string> choices = new Dictionary<string, string>();
        bool updating;
        readonly ListView models = new ListView
        {
            Dock = DockStyle.Fill,
            CheckBoxes = true,
            View = View.Details,
            HeaderStyle = ColumnHeaderStyle.None,
            FullRowSelect = true,
            HideSelection = false,
            Name = "ComparisonModels",
            AccessibleName = "Связи для проверки",
        };
        readonly CheckedListBox systems = new CheckedListBox
        {
            Dock = DockStyle.Fill,
            CheckOnClick = true,
            HorizontalScrollbar = true,
            Name = "SystemComparisons",
            AccessibleName = "Системы для проверки",
        };
        readonly Label counts = new Label { AutoSize = true, Dock = DockStyle.Fill };
        public event EventHandler SelectionChanged;

        public ComparisonChoicePanel(ModelSourceSnapshot source, Settings options)
        {
            snapshot = source;
            settings = options;
            Dock = DockStyle.Fill;
            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 3,
                Padding = new Padding(8),
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var hint = new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                Text =
                    "Отметьте связи и инженерные системы. Выбранные системы проверяются между собой и внутри каждой системы. «Пути эвакуации» проверяются с отмеченными системами. Все обязательные пункты выбраны по умолчанию.",
            };
            layout.Controls.Add(hint, 0, 0);
            layout.SetColumnSpan(hint, 2);
            layout.Controls.Add(
                Group(
                    "Связи для проверки",
                    models,
                    () => SelectAll(models, true),
                    () => SelectAll(models, false)
                ),
                0,
                1
            );
            layout.Controls.Add(
                Group(
                    "Инженерные системы",
                    systems,
                    () => SelectSystems(true),
                    () => SelectSystems(false)
                ),
                1,
                1
            );
            layout.Controls.Add(counts, 0, 2);
            layout.SetColumnSpan(counts, 2);
            Controls.Add(layout);
            models.Columns.Add("Связи", 550);
            models.Resize += (s, e) =>
                models.Columns[0].Width = Math.Max(100, models.ClientSize.Width - 5);
            updating = true;
            foreach (
                var model in snapshot
                    .Sources.Where(s =>
                        !String.IsNullOrEmpty(s.Key)
                        && (
                            s.Available
                            || RequiredSources.Role(s.File) == null
                            || !RequiredSources.HasRole(
                                snapshot.Sources,
                                RequiredSources.Role(s.File),
                                settings.SourceRoleFiles
                            )
                        )
                    )
                    .GroupBy(s => s.Key)
                    .Select(g => g.First())
                    .OrderBy(s => s.File, StringComparer.OrdinalIgnoreCase)
            )
                AddModel(model);
            foreach (var group in SystemPairs.SelectableGroups)
                systems.Items.Add(new GroupChoice { Group = group }, true);
            updating = false;
            models.ItemCheck += (s, e) =>
            {
                var model = (ModelSource)models.Items[e.Index].Tag;
                if (!model.Available)
                    e.NewValue = CheckState.Unchecked;
                RefreshLater();
            };
            systems.ItemCheck += (s, e) => RefreshLater();
            Changed();
        }

        static GroupBox Group(string title, Control list, Action all, Action none)
        {
            var group = new GroupBox
            {
                Text = title,
                Dock = DockStyle.Fill,
                Padding = new Padding(8),
            };
            var table = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
            };
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.Controls.Add(list, 0, 0);
            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            buttons.Controls.Add(UxDialog.Button("Выбрать все", (s, e) => all()));
            buttons.Controls.Add(UxDialog.Button("Снять все", (s, e) => none()));
            table.Controls.Add(buttons, 0, 1);
            group.Controls.Add(table);
            return group;
        }

        void AddModel(ModelSource model)
        {
            var item = new ListViewItem(
                model.ToString() + (model.Available ? "" : " (связь отсутствует)")
            )
            {
                Tag = model,
                Checked = model.Available,
                ForeColor = model.Available
                    ? System.Drawing.SystemColors.WindowText
                    : System.Drawing.Color.DarkRed,
            };
            models.Items.Add(item);
        }

        void SelectSystems(bool selected)
        {
            SelectAll(systems, selected);
        }

        void SelectAll(Control control, bool selected)
        {
            updating = true;
            var modelList = control as ListView;
            if (modelList != null)
            {
                foreach (ListViewItem item in modelList.Items)
                    item.Checked = selected && ((ModelSource)item.Tag).Available;
            }
            else
            {
                var list = (CheckedListBox)control;
                for (int i = 0; i < list.Items.Count; i++)
                    list.SetItemChecked(i, selected);
            }
            updating = false;
            Changed();
        }

        void RefreshLater()
        {
            if (updating)
                return;
            if (IsHandleCreated)
                BeginInvoke(
                    new Action(() =>
                    {
                        if (!IsDisposed)
                            Changed();
                    })
                );
        }

        void Changed()
        {
            counts.Text =
                "Выбрано связей: "
                + models.CheckedItems.Count
                + " из "
                + models.Items.Count
                + ". Систем: "
                + systems.CheckedItems.Count
                + " из "
                + systems.Items.Count
                + ". Неполный набор разрешён.";
            var handler = SelectionChanged;
            if (handler != null)
                handler(this, EventArgs.Empty);
        }

        public void Rebuild(IDictionary<string, string> selected)
        {
            choices = new Dictionary<string, string>(selected);
            updating = true;
            foreach (var role in RequiredSources.Roles)
            {
                string key;
                choices.TryGetValue(role, out key);
                if (
                    snapshot.Sources.Any(s => s.Key == key && s.Available)
                    || snapshot.Sources.Any(s => RequiredSources.Role(s.File) == role)
                )
                    continue;
                if (
                    !models
                        .Items.Cast<ListViewItem>()
                        .Any(i => ((ModelSource)i.Tag).Key == "missing-role|" + role)
                )
                    AddModel(new ModelSource { Key = "missing-role|" + role, File = role });
            }
            updating = false;
            Changed();
        }

        public List<ModelComparisonRule> SelectedModels()
        {
            var selected = new HashSet<string>(
                models.CheckedItems.Cast<ListViewItem>().Select(i => ((ModelSource)i.Tag).Key)
            );
            var rows = ComparisonSelection.Build(snapshot, settings, choices, false);
            foreach (var row in rows)
                row.Enabled =
                    !row.Available
                    || selected.Contains(row.FirstKey) && selected.Contains(row.SecondKey);
            return rows;
        }

        public List<string> SelectedSystems()
        {
            return SystemPairs
                .FromGroups(systems.CheckedItems.Cast<GroupChoice>().Select(c => c.Group))
                .ToList();
        }
    }
}
