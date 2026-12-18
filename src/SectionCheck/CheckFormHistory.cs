using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace SectionCheck
{
    internal partial class CheckForm
    {
        CheckHistoryEntry historyEntry;
        readonly Label exclusionState = new Label { AutoSize = true, ForeColor = Color.DarkOrange };
        Button saveExclusions;
        public string ConfigPath
        {
            get { return config; }
        }
        bool ViewingHistory
        {
            get { return historyEntry != null; }
        }

        public void UpdateExclusionState()
        {
            exclusionState.Text = controller.HasPendingExclusions
                ? "Изменения исключений не сохранены: " + controller.PendingExclusionCount
                : "";
            if (saveExclusions != null)
                saveExclusions.Enabled = controller.HasPendingExclusions && !controller.IsBusy;
        }

        public bool ConfirmSaveExclusions()
        {
            if (!controller.HasPendingExclusions)
                return true;
            using (
                var form = new Form
                {
                    Text = "Сохранить изменения исключений?",
                    Width = 520,
                    Height = 205,
                    MinimizeBox = false,
                    MaximizeBox = false,
                    StartPosition = FormStartPosition.CenterParent,
                    FormBorderStyle = FormBorderStyle.FixedDialog,
                }
            )
            {
                UxDialog.Setup(form);
                var label = new Label
                {
                    Text =
                        "Добавление и возврат исключённых пар ещё не сохранены.\r\n\r\nЗаписать изменения в модель? После этого сохраните / синхронизируйте проект Revit для передачи коллегам.",
                    Dock = DockStyle.Fill,
                    Padding = new Padding(12),
                };
                var actions = new FlowLayoutPanel
                {
                    Dock = DockStyle.Bottom,
                    AutoSize = true,
                    FlowDirection = FlowDirection.RightToLeft,
                    Padding = new Padding(8),
                };
                var cancel = UxDialog.Button("Отмена", null);
                cancel.DialogResult = DialogResult.Cancel;
                var save = UxDialog.Button("Сохранить", null);
                save.DialogResult = DialogResult.OK;
                actions.Controls.AddRange(new Control[] { cancel, save });
                form.Controls.Add(label);
                form.Controls.Add(actions);
                form.CancelButton = cancel;
                form.AcceptButton = save;
                return form.ShowDialog(this) == DialogResult.OK;
            }
        }

        void SaveExclusions(object sender, EventArgs e)
        {
            controller.Submit(ui =>
            {
                controller.CommitExclusions();
                SetMessage(
                    "Изменения исключений записаны в модель. Сохраните / синхронизируйте проект Revit."
                );
            });
        }

        void ShowHistory(object sender, EventArgs e)
        {
            var catalog = CheckHistory.List(folder, modelKey);
            using (
                var form = new Form
                {
                    Text = "История проверок текущего проекта",
                    Width = 1050,
                    Height = 520,
                    MinimumSize = new Size(640, 320),
                    StartPosition = FormStartPosition.CenterParent,
                }
            )
            {
                UxDialog.Setup(form);
                var list = new DataGridView
                {
                    Dock = DockStyle.Fill,
                    AutoGenerateColumns = false,
                    ReadOnly = true,
                    AllowUserToAddRows = false,
                    AllowUserToDeleteRows = false,
                    RowHeadersVisible = false,
                    SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                    MultiSelect = false,
                    AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                    AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells,
                };
                list.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
                string[] names =  { "Time", "Sections", "Floors", "Status", "Clashes" },
                    titles =  { "Дата и время", "Секции", "Этажи", "Статус", "Коллизий" };
                for (int i = 0; i < names.Length; i++)
                    list.Columns.Add(
                        new DataGridViewTextBoxColumn
                        {
                            DataPropertyName = names[i],
                            HeaderText = titles[i],
                            MinimumWidth = i == 0 ? 140 : 70,
                        }
                    );
                list.DataSource = catalog.Entries;
                var notice = new Label
                {
                    AutoSize = true,
                    Dock = DockStyle.Top,
                    Padding = new Padding(8),
                    MaximumSize = new Size(1000, 0),
                    Text =
                        "Локальные снимки результатов. Геометрия модели после проверки могла измениться. "
                        + (
                            catalog.Entries.Count == 0
                                ? "Сохранённых проверок этого проекта пока нет. "
                                : ""
                        )
                        + (
                            catalog.Errors.Count > 0
                                ? "Не удалось прочитать файлов: "
                                    + catalog.Errors.Count
                                    + ". Подробности доступны по кнопке ниже."
                                : ""
                        ),
                };
                form.SizeChanged += (s, a) =>
                    notice.MaximumSize = new Size(Math.Max(250, form.ClientSize.Width - 20), 0);
                var actions = new FlowLayoutPanel
                {
                    Dock = DockStyle.Bottom,
                    AutoSize = true,
                    Padding = new Padding(8),
                };
                var open = UxDialog.Button("Открыть проверку", (s, a) =>
                {
                    var selected =
                        list.CurrentRow == null
                            ? null
                            : list.CurrentRow.DataBoundItem as CheckHistoryEntry;
                    if (selected == null)
                        return;
                    try
                    {
                        LoadHistoricalReport(selected);
                        form.DialogResult = DialogResult.OK;
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(form, "Не удалось открыть проверку: " + ex.Message);
                    }
                });
                open.Enabled = catalog.Entries.Count > 0;
                var close = UxDialog.Button("Закрыть", null);
                close.DialogResult = DialogResult.Cancel;
                actions.Controls.AddRange(new Control[] { open, close });
                if (catalog.Errors.Count > 0)
                    actions.Controls.Add(
                        UxDialog.Button("Ошибки чтения", (s, a) =>
                            MessageBox.Show(
                                form,
                                String.Join(Environment.NewLine, catalog.Errors),
                                "История проверок"
                            )
                        )
                    );
                list.CellDoubleClick += (s, a) =>
                {
                    if (a.RowIndex >= 0)
                        open.PerformClick();
                };
                form.Controls.Add(list);
                form.Controls.Add(notice);
                form.Controls.Add(actions);
                form.CancelButton = close;
                form.ShowDialog(this);
            }
        }

        void LoadHistoricalReport(CheckHistoryEntry entry)
        {
            var copy = Json.Read<CheckReport>(Json.Write(entry.Report));
            if (copy.Model != modelKey)
                throw new InvalidOperationException("Проверка относится к другому проекту.");
            LoadReport(copy, entry.Path);
            historyEntry = entry;
            RebuildDisplayedRows(new Settings());
            ApplyFilters();
            comparisonText =
                "История: "
                + entry.Time
                + ". Геометрия модели могла измениться. "
                + (
                    entry.HasExclusionSnapshot
                        ? "Показан сохранённый снимок исключений."
                        : "В старом отчёте список исключений не сохранялся; показаны исходные результаты."
                );
            UpdateMissingSystems(report);
            SetMessage(
                comparisonText + " Режим просмотра: для изменений выполните новую проверку."
            );
        }

        void ArchiveRun(CheckReport value, Settings settings)
        {
            try
            {
                CheckHistory.Save(value, settings.Exclusions, folder);
            }
            catch (Exception ex)
            {
                DiagnosticLog.Record("Check history", ex);
                MessageBox.Show(
                    this,
                    "Не удалось сохранить историю запуска. Текущий результат остаётся в окне.\r\n"
                        + ex.Message,
                    "История проверок",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );
            }
        }
    }
}
