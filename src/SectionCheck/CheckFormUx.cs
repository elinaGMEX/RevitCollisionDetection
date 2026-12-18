using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace SectionCheck
{
    internal partial class CheckForm
    {
        readonly ToolTip hints = new ToolTip { AutoPopDelay = 15000 };
        readonly TextBox search = new FilterSearchBox { Width = 260 };
        readonly ComboBox resultFilter = Filter(
            new[]
            {
                "Все результаты",
                "Коллизия",
                "Не проверено",
                "Устранено проверкой",
                "Касание",
            },
            190
        );
        readonly ComboBox minimumDiameter = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 125,
            Margin = new Padding(8, 6, 0, 0),
        };
        double? MinimumDiameter
        {
            get
            {
                return minimumDiameter.SelectedIndex <= 0
                    ? (double?)null
                    : PipeDiameterFilter.Diameters[minimumDiameter.SelectedIndex - 1];
            }
        }
        readonly ComboBox ownerFilter = Filter(
            new[] { "Все ответственные", "Не назначен", "ВК", "ОВ", "ЭО" },
            155
        );
        readonly ComboBox exportScope = Filter(new[] { "Текущий список", "Вся проверка" }, 155);
        readonly Label rowCount = new Label { AutoSize = true, Margin = new Padding(8, 8, 0, 0) };
        readonly Label rulesSummary = new Label { AutoSize = true };
        readonly Label comparisonSummary = new Label { AutoSize = true };
        readonly TextBox details = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            Dock = DockStyle.Fill,
            ScrollBars = ScrollBars.Vertical,
            BackColor = SystemColors.Window,
            BorderStyle = BorderStyle.None,
        };
        readonly List<Button> selectedActions = new List<Button>();
        readonly List<ToolStripMenuItem> reportActions = new List<ToolStripMenuItem>();
        readonly List<ToolStripMenuItem> managementItems = new List<ToolStripMenuItem>();
        MenuStrip managementStrip;
        List<Exclusion> lastExclusions = new List<Exclusion>();
        Button undoExclusion;
        SplitContainer resultSplit;
        bool refreshingFilters;
        string comparisonText = "",
            modelKey;

        static ComboBox Filter(string[] values, int width)
        {
            var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = width };
            box.Items.AddRange(values);
            box.SelectedIndex = 0;
            return box;
        }

        void InitializeUx()
        {
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9F);
            Text =
                "Координация инженерных сетей "
                + typeof(Engine).Assembly.GetName().Version.ToString(3)
                + " — Revit 2023";
            Size = new Size(1280, 900);
            MinimumSize = new Size(680, 430);
            StartPosition = FormStartPosition.Manual;
            WindowLayout.Configure(
                app.MainWindowHandle,
                Path.Combine(Path.GetDirectoryName(config), "window-layout.json")
            );
            WindowLayout.Attach(this, new Size(1280, 900), new Size(680, 430));
            modelKey = Identity.Model(app.ActiveUIDocument.Document);
            var shell = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 6,
                Padding = new Padding(8),
            };
            for (int i = 0; i < 4; i++)
                shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var top = new FlowLayoutPanel
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
            };
            var selectors = new FlowLayoutPanel { AutoSize = true, WrapContents = true };
            selectors.Controls.Add(
                new Label
                {
                    Text = "Секция",
                    AutoSize = true,
                    Margin = new Padding(0, 8, 3, 0),
                }
            );
            var sectionColumn = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Margin = new Padding(0, 3, 6, 3),
            };
            var sectionLine = new FlowLayoutPanel
            {
                AutoSize = true,
                WrapContents = false,
                Margin = new Padding(0),
                Padding = new Padding(0),
            };
            section.Margin = new Padding(0);
            section.AccessibleName = "Номер строительной секции";
            sectionLine.Controls.Add(section);
            var plus = Add(sectionLine, "+", AddSection);
            StylePlus(plus, section, "Добавить секцию к проверке");
            hints.SetToolTip(
                plus,
                "Добавить ещё одну секцию. Крестик справа убирает её из проверки."
            );
            sectionColumn.Controls.Add(sectionLine);
            sectionColumn.Controls.Add(sectionTags);
            selectors.Controls.Add(sectionColumn);
            selectors.Controls.Add(
                new Label
                {
                    Text = "Этаж",
                    AutoSize = true,
                    Margin = new Padding(8, 8, 3, 0),
                }
            );
            var floorColumn = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Margin = new Padding(0, 3, 0, 3),
            };
            var floorLine = new FlowLayoutPanel
            {
                AutoSize = true,
                WrapContents = false,
                Margin = new Padding(0),
                Padding = new Padding(0),
            };
            floorList.Margin = new Padding(0);
            floorLine.Controls.Add(floorList);
            var floorPlus = Add(floorLine, "+", AddFloor);
            StylePlus(floorPlus, floorList, "Добавить этаж к проверке");
            hints.SetToolTip(
                floorPlus,
                "Добавить ещё один этаж. Крестик справа убирает его из проверки."
            );
            floorColumn.Controls.Add(floorLine);
            floorColumn.Controls.Add(floorTags);
            selectors.Controls.Add(floorColumn);
            top.Controls.Add(selectors);
            var primary = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            Add(primary, "Запустить проверку", Run);
            SelectAction(primary, "Показать пару на плане", ShowIssue);
            Add(primary, "История проверок", ShowHistory);
            top.Controls.Add(primary);
            shell.Controls.Add(top, 0, 0);
            var tools = new FlowLayoutPanel
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                WrapContents = true,
            };
            managementStrip = new MenuStrip
            {
                AutoSize = true,
                Dock = DockStyle.Top,
                Font = Font,
                Padding = new Padding(8, 2, 0, 2),
            };
            var management = new ToolStripMenuItem("Управление")
            {
                AutoSize = true,
                ToolTipText = "Состав моделей, правила, отчёты и настройки",
            };
            managementStrip.Items.Add(management);
            managementStrip.Items.Add(
                new ToolStripMenuItem("Инструкция", null, (s, e) => UxDialog.Help(this))
                {
                    AutoSize = true,
                    ToolTipText = "Краткая инструкция по работе с плагином",
                }
            );
            ManagementItem(management, "Состав моделей", EditSources, false);
            ManagementItem(management, "Типы и зазоры", EditOptions, false);
            ManagementItem(management, "Пути эвакуации", EditZones, false);
            ManagementItem(management, "Отчёт", OpenReport, true);
            ManagementItem(management, "Сохранить PDF", SavePdf, true);
            ManagementItem(management, "Полнота проверки", ShowCoverage, true);
            ManagementItem(management, "Границы и секции", EditScope, false);
            ManagementItem(management, "Настройки", EditConfig, false);
            SelectAction(tools, "Исключить из проверки", Exclude);
            Add(tools, "Исключённые пары", ManageExclusions);
            undoExclusion = Add(tools, "Отменить последнее исключение", UndoLastExclusion);
            undoExclusion.Enabled = false;
            saveExclusions = Add(tools, "Сохранить исключения", SaveExclusions);
            saveExclusions.Enabled = false;
            tools.Controls.Add(
                new Label
                {
                    Text = "Область отчёта",
                    AutoSize = true,
                    Margin = new Padding(8, 8, 2, 0),
                }
            );
            tools.Controls.Add(exportScope);
            shell.Controls.Add(tools, 0, 3);

            shell.Controls.Add(CreateFilters(), 0, 2);
            var card = new CheckBox
            {
                Text = "Карточка пары",
                AutoSize = true,
                Checked = true,
                Margin = new Padding(8, 8, 0, 0),
            };
            tools.Controls.Add(card);
            resultSplit = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Panel1MinSize = 0,
                Panel2MinSize = 0,
            };
            resultSplit.Panel1.Controls.Add(categories);
            var detailPanel = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12),
                BackColor = SystemColors.Window,
            };
            detailPanel.Controls.Add(details);
            resultSplit.Panel2.Controls.Add(detailPanel);
            shell.Controls.Add(resultSplit, 0, 4);
            var bottom = new FlowLayoutPanel
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Padding = new Padding(4),
            };
            bottom.Controls.Add(rulesSummary);
            bottom.Controls.Add(comparisonSummary);
            bottom.Controls.Add(missingSystems);
            status.ForeColor = Color.FromArgb(50, 60, 70);
            bottom.Controls.Add(exclusionState);
            bottom.Controls.Add(status);
            shell.Controls.Add(bottom, 0, 5);
            Controls.Add(shell);
            Controls.Add(managementStrip);
            MainMenuStrip = managementStrip;
            if (RuntimeEntry.ShowUpdates != null)
                managementStrip.Items.Add(
                    new ToolStripMenuItem("Обновления", null, (s, e) => RuntimeEntry.ShowUpdates())
                    {
                        AutoSize = true,
                    }
                );
            SetupGrid();
            minimumDiameter.SelectedIndexChanged += (s, e) => ApplyFilters();
            search.TextChanged += (s, e) => ApplyFilters();
            resultFilter.SelectedIndexChanged += (s, e) => ApplyFilters();
            ownerFilter.SelectedIndexChanged += (s, e) => ApplyFilters();
            card.CheckedChanged += (s, e) =>
            {
                resultSplit.Panel2Collapsed = !card.Checked;
                ResizeResults();
            };
            SizeChanged += (s, e) => ResizeResults();
            FormClosing += (s, e) =>
            {
                if (AllowClose)
                    return;
                e.Cancel = true;
                controller.RequestClose();
            };
            FormClosed += (s, e) =>
            {
                hints.Dispose();
                controller.Dispose();
            };
            floorList.SelectedIndexChanged += (s, e) => UpdateFloorSelection();
            floorTags.Changed += (s, e) => UpdateFloorSelection();
            RefreshSections();
            RenderSectionTags();
            var settings = Settings.Load(config);
            availableFloors = Floors.Collect(app.ActiveUIDocument.Document, settings);
            floorList.Items.AddRange(availableFloors.Cast<object>().ToArray());
            floorTags.Configure(availableFloors.Cast<object>().ToArray(), false, floorList.Width);
            floorList.Items.Add(new FloorChoice { Key = "*", Name = "Все этажи" });
            var basement = availableFloors.Where(f => f.IsBasement).ToList();
            if (basement.Count == 1)
                floorList.SelectedItem = basement[0];
            RefreshReadiness();
            BuildCategories();
            SetMessage(
                "Откройте «Управление → Состав моделей», выберите секцию и этаж. Подробности — «Инструкция»."
            );
            Shown += (s, e) => ResizeResults();
            UpdateSelection();
        }

        void StylePlus(Button plus, ComboBox box, string name)
        {
            plus.AutoSize = false;
            plus.Size = new Size(30, box.PreferredHeight);
            plus.MinimumSize = new Size(30, box.PreferredHeight);
            plus.Margin = new Padding(5, 0, 0, 0);
            plus.AccessibleName = name;
            box.SizeChanged += (s, e) =>
            {
                plus.MinimumSize = new Size(30, box.Height);
                plus.Height = box.Height;
            };
        }

        void SetupGrid()
        {
            grid.BindingContext = new BindingContext();
            grid.AutoGenerateColumns = false;
            grid.ReadOnly = false;
            grid.EditMode = DataGridViewEditMode.EditOnEnter;
            grid.RowHeadersVisible = false;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
            grid.RowTemplate.Height = 46;
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            grid.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            grid.ShowCellToolTips = true;
            grid.Columns.Add(
                new DataGridViewTextBoxColumn
                {
                    Name = "Номер",
                    DataPropertyName = "Номер",
                    HeaderText = "№",
                    ReadOnly = true,
                    Width = 48,
                    MinimumWidth = 42,
                    AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
                    SortMode = DataGridViewColumnSortMode.NotSortable,
                }
            );
            foreach (
                var name in new[]
                {
                    "Результат_проверки",
                    "Первый_элемент",
                    "Второй_элемент",
                    "Кто_исправляет",
                }
            )
            {
                DataGridViewColumn column =
                    name == "Кто_исправляет"
                        ? (DataGridViewColumn)
                            new DataGridViewComboBoxColumn
                            {
                                DataSource = CollisionPresentation.Assignees,
                                DisplayStyle = DataGridViewComboBoxDisplayStyle.DropDownButton,
                            }
                        : new DataGridViewTextBoxColumn();
                column.Name = name;
                column.DataPropertyName = name;
                column.HeaderText = name.Replace('_', ' ');
                column.MinimumWidth = name == "Результат_проверки" ? 145 : 85;
                column.ReadOnly = name != "Кто_исправляет";
                grid.Columns.Add(column);
            }
            grid.CellBeginEdit += (s, e) =>
            {
                if (running || controller.IsBusy || ViewingHistory)
                    e.Cancel = true;
            };
            grid.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (
                    grid.IsCurrentCellDirty
                    && grid.CurrentCell != null
                    && grid.CurrentCell.OwningColumn.Name == "Кто_исправляет"
                )
                    grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            grid.CellValueChanged += (s, e) =>
            {
                if (
                    e.RowIndex < 0
                    || e.ColumnIndex < 0
                    || grid.Columns[e.ColumnIndex].Name != "Кто_исправляет"
                )
                    return;
                var row = grid.Rows[e.RowIndex].DataBoundItem as ViewRow;
                if (row == null || report == null)
                    return;
                string value = Convert.ToString(grid.Rows[e.RowIndex].Cells[e.ColumnIndex].Value);
                if (value == row.Issue.Assignee)
                    return;
                try
                {
                    var settings = Settings.Load(config);
                    CollisionNotes.Assign(report, settings, row.Issue, value);
                    StateStore.SaveSettings(config, settings);
                    row.Issue.Assignee = value;
                    row.Кто_исправляет = value;
                    UpdateSelection();
                    SetMessage("Ответственный раздел сохранён. Он будет указан в отчёте.");
                }
                catch (Exception ex)
                {
                    grid.CancelEdit();
                    CollisionNotes.Apply(report, Settings.Load(config));
                    var original = report
                        .Remaining.Concat(report.Unverified)
                        .Concat(report.Touches)
                        .Concat(report.Resolved)
                        .FirstOrDefault(i =>
                            CollisionNotes.Key(i) == CollisionNotes.Key(row.Issue)
                        );
                    if (original != null)
                    {
                        row.Issue.Assignee = original.Assignee;
                        row.Кто_исправляет = original.Assignee;
                    }
                    grid.Refresh();
                    SetMessage("Не удалось сохранить ответственного: " + ex.Message);
                }
            };
            grid.SelectionChanged += (s, e) => UpdateSelection();
            grid.CellDoubleClick += (s, e) =>
            {
                if (
                    e.RowIndex >= 0
                    && e.ColumnIndex >= 0
                    && grid.Columns[e.ColumnIndex].Name != "Кто_исправляет"
                )
                    ShowIssue(s, e);
            };
            grid.CellToolTipTextNeeded += (s, e) =>
            {
                if (e.RowIndex >= 0)
                {
                    var row = grid.Rows[e.RowIndex].DataBoundItem as ViewRow;
                    if (row != null)
                    {
                        string column = e.ColumnIndex < 0 ? "" : grid.Columns[e.ColumnIndex].Name;
                        e.ToolTipText =
                            column == "Первый_элемент" ? ViewRow.Describe(row.Issue.A)
                            : column == "Второй_элемент" ? ViewRow.Describe(row.Issue.B)
                            : row.Issue.Reason ?? "Полные сведения — в карточке пары.";
                    }
                }
            };
            categories.SizeChanged += (s, e) =>
            {
                foreach (Control control in categories.Controls)
                    control.Width = Math.Max(200, categories.ClientSize.Width - 28);
                grid.Height = Math.Max(130, categories.ClientSize.Height - 80);
            };
        }

        void SelectAction(FlowLayoutPanel panel, string text, EventHandler action)
        {
            var b = Add(panel, text, action);
            selectedActions.Add(b);
            hints.SetToolTip(b, "Сначала выберите строку в группе результатов.");
        }

        void ManagementItem(
            ToolStripMenuItem menu,
            string text,
            EventHandler handler,
            bool needsReport
        )
        {
            var item = new ToolStripMenuItem(text);
            item.Click += (sender, args) =>
            {
                RuntimeEntry.BeginUi();
                try
                {
                    handler(sender, args);
                }
                catch (Exception ex)
                {
                    SetMessage("Команда не выполнена: " + ex.Message);
                    MessageBox.Show(this, ex.Message, "Координация инженерных сетей");
                }
                finally
                {
                    RuntimeEntry.EndUi();
                }
            };
            menu.DropDownItems.Add(item);
            managementItems.Add(item);
            if (needsReport)
                reportActions.Add(item);
        }

        bool resizingResults;

        void ResizeResults()
        {
            if (resizingResults || resultSplit == null)
                return;
            resizingResults = true;
            try
            {
                ResultPaneLayout.Apply(resultSplit, ClientSize.Width < 1100);
                foreach (var label in new[] { rulesSummary, comparisonSummary, status })
                    label.MaximumSize = new Size(Math.Max(250, ClientSize.Width - 48), 0);
                foreach (Control warning in missingSystems.Controls)
                    warning.MaximumSize = new Size(Math.Max(250, ClientSize.Width - 80), 0);
            }
            finally
            {
                resizingResults = false;
            }
        }

        void RefreshReadiness()
        {
            try
            {
                var s = Settings.Load(config);
                rulesSummary.Text =
                    "1. Источники: "
                    + (
                        String.IsNullOrEmpty(confirmedSourceSignature)
                            ? "подтвердите ЭОМ, ОВ1, ОВ2, ВК, АР, РБФ"
                            : "состав доступных моделей подтверждён; неполный набор разрешён"
                    )
                    + " · 2. Изоляция: "
                    + (s.CheckInsulation ? "смоделированная" : "выключена")
                    + " · Зазоры: "
                    + (s.MinimumClearanceMm == 0 ? "не проверяются" : s.MinimumClearanceMm + " мм")
                    + " · Системы: "
                    + SystemPairs.Selected(s).Length
                    + "/"
                    + SystemPairs.All.Length
                    + " сравнений · Связи: "
                    + (
                        s.ModelComparisons == null
                            ? "все"
                            : s.ModelComparisons.Count(p => p.Available && p.Enabled)
                                + "/"
                                + s.ModelComparisons.Count(p => p.Available)
                    );
                if (
                    report != null
                    && report.ScopeMinMm != null
                    && report.ScopeMaxMm != null
                    && report.ScopeMinMm.Length > 2
                    && report.ScopeMaxMm.Length > 2
                )
                    rulesSummary.Text += String.Format(
                        System.Globalization.CultureInfo.GetCultureInfo("ru-RU"),
                        " · Высота проверки: {0:0.000}…{1:0.000} м",
                        report.ScopeMinMm[2] / 1000,
                        report.ScopeMaxMm[2] / 1000
                    );
                else
                    rulesSummary.Text +=
                        " · Отступ верха подвала: "
                        + s.BasementCeilingOffsetMm
                        + " мм ниже следующего уровня";
            }
            catch (Exception ex)
            {
                rulesSummary.Text = "Настройки требуют внимания: " + ex.Message;
            }
        }

        bool Matches(ViewRow row)
        {
            return PipeDiameterFilter.Matches(row.Issue, MinimumDiameter)
                && UxResults.Matches(
                    new PresentedCollision
                    {
                        Issue = row.Issue,
                        Result = row.Результат_проверки,
                        HasUnverified = row.HasUnverified,
                    },
                    search.Text,
                    (string)resultFilter.SelectedItem,
                    (string)ownerFilter.SelectedItem
                );
        }

        void ApplyFilters()
        {
            if (refreshingFilters)
                return;
            int previous = expanded;
            expanded = -1;
            grid.Visible = false;
            categories.Controls.Remove(grid);
            BuildCategories();
            if (previous >= 0 && categoryButtons.Any(b => (int)b.Tag == previous))
                ToggleCategory(previous);
            rowCount.Text = "Найдено: " + VisibleRows().Count() + " из " + allRows.Count;
            UpdateSelection();
        }

        void UpdateSelection()
        {
            UpdateExclusionState();
            var row =
                grid.Visible && grid.CurrentRow != null
                    ? grid.CurrentRow.DataBoundItem as ViewRow
                    : null;
            foreach (var b in selectedActions)
                b.Enabled =
                    row != null
                    && !running
                    && !controller.IsBusy
                    && (b.Text == "Показать пару на плане" || !ViewingHistory);
            foreach (var b in reportActions)
                b.Enabled = report != null && !running && !controller.IsBusy;
            if (row == null)
            {
                details.Text =
                    "Выберите группу и строку. Здесь появятся оба элемента, результат геометрии и причина неполной проверки.\r\n\r\nКоллизия — подтверждённое нарушение.\r\nНе проверено — нет уверенного вывода.\r\nУстранено проверкой — подтверждено расчётом.";
                return;
            }
            details.Text =
                "ГЕОМЕТРИЯ: "
                + row.Результат_проверки
                + (
                    row.HasUnverified
                        ? "\r\nЕсть непроверенные условия. Подтверждённая коллизия, если она есть, остаётся актуальной."
                        : ""
                )
                + "\r\nОтветственный: "
                + (String.IsNullOrEmpty(row.Кто_исправляет) ? "не назначен" : row.Кто_исправляет)
                + "\r\n\r\nПЕРВЫЙ ЭЛЕМЕНТ (красный)\r\n"
                + ViewRow.Describe(row.Issue.A)
                + "\r\n\r\nВТОРОЙ ЭЛЕМЕНТ (синий)\r\n"
                + ViewRow.Describe(row.Issue.B)
                + "\r\n\r\nТип: "
                + row.Issue.Kind
                + "\r\nСекции: "
                + row.Секции
                + "\r\nЭтажи: "
                + row.Этажи
                + "\r\n\r\nПричина / действие: "
                + (
                    String.IsNullOrWhiteSpace(row.Issue.Reason)
                        ? "Дополнительных причин нет."
                        : row.Issue.Reason
                )
                + "\r\nКомментарий: "
                + row.Issue.Comment
                + "\r\n\r\nТехнические сведения для поддержки:\r\n"
                + row.Issue.TechnicalReason;
        }

        CheckReport ExportReport()
        {
            bool all = (string)exportScope.SelectedItem == "Вся проверка";
            var rows = all ? allRows : VisibleRows();
            string scope = all
                ? "Вся проверка с учётом сохранённых исключений; без пересчёта геометрии"
                : "Текущий список: "
                    + SelectedSpecialist
                    + "; поиск: "
                    + (String.IsNullOrWhiteSpace(search.Text) ? "нет" : search.Text)
                    + "; "
                    + resultFilter.Text
                    + "; "
                    + ownerFilter.Text
                    + (
                        MinimumDiameter.HasValue
                            ? "; включить в список коллизий диаметры труб " + minimumDiameter.Text
                            : ""
                    );
            return UxResults.ExportView(
                report,
                rows.Select(r => new PresentedCollision
                {
                    Issue = r.Issue,
                    Result = r.Результат_проверки,
                    HasUnverified = r.HasUnverified,
                }),
                scope
            );
        }

        void UndoLastExclusion(object sender, EventArgs e)
        {
            controller.Submit(ui =>
            {
                var settings = controller.ProjectSettings(config);
                int count = UxExclusions.Undo(settings, lastExclusions);
                if (count == 0)
                {
                    SetMessage("Последнее исключение уже отменено или изменено.");
                    return;
                }
                controller.StageProjectExclusions(settings);
                lastExclusions.Clear();
                undoExclusion.Enabled = false;
                RefreshDisplayedExclusions(settings);
                SetMessage(
                    "Исключение отменено в списке окна. Нажмите «Сохранить исключения» или сохраните изменения при закрытии окна."
                );
            });
        }

        void ManageExclusions(object sender, EventArgs e)
        {
            controller.Submit(ui =>
            {
                var settings = controller.ProjectSettings(config);
                var items = settings.Exclusions.Where(x => x.Model == modelKey).ToList();
                var selected = new List<Exclusion>();
                using (
                    var form = new Form
                    {
                        Text = "Общие исключения проекта — вернуть в проверку",
                        Width = 900,
                        Height = 500,
                    }
                )
                {
                    UxDialog.Setup(form);
                    var list = new ListBox
                    {
                        Dock = DockStyle.Fill,
                        SelectionMode = SelectionMode.MultiExtended,
                        HorizontalScrollbar = true,
                    };
                    foreach (var x in items)
                        list.Items.Add(
                            "Секция "
                                + (x.Section ?? "все")
                                + " · "
                                + x.Reason
                                + " · "
                                + (x.CreatedUtc ?? "ранее")
                                + " · "
                                + (x.Author ?? "")
                                + " · ID "
                                + UxExclusions.ElementId(x.A)
                                + " / ID "
                                + UxExclusions.ElementId(x.B)
                        );
                    var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
                    var restore = UxDialog.Button("Вернуть выбранные в проверку", (s, a) =>
                    {
                        selected = list.SelectedIndices.Cast<int>().Select(i => items[i]).ToList();
                        if (selected.Count == 0)
                            return;
                        if (
                            MessageBox.Show(
                                form,
                                "Вернуть пар в общий список проверки: "
                                    + selected.Count
                                    + "? Изменение действует для всех пользователей проекта после сохранения / синхронизации.",
                                "Возврат исключений",
                                MessageBoxButtons.OKCancel,
                                MessageBoxIcon.Question
                            ) == DialogResult.OK
                        )
                            form.DialogResult = DialogResult.OK;
                    });
                    var localImport = UxDialog.Button(
                        "Перенести исключения из локальных настроек",
                        (s, a) =>
                        {
                            try
                            {
                                int count = controller.MigrateLocalExclusions(config);
                                form.DialogResult = DialogResult.Cancel;
                                RefreshProjectExclusions();
                                SetMessage(
                                    "Подготовлено исключений: "
                                        + count
                                        + ". Нажмите «Сохранить исключения»."
                                );
                            }
                            catch (Exception ex)
                            {
                                MessageBox.Show(form, ex.Message, "Перенос исключений");
                            }
                        }
                    );
                    var import = UxDialog.Button("Перенести прежние исключения…", (s, a) =>
                    {
                        using (
                            var dialog = new OpenFileDialog
                            {
                                Title = "Прежние исключения этого проекта",
                                Filter = "Исключения GMEX (*.json)|*.json",
                                CheckFileExists = true,
                            }
                        )
                            if (dialog.ShowDialog(form) == DialogResult.OK)
                            {
                                try
                                {
                                    int count = controller.ImportProjectExclusions(
                                        File.ReadAllText(dialog.FileName)
                                    );
                                    form.DialogResult = DialogResult.Cancel;
                                    RefreshProjectExclusions();
                                    SetMessage(
                                        "Подготовлено исключений: "
                                            + count
                                            + ". Нажмите «Сохранить исключения»."
                                    );
                                }
                                catch (Exception ex)
                                {
                                    MessageBox.Show(
                                        form,
                                        "Перенос не выполнен: " + ex.Message,
                                        "Общие исключения проекта"
                                    );
                                }
                            }
                    });
                    var close = UxDialog.Button("Закрыть", null);
                    close.DialogResult = DialogResult.Cancel;
                    actions.Controls.AddRange(
                        new Control[] { restore, localImport, import, close }
                    );
                    form.Controls.Add(list);
                    form.Controls.Add(
                        new Label
                        {
                            Dock = DockStyle.Top,
                            Height = 62,
                            Text =
                                "Единый список исключений хранится в модели Revit. Для передачи коллегам сохраните / синхронизируйте проект; коллегам нужно обновить данные и использовать версию с общими исключениями. Исключение не исправляет геометрию.",
                        }
                    );
                    form.Controls.Add(actions);
                    form.CancelButton = close;
                    if (form.ShowDialog(this) != DialogResult.OK)
                        return;
                }
                foreach (var item in selected)
                    settings.Exclusions.Remove(item);
                controller.StageProjectExclusions(settings);
                RefreshDisplayedExclusions(settings);
                RefreshReadiness();
                SetMessage(
                    "Пары возвращены в список окна. Нажмите «Сохранить исключения» или сохраните изменения при закрытии окна. Для ранее пропущенных геометрией пар потребуется новая проверка."
                );
            });
        }
    }
}
