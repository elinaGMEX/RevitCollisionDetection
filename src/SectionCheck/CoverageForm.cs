using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace SectionCheck
{
    internal sealed class CoverageForm : Form
    {
        public CoverageForm(CheckReport report)
        {
            Text = "Полнота проверки — что требует внимания";
            Width = 1100;
            Height = 600;
            StartPosition = FormStartPosition.CenterParent;
            var explanation = new Label
            {
                Dock = DockStyle.Top,
                Height = 60,
                Padding = new Padding(10),
                Text =
                    "Это причины неполноты проверки, а не сообщение о сбое Revit.\nЗдесь указано, в чём проблема и что нужно сделать.",
            };
            var grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AutoGenerateColumns = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells,
                RowHeadersVisible = false,
            };
            grid.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            var rows = report
                .CoverageIssues.Select(i => new CoverageRow
                {
                    Проблема = i.Description,
                    Что_сделать = i.Action,
                    Подробности = i.Details,
                })
                .ToList();
            if (rows.Count == 0)
                rows.AddRange(
                    report.Limitations.Select(s => new CoverageRow
                    {
                        Проблема = s,
                        Что_сделать = "См. подробности в отчёте.",
                    })
                );
            int pairs = report.Unverified.Count(i => i.B != null),
                elements = report.Unverified.Count(i => i.B == null);
            if (pairs + elements > 0)
                rows.Add(
                    new CoverageRow
                    {
                        Проблема =
                            "Геометрия: не проверено пар — "
                            + pairs
                            + ", элементов — "
                            + elements
                            + ".",
                        Что_сделать =
                            "Выберите соответствующие строки «Не проверено» в списке коллизий. Причина указана в примечании; можно показать пару на плане.",
                        Подробности = "Результат геометрии не подменяется отсутствием коллизии.",
                    }
                );
            int overlays = report.Links.Count(l =>
                !l.RequiredForHost && l.ReferenceType == "Overlay"
            );
            if (overlays > 0)
                rows.Add(
                    new CoverageRow
                    {
                        Проблема = "Справочно: вложенных наложений Overlay — " + overlays + ".",
                        Что_сделать =
                            "Ничего исправлять не нужно: эти наложения Revit не передаёт в основную модель.",
                        Подробности =
                            "Они не считаются потерянными связями и не блокируют проверку сами по себе.",
                    }
                );
            if (rows.Count == 0)
                rows.Add(
                    new CoverageRow
                    {
                        Проблема = "Ограничений полноты не обнаружено.",
                        Что_сделать = "Результаты проверки показаны в списке коллизий.",
                    }
                );
            grid.Columns.Add(
                new DataGridViewTextBoxColumn
                {
                    DataPropertyName = "Проблема",
                    HeaderText = "Проблема",
                }
            );
            grid.Columns.Add(
                new DataGridViewTextBoxColumn
                {
                    DataPropertyName = "Что_сделать",
                    HeaderText = "Что сделать",
                }
            );
            var technical = new TextBox
            {
                Dock = DockStyle.Bottom,
                Height = 65,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Visible = false,
            };
            var showTechnical = new CheckBox
            {
                Text = "Технические сведения для поддержки",
                Dock = DockStyle.Bottom,
                Height = 28,
            };
            showTechnical.CheckedChanged += (s, e) => technical.Visible = showTechnical.Checked;
            grid.SelectionChanged += (s, e) =>
            {
                var row =
                    grid.CurrentRow == null ? null : grid.CurrentRow.DataBoundItem as CoverageRow;
                technical.Text = row == null ? "" : row.Подробности;
            };
            Controls.Add(technical);
            Controls.Add(showTechnical);
            grid.DataSource = rows;
            var close = new Button
            {
                Text = "Закрыть",
                Dock = DockStyle.Bottom,
                Height = 34,
            };
            close.Click += (s, e) => Close();
            Controls.Add(grid);
            Controls.Add(explanation);
            Controls.Add(close);
        }

        sealed class CoverageRow
        {
            public string Проблема { get; set; }
            public string Что_сделать { get; set; }
            public string Подробности { get; set; }
        }
    }
}
