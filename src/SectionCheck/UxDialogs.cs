using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace SectionCheck
{
    internal static class UxDialog
    {
        public static void Setup(Form form)
        {
            var preferred = form.Size;
            var minimum = form.MinimumSize;
            form.AutoScaleDimensions = new SizeF(96F, 96F);
            form.AutoScaleMode = AutoScaleMode.Dpi;
            form.Font = new Font("Segoe UI", 9F);
            form.StartPosition = FormStartPosition.CenterParent;
            form.MinimizeBox = false;
            WindowLayout.Attach(form, preferred, minimum);
        }

        public static Button Button(string text, EventHandler action)
        {
            var b = new Button
            {
                Text = text,
                AutoSize = true,
                MinimumSize = new Size(85, 30),
            };
            if (action != null)
                b.Click += action;
            return b;
        }

        public static void Help(IWin32Window owner)
        {
            using (
                var form = new Form
                {
                    Text = "Инструкция — " + typeof(Engine).Assembly.GetName().Version.ToString(3),
                    Width = 830,
                    Height = 650,
                }
            )
            {
                Setup(form);
                var text = new TextBox
                {
                    Multiline = true,
                    ReadOnly = true,
                    Dock = DockStyle.Fill,
                    ScrollBars = ScrollBars.Vertical,
                    BackColor = SystemColors.Window,
                    BorderStyle = BorderStyle.None,
                    Text =
                        "ПЕРВАЯ ПРОВЕРКА\r\n1. Откройте «Управление → Состав моделей», проверьте состав разделов: ЭОМ, ОВ1, ОВ2, ВК, АР, РБФ. Открытая основная модель ВК засчитывается без повторной связи. Можно продолжить без части связей; отсутствующие разделы будут показаны красным как непроверенные.\r\n2. Выберите секцию и этаж. Кнопки «+» у секции и этажа добавляют списки для одной проверки; крестики убирают дополнительные строки. Границы определяются по секционным осям; подробности — «Управление → Границы и секции».\r\n3. В «Управление → Типы и зазоры» выберите изоляцию и зазор. Все поддерживаемые пары систем проверяются автоматически. Затем нажмите «Запустить проверку» и подтвердите актуальный состав моделей. Расчёт доступных моделей запускается и при неполном составе. Итог будет отмечен как неполный. 0 мм отключает проверку зазоров. Учитывается только смоделированная изоляция.\r\n\r\nРЕЗУЛЬТАТ ГЕОМЕТРИИ\r\nКоллизия — есть подтверждённое нарушение. Если часть условий не проверена, это отдельно указано в карточке; подтверждённое пересечение не скрывается.\r\nНе проверено — данных недостаточно для уверенного вывода. Причина находится в карточке пары и в «Управление → Полнота проверки».\r\nУстранено проверкой — расчёт подтвердил отсутствие прежнего нарушения в сопоставимых условиях. Недоступный источник, исключение и исчезновение строки не означают исправление.\r\n\r\nПРОСМОТР\r\nВкладки ВК, ОВ, ЭО и фильтры результата и ответственного меняют список. Поиск принимает ID, имя, систему и файл; несколько слов ищутся вместе. Фильтр «Не проверено» включает и подтверждённые коллизии с непроверенными условиями. Выберите строку: оба элемента, причины и технические сведения находятся в карточке справа или снизу.\r\n«Показать пару на плане» приближает существующий план: первый элемент красный, второй синий. Escape сбрасывает показ; список сохраняется. Можно свернуть карточку для обзора модели.\r\n\r\nИСКЛЮЧЕНИЯ\r\n«Исключить из проверки» требует причины и подтверждения. Модель не исправляется. «Исключённые пары» показывает сохранённые исключения; выберите нужное и верните в проверку.\r\n\r\nПОВТОРНАЯ ПРОВЕРКА И ОТЧЁТ\r\nЗапустите расчёт повторно после изменения модели. Сводка показывает новые, сохраняющиеся, устранённые и непроверенные пары. Сравнение списков доступно только для сопоставимых запусков этого окна; подтверждение устранения выполняет расчёт.\r\nДля HTML и PDF явно выберите «Текущий список» либо «Вся проверка». Полнота и исходные данные всегда сохраняются. Отчёты находятся в Документы\\SectionCheck\\Reports.\r\n\r\nПлагин не изменяет трассы, не сохраняет и не синхронизирует RVT. Разработчик: GMEX. Версия "
                        + typeof(Engine).Assembly.GetName().Version.ToString(3)
                        + " для Revit 2023.",
                };
                var close = Button("Закрыть", (s, e) => form.Close());
                close.Dock = DockStyle.Bottom;
                form.Controls.Add(text);
                form.Controls.Add(close);
                form.ShowDialog(owner);
            }
        }
    }

    internal sealed class ExclusionReasonForm : Form
    {
        public string Reason { get; private set; }

        public ExclusionReasonForm(
            Issue issue,
            System.Collections.Generic.IEnumerable<string> previousReasons = null
        )
        {
            Text = "Исключить пару из проверки?";
            Width = 620;
            Height = 340;
            UxDialog.Setup(this);
            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(12),
            };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(
                new Label
                {
                    AutoSize = true,
                    MaximumSize = new Size(550, 0),
                    Text =
                        "Элементы: ID "
                        + issue.A.Id
                        + " / ID "
                        + issue.B.Id
                        + "\r\nПара будет сразу убрана из списка без пересчёта и исключена из следующих проверок выбранных секций. Это не исправляет коллизию. Вернуть её можно через «Исключённые пары».",
                }
            );
            layout.Controls.Add(
                new Label
                {
                    Text = "Причина исключения: введите новую или выберите сохранённую",
                    AutoSize = true,
                }
            );
            var reason = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                MaxLength = 2000,
                ScrollBars = ScrollBars.Vertical,
                AccessibleName = "Причина исключения",
            };
            var history = new ComboBox
            {
                Dock = DockStyle.Top,
                DropDownStyle = ComboBoxStyle.DropDownList,
                AccessibleName = "Сохранённые причины исключения",
                MaxDropDownItems = 10,
            };
            var saved = (previousReasons ?? new string[0]).ToArray();
            history.Items.Add(
                saved.Length == 0 ? "Сохранённых причин пока нет" : "Выберите сохранённую причину"
            );
            history.Items.AddRange(saved.Cast<object>().ToArray());
            history.SelectedIndex = 0;
            history.Enabled = saved.Length > 0;
            history.SelectedIndexChanged += (s, e) =>
            {
                if (history.SelectedIndex > 0)
                    reason.Text = (string)history.SelectedItem;
            };
            var editor = new Panel { Dock = DockStyle.Fill };
            editor.Controls.Add(reason);
            editor.Controls.Add(history);
            layout.Controls.Add(editor);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
            var apply = UxDialog.Button("Исключить из проверки", (s, e) =>
            {
                if (String.IsNullOrWhiteSpace(reason.Text))
                {
                    MessageBox.Show(
                        this,
                        "Укажите причину. Без причины исключение не сохраняется."
                    );
                    reason.Focus();
                    return;
                }
                Reason = reason.Text.Trim();
                DialogResult = DialogResult.OK;
            });
            var cancel = UxDialog.Button("Отмена", null);
            cancel.DialogResult = DialogResult.Cancel;
            actions.Controls.AddRange(new Control[] { apply, cancel });
            layout.Controls.Add(actions);
            Controls.Add(layout);
            CancelButton = cancel;
        }
    }

    internal sealed class BasicSettingsForm : Form
    {
        public Settings Value { get; private set; }

        public BasicSettingsForm(Settings original)
        {
            Value = Json.Read<Settings>(Json.Write(original));
            Value.LoadedFingerprint = original.LoadedFingerprint;
            Text = "Правила и настройки проверки";
            Width = 720;
            Height = 520;
            UxDialog.Setup(this);
            var layout = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                Padding = new Padding(14),
            };
            var isolation = new CheckBox
            {
                AutoSize = true,
                Text = "Учитывать смоделированную изоляцию",
                Checked = Value.CheckInsulation,
            };
            var gap = new NumericUpDown
            {
                Width = 160,
                DecimalPlaces = 2,
                Minimum = 0,
                Maximum = 5000,
                Value = (decimal)Value.MinimumClearanceMm,
            };
            var zoom = new NumericUpDown
            {
                Width = 160,
                Minimum = 100,
                Maximum = 100000,
                Value = (decimal)Math.Min(100000, Math.Max(100, Value.VisualizationZoomHalfSizeMm)),
            };
            var limit = new NumericUpDown
            {
                Width = 160,
                Minimum = 1,
                Maximum = 86400,
                Value = Math.Min(86400, Math.Max(1, Value.MaxRunSeconds)),
            };
            var basementOffset = new NumericUpDown
            {
                Width = 160,
                DecimalPlaces = 0,
                Minimum = 0,
                Maximum = 3000,
                Value = (decimal)Value.BasementCeilingOffsetMm,
            };
            var grids = new CheckBox
            {
                AutoSize = true,
                Text = "Определять границы по секционным осям",
                Checked = Value.UseGridSectionBounds,
            };
            layout.Controls.Add(
                new Label
                {
                    AutoSize = true,
                    MaximumSize = new Size(620, 0),
                    Text =
                        "Значения применяются к следующему запуску. Сохранённые результаты не пересчитываются автоматически. Все поддерживаемые пары систем проверяются автоматически. Источники настраиваются отдельной кнопкой.",
                }
            );
            layout.Controls.Add(isolation);
            layout.Controls.Add(
                new Label
                {
                    AutoSize = true,
                    Text = "Минимальный зазор, мм (0 — проверка зазоров отключена)",
                }
            );
            layout.Controls.Add(gap);
            layout.Controls.Add(grids);
            layout.Controls.Add(
                new Label
                {
                    AutoSize = true,
                    Text = "Верх подвала ниже следующего уровня, мм (300: с 0,000 до −0,300 м)",
                }
            );
            layout.Controls.Add(basementOffset);
            layout.Controls.Add(
                new Label { AutoSize = true, Text = "Половина области приближения на плане, мм" }
            );
            layout.Controls.Add(zoom);
            layout.Controls.Add(
                new Label { AutoSize = true, Text = "Предельное время одного расчёта, секунд" }
            );
            layout.Controls.Add(limit);
            var actions = new FlowLayoutPanel { AutoSize = true };
            var save = UxDialog.Button("Применить", (s, e) =>
            {
                Value.CheckInsulation = isolation.Checked;
                Value.MinimumClearanceMm = (double)gap.Value;
                Value.UseGridSectionBounds = grids.Checked;
                Value.BasementCeilingOffsetMm = (double)basementOffset.Value;
                Value.VisualizationZoomHalfSizeMm = (double)zoom.Value;
                Value.MaxRunSeconds = (int)limit.Value;
                DialogResult = DialogResult.OK;
            });
            var defaults = UxDialog.Button("Значения поставки", (s, e) =>
            {
                isolation.Checked = false;
                gap.Value = 0;
                grids.Checked = true;
                basementOffset.Value = 300;
                zoom.Value = 1000;
                limit.Value = 300;
            });
            var cancel = UxDialog.Button("Отмена", null);
            cancel.DialogResult = DialogResult.Cancel;
            actions.Controls.AddRange(new Control[] { save, defaults, cancel });
            layout.Controls.Add(actions);
            Controls.Add(layout);
            CancelButton = cancel;
        }
    }
}
