using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace SectionCheck
{
    // Host the production filter view without a Revit document or collision engine.
    internal partial class CheckForm : Form
    {
        readonly ToolTip hints = new ToolTip();
        readonly TextBox search = new FilterSearchBox();
        readonly ComboBox minimumDiameter = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
        };
        readonly ComboBox resultFilter = new ComboBox(),
            ownerFilter = new ComboBox();
        readonly TabControl specialistTabs = new TabControl();
        readonly Label rowCount = new Label { AutoSize = true };
        readonly List<Button> buttons = new List<Button>();
        bool refreshingFilters;
        int applied;

        void ApplyFilters()
        {
            if (!refreshingFilters)
                applied++;
        }

        static int checks;

        static void Check(bool pass, string message)
        {
            checks++;
            if (!pass)
                throw new Exception(message);
        }

        static IEnumerable<Control> Descendants(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                yield return child;
                foreach (var nested in Descendants(child))
                    yield return nested;
            }
        }

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            foreach (float fontSize in new[] { 9f, 14f })
                using (var host = new CheckForm())
                {
                    host.AutoScaleMode = AutoScaleMode.Dpi;
                    host.Font = new Font("Segoe UI", fontSize);
                    host.resultFilter.Items.AddRange(new[] { "All", "Other" });
                    host.ownerFilter.Items.AddRange(new[] { "All", "Other" });
                    var view = host.CreateFilters();
                    view.Dock = DockStyle.Top;
                    host.Controls.Add(view);
                    host.Show();
                    foreach (int width in new[] { 1280, 680, 960 })
                    {
                        host.ClientSize = new Size(width, 500);
                        Application.DoEvents();
                        host.PerformLayout();
                        Application.DoEvents();
                        var controls = Descendants(view)
                            .Where(c =>
                                c.Visible
                                && (
                                    c is TextBox
                                    || c is ComboBox
                                    || c is Button
                                    || c == host.rowCount
                                )
                            )
                            .ToArray();
                        foreach (var control in controls)
                        {
                            var bounds = host.RectangleToClient(
                                control.RectangleToScreen(control.ClientRectangle)
                            );
                            Check(
                                bounds.Left >= 0
                                    && bounds.Right <= host.ClientSize.Width
                                    && bounds.Bottom <= view.Bottom,
                                "Control remains in filter block: " + control.Text + " at " + width
                            );
                        }
                        for (int i = 0; i < controls.Length; i++)
                        for (int j = i + 1; j < controls.Length; j++)
                            Check(
                                !controls[i]
                                    .RectangleToScreen(controls[i].ClientRectangle)
                                    .IntersectsWith(
                                        controls[j].RectangleToScreen(controls[j].ClientRectangle)
                                    ),
                                "Filter controls do not overlap"
                            );
                        Check(
                            host.search.Height == host.minimumDiameter.Height
                                && host.buttons[0].Height == host.search.Height,
                            "Equal input and reset heights"
                        );
                        if (width >= 960)
                            Check(
                                host.search.Parent.PointToScreen(host.search.Location).Y
                                    == host.buttons[0]
                                        .Parent.PointToScreen(host.buttons[0].Location)
                                        .Y,
                                "Reset aligns with search input"
                            );
                    }
                    var segments = Descendants(view)
                        .OfType<FilterActionButton>()
                        .Where(b => b.SegmentIndex >= 0)
                        .ToArray();
                    foreach (var button in segments)
                    {
                        int before = host.applied;
                        bool changed = host.specialistTabs.SelectedIndex != button.SegmentIndex;
                        button.PerformClick();
                        Check(
                            host.specialistTabs.SelectedIndex == button.SegmentIndex
                                && button.Selected,
                            "Section selection retained"
                        );
                        Check(segments.Count(b => b.Selected) == 1, "One selected section");
                        Check(
                            host.applied == before + (changed ? 1 : 0),
                            "Section applies only when changed"
                        );
                    }
                    host.specialistTabs.Enabled = false;
                    Check(segments.All(b => !b.Enabled), "Busy state disables sections");
                    host.specialistTabs.Enabled = true;
                    host.search.Text = "123";
                    host.minimumDiameter.SelectedIndex = 2;
                    host.resultFilter.SelectedIndex = 1;
                    host.ownerFilter.SelectedIndex = 1;
                    int previous = host.applied;
                    host.buttons[0].PerformClick();
                    Check(
                        host.search.Text == ""
                            && host.minimumDiameter.SelectedIndex == 0
                            && host.ownerFilter.SelectedIndex == 0
                            && host.resultFilter.SelectedIndex == 0,
                        "Reset clears filters"
                    );
                    Check(host.applied == previous + 1, "Reset applies once");
                    Check(host.search.Text == "", "Placeholder never becomes query text");
                    if (fontSize == 9 && args.Length > 0)
                    {
                        host.ClientSize = new Size(1100, view.Height);
                        Application.DoEvents();
                        using (var bitmap = new Bitmap(view.Width, view.Height))
                        {
                            view.DrawToBitmap(bitmap, view.ClientRectangle);
                            bitmap.Save(args[0]);
                        }
                    }
                    host.Close();
                    host.hints.Dispose();
                }
            Console.WriteLine("Filter layout checks passed: " + checks);
        }
    }
}
