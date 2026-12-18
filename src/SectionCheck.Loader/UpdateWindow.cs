using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using SectionCheck.Updates;

namespace SectionCheck.Loader
{
    internal sealed class UpdateWindow : Form
    {
        readonly App host;
        readonly Label current = new Label { AutoSize = true, Dock = DockStyle.Top };
        readonly Label status = new Label { AutoSize = true, Dock = DockStyle.Bottom };
        readonly TextBox history = new TextBox
        {
            ReadOnly = true,
            Multiline = true,
            Dock = DockStyle.Fill,
            ScrollBars = ScrollBars.Vertical,
            TabStop = false,
        };
        readonly ComboBox channel = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 100,
        };
        readonly CheckBox automatic = new CheckBox
        {
            Text = "Автоматически применять DEV в безопасном состоянии",
            AutoSize = true,
        };
        readonly TextBox feed = new TextBox { Width = 450 };
        readonly Button update = new Button { Text = "Обновить", AutoSize = true };
        UpdateManifest available;
        bool refreshing;
        public string Message;

        public UpdateWindow(App app)
        {
            host = app;
            Text = "Обновления — Координация инженерных сетей";
            Width = 850;
            Height = 600;
            MinimumSize = new System.Drawing.Size(650, 420);
            Font = new System.Drawing.Font("Segoe UI", 9);
            AutoScaleMode = AutoScaleMode.Dpi;
            var controls = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                WrapContents = true,
            };
            channel.Items.AddRange(new object[] { "RELEASE", "DEV" });
            controls.Controls.Add(new Label { Text = "Канал", AutoSize = true });
            controls.Controls.Add(channel);
            controls.Controls.Add(automatic);
            controls.Controls.Add(
                new Label { Text = "Локальная папка обновлений", AutoSize = true }
            );
            controls.Controls.Add(feed);
            var browse = new Button { Text = "Выбрать…", AutoSize = true };
            browse.Click += (s, e) =>
            {
                using (var dialog = new FolderBrowserDialog { SelectedPath = feed.Text })
                    if (dialog.ShowDialog(this) == DialogResult.OK)
                    {
                        feed.Text = dialog.SelectedPath;
                        Save();
                        RefreshStatus();
                    }
            };
            controls.Controls.Add(browse);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
            var check = new Button { Text = "Проверить обновления", AutoSize = true };
            var rollback = new Button { Text = "Откатить версию", AutoSize = true };
            actions.Controls.AddRange(new Control[] { check, update, rollback });
            check.Click += (s, e) =>
                Guard(() =>
                {
                    Save();
                    RefreshStatus();
                });
            channel.SelectedIndexChanged += (s, e) =>
            {
                if (!refreshing)
                    Guard(() =>
                    {
                        Save();
                        RefreshStatus();
                    });
            };
            automatic.CheckedChanged += (s, e) =>
            {
                if (!refreshing)
                    Guard(Save);
            };
            update.Click += (s, e) =>
                Guard(() =>
                {
                    if (available == null)
                        return;
                    Save();
                    if (
                        MessageBox.Show(
                            this,
                            "Применить "
                                + available.Version
                                + " ("
                                + available.Id
                                + ")? Окна координации закроются. Сохранённые отчёты и настройки останутся.",
                            "Обновление",
                            MessageBoxButtons.YesNo
                        ) != DialogResult.Yes
                    )
                        return;
                    host.Manager.Store.Stage(Path.Combine(feed.Text, available.Id));
                    bool restart = host.NeedsRestart(available);
                    if (restart)
                    {
                        host.StartAssistant(available.Id, false);
                        Message =
                            "Помощник ждёт штатного закрытия Revit. Сохраните или синхронизируйте модель самостоятельно.";
                    }
                    else
                    {
                        host.Request(available.Id, false);
                        Message = "Ожидание безопасного состояния Revit.";
                    }
                    RefreshStatus();
                });
            rollback.Click += (s, e) =>
                Guard(() =>
                {
                    if (
                        MessageBox.Show(
                            this,
                            "Откатить предыдущую версию и закрыть окна координации?",
                            "Откат",
                            MessageBoxButtons.YesNo
                        ) == DialogResult.Yes
                    )
                    {
                        var state = host.Manager.Store.Read();
                        if (String.IsNullOrEmpty(state.Previous))
                        {
                            string directory = Path.Combine(host.Root, "Backups");
                            string backup = Directory.Exists(directory)
                                ? Directory
                                    .GetDirectories(directory)
                                    .OrderByDescending(d => d, StringComparer.Ordinal)
                                    .FirstOrDefault(d =>
                                        File.Exists(Path.Combine(d, "SectionCheck.addin"))
                                        && File.ReadAllText(Path.Combine(d, "SectionCheck.addin"))
                                            .Contains("SectionCheck.App")
                                    )
                                : null;
                            if (backup == null)
                                throw new InvalidOperationException(
                                    "Предыдущей рабочей версии нет."
                                );
                            host.StartAssistant(Path.GetFileName(backup), false, true);
                            Message =
                                "Откат к версии до загрузчика ожидает штатного завершения Revit.";
                        }
                        else if (host.NeedsRestart(host.Manager.Store.Get(state.Previous)))
                        {
                            host.StartAssistant(state.Previous, false);
                            Message = "Помощник отката ждёт штатного завершения Revit.";
                        }
                        else
                        {
                            host.Request(null, true);
                            Message = "Откат ожидает безопасного состояния Revit.";
                        }
                    }
                });
            Controls.Add(history);
            Controls.Add(actions);
            Controls.Add(controls);
            Controls.Add(current);
            Controls.Add(status);
            FormClosing += (s, e) =>
            {
                if (e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    Hide();
                }
            };
            RefreshStatus();
        }

        void Guard(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Message = ex.Message;
                status.Text = Message;
            }
        }

        void Save()
        {
            var state = host.Manager.Store.Read();
            state.Channel = (string)channel.SelectedItem ?? "RELEASE";
            state.AutoDev = state.Channel == "DEV" && automatic.Checked;
            state.Feed = feed.Text.Trim();
            host.Manager.Store.Save(state);
        }

        public void RefreshStatus()
        {
            refreshing = true;
            try
            {
                var state = host.Manager.Store.Read();
                channel.SelectedItem = state.Channel;
                automatic.Checked = state.AutoDev;
                automatic.Enabled = state.Channel == "DEV";
                feed.Text = state.Feed ?? "";
                available = host
                    .Manager.Store.Available(state)
                    .FirstOrDefault(m => host.Manager.IsNewer(m));
                current.Text =
                    "Установлена: "
                    + host.Manager.Current.Manifest.Version
                    + " / "
                    + host.Manager.Current.Manifest.Id
                    + Environment.NewLine
                    + "Доступна: "
                    + (
                        available == null
                            ? "новых версий нет"
                            : available.Version + " / " + available.Id
                    )
                    + Environment.NewLine
                    + "Загружено за сеанс: "
                    + host.Manager.LoadedCount
                    + " / "
                    + UpdateManager.MaximumLoads;
                update.Enabled = available != null;
                history.Text =
                    "Текущая версия: "
                    + host.Manager.Current.Manifest.Changes
                    + Environment.NewLine
                    + Environment.NewLine
                    + (
                        available == null
                            ? ""
                            : "Доступная версия: "
                                + available.Changes
                                + Environment.NewLine
                                + Environment.NewLine
                    )
                    + "История применений:"
                    + Environment.NewLine
                    + String.Join(Environment.NewLine, state.History.AsEnumerable().Reverse());
                history.SelectionStart = 0;
                history.SelectionLength = 0;
                status.MaximumSize = new System.Drawing.Size(ClientSize.Width - 20, 0);
                status.Text = Message
                    ?? "RELEASE обновляется только по вашему действию. DEV-автоматика выключена по умолчанию.";
            }
            finally
            {
                refreshing = false;
            }
        }
    }
}
