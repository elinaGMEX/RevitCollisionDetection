using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace SectionCheck
{
    internal sealed class SourceSelectionForm : Form
    {
        public List<ModelComparisonRule> ModelPairs { get; private set; }
        public List<string> SystemComparisons { get; private set; }
        public string[] Value { get; private set; }
        public Dictionary<string, string> Choices { get; private set; }

        public SourceSelectionForm(ModelSourceSnapshot snapshot, Settings settings)
        {
            Text = "Подтверждение проверки — связи и инженерные системы";
            Width = 1120;
            Height = 620;
            MinimumSize = new Size(840, 520);
            UxDialog.Setup(this);
            var defaults = RequiredSources.Suggest(snapshot, settings.ExpectedLinks);
            foreach (var role in RequiredSources.Roles)
            {
                string file;
                if (
                    settings.SourceRoleFiles.TryGetValue(role, out file)
                    && !String.IsNullOrEmpty(file)
                )
                {
                    var saved = snapshot.Sources.FirstOrDefault(s =>
                        RequiredSources.CanServe(s, role)
                        && String.Equals(s.File, file, StringComparison.OrdinalIgnoreCase)
                    );
                    if (saved != null)
                        defaults[role] = saved.Key;
                }
                if (String.IsNullOrEmpty(defaults[role]))
                {
                    var found = snapshot.Sources.FirstOrDefault(s =>
                        s.Available && RequiredSources.Role(s.File) == role
                    );
                    if (found != null)
                        defaults[role] = found.Key;
                }
            }
            var comparisons = new ComparisonChoicePanel(snapshot, settings);
            comparisons.Rebuild(defaults);
            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(8),
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(comparisons, 0, 0);
            var missing = RequiredSources.Errors(snapshot, defaults);
            var summary = new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                ForeColor = missing.Length == 0 ? Color.DarkGreen : Color.DarkRed,
                Text =
                    missing.Length == 0
                        ? "Все обязательные связи доступны. Подтвердите выбранные связи и инженерные системы."
                        : "Проверка доступных связей разрешена. Отсутствующие связи отмечены красным в списке и не будут проверены.",
            };
            layout.Controls.Add(summary, 0, 1);
            var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            var confirm = UxDialog.Button(
                missing.Length == 0 ? "Подтвердить состав" : "Продолжить с доступными моделями",
                null
            );
            var cancel = UxDialog.Button("Отмена", null);
            cancel.DialogResult = DialogResult.Cancel;
            actions.Controls.AddRange(new Control[] { confirm, cancel });
            layout.Controls.Add(actions, 0, 2);
            Controls.Add(layout);
            CancelButton = cancel;
            confirm.Click += (s, e) =>
            {
                Choices = new Dictionary<string, string>(defaults);
                Value = RequiredSources.Files(snapshot, Choices);
                ModelPairs = comparisons.SelectedModels();
                SystemComparisons = comparisons.SelectedSystems();
                DialogResult = DialogResult.OK;
            };
        }
    }
}
