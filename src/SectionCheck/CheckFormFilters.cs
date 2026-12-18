using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SectionCheck
{
    internal partial class CheckForm
    {
        Control CreateFilters()
        {
            var frame = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Font = Font,
                BackColor = Color.FromArgb(243, 244, 246),
                Padding = new Padding(12),
                Margin = new Padding(0, 8, 0, 8),
                AccessibleName = "Фильтры",
            };
            var top = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Fill,
                WrapContents = true,
                Margin = new Padding(0),
            };
            search.Font = Font;
            minimumDiameter.Font = Font;
            int height = minimumDiameter.PreferredHeight;
            search.AutoSize = false;
            search.Height = height;
            search.AccessibleName = "Поиск";
            search.Margin = new Padding(0);
            search.MinimumSize = new Size(180, height);
            minimumDiameter.Margin = new Padding(0);
            minimumDiameter.Width = 160;
            minimumDiameter.AccessibleName = "Диаметр труб";
            minimumDiameter.Items.Add("Все диаметры");
            foreach (int diameter in PipeDiameterFilter.Diameters)
                minimumDiameter.Items.Add("≥ Ду " + diameter);
            minimumDiameter.SelectedIndex = 0;
            hints.SetToolTip(
                search,
                "По ID, имени, системе или файлу. Несколько слов ищутся вместе во всех полях пары."
            );
            hints.SetToolTip(
                minimumDiameter,
                "Трубы и фитинги выбранного Ду и более. Учитывается наибольший диаметр соединителей; неизвестные диаметры остаются в списке."
            );
            top.Controls.Add(FilterField("Поиск", search));
            top.Controls.Add(FilterField("Диаметр труб", minimumDiameter));
            var reset = new FilterActionButton
            {
                Text = "↺ Сбросить",
                Size = new Size(120, height),
                Margin = new Padding(0),
                AccessibleName = "Сбросить фильтры",
            };
            reset.Click += (s, e) =>
            {
                refreshingFilters = true;
                try
                {
                    search.Clear();
                    resultFilter.SelectedIndex = 0;
                    ownerFilter.SelectedIndex = 0;
                    minimumDiameter.SelectedIndex = 0;
                }
                finally
                {
                    refreshingFilters = false;
                }
                ApplyFilters();
            };
            buttons.Add(reset);
            top.Controls.Add(FilterField(" ", reset));
            frame.Controls.Add(top, 0, 0);
            var bottom = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Fill,
                WrapContents = true,
                Margin = new Padding(0, 4, 0, 0),
            };
            var segments = new FlowLayoutPanel
            {
                AutoSize = true,
                WrapContents = false,
                Margin = new Padding(0),
                AccessibleName = "Раздел результатов",
            };
            // Retain the existing selection model; only its visible presentation changes.
            specialistTabs.Visible = false;
            specialistTabs.Dock = DockStyle.None;
            frame.Controls.Add(specialistTabs, 0, 2);
            foreach (string name in Specialists.Names)
            {
                specialistTabs.TabPages.Add(name);
                int index = specialistTabs.TabPages.Count - 1;
                var button = new FilterActionButton
                {
                    Text = name,
                    Size = new Size(56, height),
                    Margin = new Padding(0),
                    SegmentIndex = index,
                    SegmentCount = Specialists.Names.Length,
                    AccessibleName = "Раздел " + name,
                };
                button.Click += (s, e) => specialistTabs.SelectedIndex = index;
                segments.Controls.Add(button);
            }
            // Hidden native tabs need a handle for SelectedIndexChanged to fire reliably.
            var selectionHandle = specialistTabs.Handle;
            specialistTabs.SelectedIndex = 0;
            Action updateSegments = () =>
            {
                for (int i = 0; i < segments.Controls.Count; i++)
                {
                    var button = (FilterActionButton)segments.Controls[i];
                    button.Selected = i == specialistTabs.SelectedIndex;
                    button.AccessibleDescription = button.Selected
                        ? "Выбранный раздел"
                        : "Показать раздел";
                    button.Invalidate();
                }
            };
            specialistTabs.SelectedIndexChanged += (s, e) =>
            {
                updateSegments();
                ApplyFilters();
            };
            specialistTabs.EnabledChanged += (s, e) => segments.Enabled = specialistTabs.Enabled;
            updateSegments();
            bottom.Controls.Add(segments);
            rowCount.Text = "Найдено: 0 из 0";
            rowCount.Margin = new Padding(16, 4, 0, 4);
            bottom.Controls.Add(rowCount);
            frame.Controls.Add(bottom, 0, 1);
            // Fields wrap as complete units; the search grows on wide windows.
            top.SizeChanged += (s, e) =>
            {
                int width = Math.Max(180, Math.Min(480, top.ClientSize.Width - 320));
                if (search.Width != width)
                    search.Width = width;
            };
            return frame;
        }

        Control FilterField(string caption, Control input)
        {
            var field = new FlowLayoutPanel
            {
                Font = Font,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Margin = new Padding(0, 0, 16, 8),
            };
            field.Controls.Add(
                new Label
                {
                    Text = caption,
                    AutoSize = false,
                    Size = new Size(
                        Math.Max(input.Width, TextRenderer.MeasureText(caption, Font).Width),
                        Font.Height + 4
                    ),
                    Margin = new Padding(0, 0, 0, 5),
                }
            );
            field.Controls.Add(input);
            return field;
        }
    }

    internal sealed class FilterSearchBox : TextBox
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr window, int message, IntPtr parameter, string text);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SendMessage(Handle, 0x1501, IntPtr.Zero, "По ID или системе…");
        }
    }

    internal sealed class FilterActionButton : Button
    {
        public bool Selected;
        public int SegmentIndex = -1,
            SegmentCount;
        bool hot;

        public FilterActionButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            DoubleBuffered = true;
            UseVisualStyleBackColor = false;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            hot = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hot = false;
            Invalidate();
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new RectangleF(1, 1, Width - 3, Height - 3);
            using (var path = new GraphicsPath())
            {
                float d = 6;
                bool left = SegmentIndex <= 0,
                    right = SegmentIndex < 0 || SegmentIndex == SegmentCount - 1;
                if (left)
                    path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
                else
                    path.AddLine(bounds.Left, bounds.Top, bounds.Left, bounds.Top);
                if (right)
                {
                    path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
                    path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
                }
                else
                    path.AddLine(bounds.Right, bounds.Top, bounds.Right, bounds.Bottom);
                if (left)
                    path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
                else
                    path.AddLine(bounds.Left, bounds.Bottom, bounds.Left, bounds.Top);
                path.CloseFigure();
                Color fill =
                    !Enabled ? Color.FromArgb(239, 240, 242)
                    : Capture && hot ? Color.FromArgb(200, 216, 233)
                    : Selected ? Color.FromArgb(218, 230, 242)
                    : hot ? Color.FromArgb(228, 233, 239)
                    : Color.FromArgb(250, 250, 251);
                using (var brush = new SolidBrush(fill))
                    e.Graphics.FillPath(brush, path);
                using (
                    var pen = new Pen(
                        Focused && Enabled
                            ? Color.FromArgb(55, 110, 165)
                            : Color.FromArgb(181, 188, 197)
                    )
                )
                    e.Graphics.DrawPath(pen, path);
            }
            TextRenderer.DrawText(
                e.Graphics,
                Text,
                Font,
                ClientRectangle,
                Enabled ? Color.FromArgb(35, 45, 55) : SystemColors.GrayText,
                TextFormatFlags.HorizontalCenter
                    | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.SingleLine
            );
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(
                    e.Graphics,
                    Rectangle.Inflate(ClientRectangle, -4, -4)
                );
        }
    }
}
