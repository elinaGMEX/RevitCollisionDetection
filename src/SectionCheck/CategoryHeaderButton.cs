using System;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Windows.Forms.VisualStyles;

namespace SectionCheck
{
    // Keep native button interaction and accessible Text; emphasize only the count.
    internal sealed class CategoryHeaderButton : Button
    {
        static readonly Regex countPattern = new Regex(
            @"(?<=· коллизий )\d+",
            RegexOptions.CultureInvariant
        );

        public CategoryHeaderButton()
        {
            DoubleBuffered = true;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            bool hot = ClientRectangle.Contains(PointToClient(Cursor.Position));
            var state =
                !Enabled ? PushButtonState.Disabled
                : Capture && (MouseButtons & MouseButtons.Left) != 0 ? PushButtonState.Pressed
                : hot ? PushButtonState.Hot
                : Focused ? PushButtonState.Default
                : PushButtonState.Normal;
            ButtonRenderer.DrawButton(e.Graphics, ClientRectangle, state);
            var bounds = Rectangle.Inflate(ClientRectangle, -10, -4);
            var flags =
                TextFormatFlags.NoPadding
                | TextFormatFlags.NoPrefix
                | TextFormatFlags.SingleLine
                | TextFormatFlags.VerticalCenter;
            var color = Enabled ? ForeColor : SystemColors.GrayText;
            var match = countPattern.Match(Text ?? "");
            if (!match.Success)
                TextRenderer.DrawText(
                    e.Graphics,
                    Text,
                    Font,
                    bounds,
                    color,
                    flags | TextFormatFlags.EndEllipsis
                );
            else
                using (var bold = new Font(Font, Font.Style | FontStyle.Bold))
                {
                    string before = Text.Substring(0, match.Index),
                        after = Text.Substring(match.Index + match.Length);
                    int countWidth = TextRenderer
                        .MeasureText(e.Graphics, match.Value, bold, Size.Empty, flags)
                        .Width;
                    int prefixWidth = Math.Min(
                        TextRenderer.MeasureText(e.Graphics, before, Font, Size.Empty, flags).Width,
                        Math.Max(0, bounds.Width - countWidth)
                    );
                    var prefix = new Rectangle(bounds.Left, bounds.Top, prefixWidth, bounds.Height);
                    TextRenderer.DrawText(
                        e.Graphics,
                        before,
                        Font,
                        prefix,
                        color,
                        flags | TextFormatFlags.EndEllipsis
                    );
                    var number = new Rectangle(
                        prefix.Right,
                        bounds.Top,
                        Math.Min(countWidth, Math.Max(0, bounds.Right - prefix.Right)),
                        bounds.Height
                    );
                    TextRenderer.DrawText(e.Graphics, match.Value, bold, number, color, flags);
                    var suffix = new Rectangle(
                        number.Right,
                        bounds.Top,
                        Math.Max(0, bounds.Right - number.Right),
                        bounds.Height
                    );
                    if (suffix.Width > 0)
                        TextRenderer.DrawText(
                            e.Graphics,
                            after,
                            Font,
                            suffix,
                            color,
                            flags | TextFormatFlags.EndEllipsis
                        );
                }
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(
                    e.Graphics,
                    Rectangle.Inflate(ClientRectangle, -4, -4)
                );
        }
    }
}
