using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace SectionCheck
{
    internal sealed class AdditionalSelectionRows : FlowLayoutPanel
    {
        object[] choices = new object[0];
        bool editable;
        int boxWidth = 95;
        public event EventHandler Changed;

        public AdditionalSelectionRows()
        {
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            FlowDirection = FlowDirection.TopDown;
            WrapContents = false;
            Margin = new Padding(0);
            Padding = new Padding(0);
        }

        public IEnumerable<object> Values
        {
            get
            {
                return Controls
                    .Cast<Control>()
                    .SelectMany(r => r.Controls.OfType<ComboBox>())
                    .Select(b => editable ? (object)b.Text : b.SelectedItem)
                    .Where(v => v != null && !String.IsNullOrWhiteSpace(v.ToString()));
            }
        }

        public void Configure(object[] values, bool allowText, int width)
        {
            choices = values;
            editable = allowText;
            boxWidth = width;
        }

        public void SetValues(IEnumerable<object> values)
        {
            foreach (Control row in Controls.Cast<Control>().ToArray())
                row.Dispose();
            Controls.Clear();
            foreach (var value in values)
                AddRow(value);
        }

        public void AddRow(object value)
        {
            var row = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false,
                Margin = new Padding(0, 3, 0, 0),
                Padding = new Padding(0),
            };
            var box = new ComboBox
            {
                Width = boxWidth,
                DropDownStyle = editable ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList,
                MaxDropDownItems = 20,
                Margin = new Padding(0),
                AccessibleName = editable ? "Дополнительная секция" : "Дополнительный этаж",
            };
            box.Items.AddRange(choices);
            if (editable)
                box.Text = value == null ? "" : value.ToString();
            else
                box.SelectedItem = value;
            var remove = new Button
            {
                Text = "×",
                Width = 30,
                Height = box.PreferredHeight,
                Margin = new Padding(5, 0, 0, 0),
                AccessibleName = editable ? "Убрать секцию" : "Убрать этаж",
            };
            remove.Click += (s, e) =>
            {
                Controls.Remove(row);
                row.Dispose();
                Notify();
            };
            box.TextChanged += (s, e) => Notify();
            box.SelectedIndexChanged += (s, e) => Notify();
            box.SizeChanged += (s, e) => remove.Height = box.Height;
            row.Controls.Add(box);
            row.Controls.Add(remove);
            Controls.Add(row);
            box.Focus();
            Notify();
        }

        void Notify()
        {
            var changed = Changed;
            if (changed != null)
                changed(this, EventArgs.Empty);
        }
    }
}
