using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Form = System.Windows.Forms.Form;
using View = Autodesk.Revit.DB.View;

namespace SectionCheck
{
    // Process-local drawing only. No Revit elements, view overrides, transactions or worksharing ownership.
    internal sealed class PlanOverlay : Form
    {
        readonly List<Tuple<XYZ, XYZ, bool>> segments = new List<Tuple<XYZ, XYZ, bool>>();
        readonly List<Tuple<PointF, PointF, bool>> pixels = new List<Tuple<PointF, PointF, bool>>();
        readonly Document document;
        readonly ElementId viewId;
        readonly UIApplication application;

        public PlanOverlay(UIApplication app, View view, List<Solid> first, List<Solid> second)
        {
            application = app;
            document = view.Document;
            viewId = view.Id;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = TransparencyKey = System.Drawing.Color.Magenta;
            DoubleBuffered = true;
            foreach (var tuple in new[] { Tuple.Create(first, true), Tuple.Create(second, false) })
            foreach (var solid in tuple.Item1)
            foreach (Edge edge in solid.Edges)
            {
                var points = edge.Tessellate();
                for (int i = 1; i < points.Count; i++)
                    segments.Add(Tuple.Create(points[i - 1], points[i], tuple.Item2));
            }
            app.Idling += OnIdle;
            RefreshProjection();
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x84)
            {
                message.Result = new IntPtr(-1);
                return;
            }
            base.WndProc(ref message);
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }
        protected override CreateParams CreateParams
        {
            get
            {
                var value = base.CreateParams;
                value.ExStyle |= 0x20 | 0x08000000 | 0x80;
                return value;
            }
        }

        sealed class RevitOwner : IWin32Window
        {
            public IntPtr Handle { get; private set; }

            public RevitOwner(IntPtr handle)
            {
                Handle = handle;
            }
        }

        public void Display()
        {
            Show(new RevitOwner(application.MainWindowHandle));
        }

        void OnIdle(object sender, Autodesk.Revit.UI.Events.IdlingEventArgs args)
        {
            try
            {
                RefreshProjection();
            }
            catch (Exception ex)
            {
                Hide();
                CheckController.DisplayError(document, "Подсветка скрыта: " + ex.Message);
            }
        }

        void RefreshProjection()
        {
            if (!document.IsValidObject)
            {
                Visualization.Clear(document);
                return;
            }
            if (
                application.ActiveUIDocument == null
                || !application.ActiveUIDocument.Document.Equals(document)
                || document.ActiveView.Id != viewId
            )
            {
                Hide();
                return;
            }
            var ui = application
                .ActiveUIDocument.GetOpenUIViews()
                .FirstOrDefault(v => v.ViewId == viewId);
            if (ui == null)
            {
                Hide();
                return;
            }
            var view = document.GetElement(viewId) as View;
            var rect = ui.GetWindowRectangle();
            var corners = ui.GetZoomCorners();
            double left = corners.Min(p => p.DotProduct(view.RightDirection)),
                right = corners.Max(p => p.DotProduct(view.RightDirection)),
                bottom = corners.Min(p => p.DotProduct(view.UpDirection)),
                top = corners.Max(p => p.DotProduct(view.UpDirection));
            if (right <= left || top <= bottom)
                return;
            Bounds = new System.Drawing.Rectangle(
                rect.Left,
                rect.Top,
                rect.Right - rect.Left,
                rect.Bottom - rect.Top
            );
            pixels.Clear();
            Func<XYZ, PointF> project = p => new PointF(
                (float)(
                    (p.DotProduct(view.RightDirection) - left) / (right - left) * ClientSize.Width
                ),
                (float)((top - p.DotProduct(view.UpDirection)) / (top - bottom) * ClientSize.Height)
            );
            foreach (var line in segments)
                pixels.Add(Tuple.Create(project(line.Item1), project(line.Item2), line.Item3));
            if (!Visible)
                Display();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            foreach (Form window in System.Windows.Forms.Application.OpenForms)
                if (
                    window != this
                    && window.Visible
                    && window.GetType().Assembly == GetType().Assembly
                )
                    e.Graphics.ExcludeClip(
                        new System.Drawing.Rectangle(
                            window.Left - Left,
                            window.Top - Top,
                            window.Width,
                            window.Height
                        )
                    );
            using (var red = new Pen(System.Drawing.Color.FromArgb(220, 40, 40), 2))
            using (var blue = new Pen(System.Drawing.Color.FromArgb(30, 100, 230), 2))
                foreach (var line in pixels)
                    e.Graphics.DrawLine(line.Item3 ? red : blue, line.Item1, line.Item2);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                application.Idling -= OnIdle;
            base.Dispose(disposing);
        }
    }
}
