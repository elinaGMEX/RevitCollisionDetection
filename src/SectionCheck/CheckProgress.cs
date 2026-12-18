using System;
using System.Threading;
using System.Windows.Forms;

namespace SectionCheck
{
    internal sealed class CheckProgress : IDisposable
    {
        readonly Thread thread;
        readonly ManualResetEvent ready = new ManualResetEvent(false);
        Form form;
        Label label;
        Exception failure;
        int cancelled;
        volatile string message = "Подготовка геометрии. Модель не изменяется.";
        public bool Cancelled
        {
            get { return Interlocked.CompareExchange(ref cancelled, 0, 0) != 0; }
        }
        public string Message
        {
            set { message = value; }
        }

        public CheckProgress(System.Drawing.Rectangle screen)
        {
            thread = new Thread(() =>
            {
                try
                {
                    using (
                        var window = new Form
                        {
                            Text = "Координация инженерных сетей",
                            Width = 420,
                            Height = 140,
                            StartPosition = FormStartPosition.Manual,
                            ControlBox = false,
                            FormBorderStyle = FormBorderStyle.FixedDialog,
                        }
                    )
                    {
                        form = window;
                        label = new Label
                        {
                            Text = message,
                            Dock = DockStyle.Fill,
                            Padding = new Padding(10),
                        };
                        var cancel = new Button
                        {
                            Text = "Отменить проверку",
                            Dock = DockStyle.Bottom,
                            Height = 32,
                        };
                        cancel.Click += (s, e) =>
                        {
                            Interlocked.Exchange(ref cancelled, 1);
                            cancel.Enabled = false;
                            label.Text =
                                "Отмена принята. Завершаем текущую геометрическую операцию…";
                        };
                        window.Controls.Add(label);
                        window.Controls.Add(cancel);
                        window.Controls.Add(
                            new ProgressBar
                            {
                                Style = ProgressBarStyle.Marquee,
                                Dock = DockStyle.Top,
                                Height = 8,
                            }
                        );
                        window.Location = new System.Drawing.Point(
                            screen.Left + (screen.Width - window.Width) / 2,
                            screen.Top + (screen.Height - window.Height) / 2
                        );
                        using (var timer = new System.Windows.Forms.Timer { Interval = 200 })
                        {
                            timer.Tick += (s, e) =>
                            {
                                if (!Cancelled)
                                    label.Text = message;
                            };
                            timer.Start();
                            window.Shown += (s, e) => ready.Set();
                            Application.Run(window);
                        }
                    }
                }
                catch (Exception ex)
                {
                    failure = ex;
                    ready.Set();
                }
            });
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ready.WaitOne();
            if (failure != null)
                throw new InvalidOperationException("Не удалось открыть окно прогресса.", failure);
        }

        public void Dispose()
        {
            if (form != null && !form.IsDisposed)
                try
                {
                    form.BeginInvoke(new Action(() => form.Close()));
                }
                catch (InvalidOperationException) { }
            thread.Join();
            ready.Dispose();
        }
    }
}
