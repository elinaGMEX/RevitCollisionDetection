using System;
using System.Windows.Forms;

namespace SectionCheck
{
    public static class ResultPaneLayout
    {
        public static void Apply(SplitContainer split, bool stacked)
        {
            if (split == null || split.IsDisposed)
                return;
            split.SuspendLayout();
            try
            {
                // WinForms validates old panel minima during DPI and orientation transitions.
                // Keep them zero; constrain the visible pane sizes against the current client area.
                split.Panel1MinSize = 0;
                split.Panel2MinSize = 0;
                int targetSpan = stacked ? split.ClientSize.Height : split.ClientSize.Width;
                if (
                    targetSpan <= split.SplitterWidth
                    || split.Panel1Collapsed
                    || split.Panel2Collapsed
                )
                    return;
                var orientation = stacked ? Orientation.Horizontal : Orientation.Vertical;
                if (split.Orientation != orientation)
                    split.Orientation = orientation;
                int span =
                    split.Orientation == Orientation.Horizontal
                        ? split.ClientSize.Height
                        : split.ClientSize.Width;
                int usable = span - split.SplitterWidth;
                if (usable <= 0)
                    return;
                int minimum = Math.Min(80, usable / 2),
                    maximum = Math.Max(minimum, usable - Math.Min(100, usable - minimum));
                int desired = Math.Max(
                    minimum,
                    Math.Min(maximum, (int)Math.Round(usable * (stacked ? .62 : .64)))
                );
                if (split.SplitterDistance != desired)
                    split.SplitterDistance = desired;
            }
            finally
            {
                split.ResumeLayout(false);
            }
        }
    }
}
