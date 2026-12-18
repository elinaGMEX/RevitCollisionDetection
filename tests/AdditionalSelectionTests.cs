using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using SectionCheck;

class AdditionalSelectionTests
{
    static int checks;

    static void Test(bool value, string name)
    {
        checks++;
        if (!value)
            throw new Exception(name);
    }

    [STAThread]
    static void Main(string[] args)
    {
        using (
            var form = new Form
            {
                Text = "Выбор секций и этажей",
                Width = 650,
                Height = 330,
                Font = new Font("Segoe UI", 9),
                AutoScaleMode = AutoScaleMode.Dpi,
            }
        )
        {
            var layout = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12),
                WrapContents = false,
            };
            form.Controls.Add(layout);
            var sections = new AdditionalSelectionRows();
            sections.Configure(new object[] { "1", "2", "3" }, true, 95);
            layout.Controls.Add(sections);
            var floors = new AdditionalSelectionRows();
            floors.Configure(
                new object[] { "Подвал", "Этаж 1", "Этаж 2", "Этаж 3", "Этаж 4" },
                false,
                235
            );
            layout.Controls.Add(floors);
            form.Show();
            Application.DoEvents();
            int events = 0;
            sections.Changed += (s, e) => events++;
            floors.Changed += (s, e) => events++;
            sections.AddRow(null);
            Test(!sections.Values.Any(), "Empty extra row does not add a section");
            var box = sections.Controls[0].Controls.OfType<ComboBox>().Single();
            box.Text = "2";
            sections.AddRow("3");
            Test(
                sections.Values.Cast<string>().SequenceEqual(new[] { "2", "3" }),
                "Independent section selections"
            );
            sections.Controls[0].Controls.OfType<Button>().Single().PerformClick();
            Test(sections.Values.Cast<string>().Single() == "3", "Remove only chosen section");
            sections.SetValues(new object[] { "2", "11" });
            Test(
                sections.Values.Cast<string>().SequenceEqual(new[] { "2", "11" }),
                "Restored selections include custom sections"
            );
            floors.AddRow("Этаж 1");
            floors.AddRow("Этаж 4");
            Test(
                floors.Values.Cast<string>().SequenceEqual(new[] { "Этаж 1", "Этаж 4" }),
                "Nonadjacent floors remain selected independently"
            );
            Test(
                floors
                    .Controls.Cast<Control>()
                    .SelectMany(c => c.Controls.OfType<ComboBox>())
                    .All(b => b.DropDownStyle == ComboBoxStyle.DropDownList),
                "Floors restricted to project levels"
            );
            floors.Controls[0].Controls.OfType<Button>().Single().PerformClick();
            Test(floors.Values.Cast<string>().Single() == "Этаж 4", "Remove only chosen floor");
            floors.AddRow("Этаж 2");
            form.Show();
            Application.DoEvents();
            foreach (var panel in new[] { sections, floors })
            {
                var rows = panel.Controls.Cast<Control>().ToArray();
                Test(
                    rows.Length == 2 && rows[1].Top >= rows[0].Bottom,
                    "Additional choices stack vertically"
                );
                foreach (var row in rows)
                {
                    var cb = row.Controls.OfType<ComboBox>().Single();
                    var remove = row.Controls.OfType<Button>().Single();
                    Test(
                        remove.Left >= cb.Right && remove.Height == cb.Height,
                        "Cross aligned with dropdown"
                    );
                }
            }
            Test(events >= 9, "Selection changes notify the containing form");
            if (args.Length > 0 && !String.IsNullOrWhiteSpace(args[0]))
            {
                Directory.CreateDirectory(args[0]);
                using (var bitmap = new Bitmap(form.Width, form.Height))
                {
                    form.DrawToBitmap(bitmap, new Rectangle(0, 0, form.Width, form.Height));
                    bitmap.Save(Path.Combine(args[0], "section-floor-rows.png"));
                }
            }
            floors.SetValues(new object[0]);
            Test(
                !floors.Values.Any() && floors.Controls.Count == 0,
                "Clearing previous report removes stale floors"
            );
        }
        Console.WriteLine("Additional section/floor selection checks passed: " + checks);
    }
}
