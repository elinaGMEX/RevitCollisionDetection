using System;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace SectionCheck
{
    internal class ScopeForm : Form
    {
        public ScopeOverride Value;
        readonly TextBox polygon = new TextBox
        {
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill,
        };
        readonly TextBox bottom = new TextBox { Width = 120 },
            top = new TextBox { Width = 120 };
        readonly CheckBox confirm = new CheckBox
        {
            Text =
                "Подтверждаю: контур охватывает весь выбранный этаж этой секции, включая стены и шахты",
            AutoSize = true,
        };

        public ScopeForm(CheckReport report)
            : this(report, null) { }

        public ScopeForm(CheckReport report, ScopeOverride existing)
        {
            Text = "Границы секции №" + report.Section;
            Width = 850;
            Height = 470;
            StartPosition = FormStartPosition.CenterParent;
            var intro = new Label
            {
                Text =
                    "Предварительная огибающая помещений может отличаться от строительного контура.\nУкажите вершины проверенного контура в координатах основной модели, мм: X;Y — по одной строке.\nПри необходимости скорректируйте нижнюю и верхнюю границы выбранного этажа.",
                Dock = DockStyle.Top,
                Height = 75,
                Padding = new Padding(8),
            };
            var panel = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 115,
                Padding = new Padding(8),
            };
            panel.Controls.Add(new Label { Text = "Низ Z, мм", AutoSize = true });
            panel.Controls.Add(bottom);
            panel.Controls.Add(new Label { Text = "Верх Z, мм", AutoSize = true });
            panel.Controls.Add(top);
            panel.SetFlowBreak(top, true);
            panel.Controls.Add(confirm);
            panel.SetFlowBreak(confirm, true);
            var save = new Button { Text = "Сохранить и перепроверить", AutoSize = true };
            panel.Controls.Add(save);
            bottom.Text = report.ScopeMinMm[2].ToString("F2", CultureInfo.InvariantCulture);
            top.Text = report.ScopeMaxMm[2].ToString("F2", CultureInfo.InvariantCulture);
            polygon.Text = String.Join(
                Environment.NewLine,
                new[]
                {
                    new[] { report.ScopeMinMm[0], report.ScopeMinMm[1] },
                    new[] { report.ScopeMaxMm[0], report.ScopeMinMm[1] },
                    new[] { report.ScopeMaxMm[0], report.ScopeMaxMm[1] },
                    new[] { report.ScopeMinMm[0], report.ScopeMaxMm[1] },
                }.Select(p =>
                    String.Join(";", p.Select(n => n.ToString("F2", CultureInfo.InvariantCulture)))
                )
            );
            if (existing != null)
            {
                bottom.Text = existing.MinZMm.ToString("F2", CultureInfo.InvariantCulture);
                top.Text = existing.MaxZMm.ToString("F2", CultureInfo.InvariantCulture);
                polygon.Text = String.Join(
                    Environment.NewLine,
                    existing.PolygonMm.Select(p =>
                        String.Join(
                            ";",
                            p.Select(n => n.ToString("F2", CultureInfo.InvariantCulture))
                        )
                    )
                );
                confirm.Checked = true;
            }
            save.Click += (s, e) =>
            {
                try
                {
                    if (!confirm.Checked)
                        throw new Exception("Подтвердите проверенный строительный контур.");
                    var points = polygon
                        .Lines.Where(l => !String.IsNullOrWhiteSpace(l))
                        .Select(l => l.Split(';').Select(Parse).ToArray())
                        .ToArray();
                    if (points.Length < 3 || points.Any(p => p.Length != 2))
                        throw new Exception("Нужно минимум три вершины в формате X;Y.");
                    double z0 = Parse(bottom.Text),
                        z1 = Parse(top.Text);
                    if (z1 <= z0)
                        throw new Exception("Верхняя граница должна быть выше нижней.");
                    Value = new ScopeOverride
                    {
                        Model = report.Model,
                        Section = report.Section,
                        PolygonMm = points,
                        MinZMm = z0,
                        MaxZMm = z1,
                    };
                    DialogResult = DialogResult.OK;
                    Close();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message);
                }
            };
            Controls.Add(polygon);
            Controls.Add(intro);
            Controls.Add(panel);
        }

        static double Parse(string s)
        {
            double v = Double.Parse(s.Trim().Replace(',', '.'), CultureInfo.InvariantCulture);
            if (Double.IsNaN(v) || Double.IsInfinity(v))
                throw new Exception("Координаты должны быть конечными числами");
            return v;
        }
    }
}
