using System;
using System.Windows.Forms;

namespace SectionCheck
{
    internal sealed class CheckOptionsForm : Form
    {
        public bool Insulation { get; private set; }
        public double Clearance { get; private set; }

        public CheckOptionsForm(Settings settings)
        {
            Text = "Типы проверок и зазоры";
            Width = 600;
            Height = 270;
            StartPosition = FormStartPosition.CenterParent;
            var layout = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Padding = new Padding(12),
            };
            var insulation = new CheckBox
            {
                Text = "Проверять смоделированную изоляцию труб и воздуховодов",
                AutoSize = true,
                Checked = settings.CheckInsulation,
            };
            var gap = new NumericUpDown
            {
                DecimalPlaces = 2,
                Minimum = 0,
                Maximum = 5000,
                Width = 140,
                Value = (decimal)settings.MinimumClearanceMm,
            };
            layout.Controls.Add(insulation);
            layout.Controls.Add(
                new Label
                {
                    Text = "Минимальный допустимый зазор, мм (0 — не проверять)",
                    AutoSize = true,
                }
            );
            layout.Controls.Add(gap);
            layout.Controls.Add(
                new Label
                {
                    Text =
                        "Отсутствующая изоляция не рассчитывается автоматически.\nНеоднозначный зазор отмечается «Не проверено», а не «Пересечений нет».",
                    AutoSize = true,
                }
            );
            var actions = new FlowLayoutPanel { AutoSize = true };
            var save = new Button { Text = "Применить", AutoSize = true };
            var cancel = new Button
            {
                Text = "Отмена",
                AutoSize = true,
                DialogResult = DialogResult.Cancel,
            };
            save.Click += (s, e) =>
            {
                Insulation = insulation.Checked;
                Clearance = (double)gap.Value;
                DialogResult = DialogResult.OK;
            };
            actions.Controls.AddRange(new Control[] { save, cancel });
            layout.Controls.Add(actions);
            Controls.Add(layout);
            CancelButton = cancel;
        }
    }
}
