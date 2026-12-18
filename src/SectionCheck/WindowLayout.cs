using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SectionCheck
{
    public static class WindowGeometry
    {
        public static float Scale(float dpi)
        {
            return Single.IsNaN(dpi) || Single.IsInfinity(dpi) || dpi < 48
                ? 1F
                : Math.Min(8F, dpi / 96F);
        }

        public static Rectangle Fit(
            Size logical,
            Rectangle area,
            float scale,
            Point location,
            bool center
        )
        {
            int gap = Math.Min(16, (Math.Min(area.Width, area.Height) - 1) / 4);
            gap = Math.Max(0, gap);
            int width = Math.Min(
                    Math.Max(1, (int)Math.Round(logical.Width * scale)),
                    Math.Max(1, area.Width - 2 * gap)
                ),
                height = Math.Min(
                    Math.Max(1, (int)Math.Round(logical.Height * scale)),
                    Math.Max(1, area.Height - 2 * gap)
                );
            int x = center ? area.Left + (area.Width - width) / 2 : location.X,
                y = center ? area.Top + (area.Height - height) / 2 : location.Y;
            return new Rectangle(
                Math.Max(area.Left + gap, Math.Min(x, area.Right - gap - width)),
                Math.Max(area.Top + gap, Math.Min(y, area.Bottom - gap - height)),
                width,
                height
            );
        }

        public static Size Logical(Size pixels, float scale)
        {
            return new Size(
                Math.Max(1, (int)Math.Round(pixels.Width / scale)),
                Math.Max(1, (int)Math.Round(pixels.Height / scale))
            );
        }
    }

    internal sealed class WindowLayoutData
    {
        public Dictionary<string, WindowLayoutEntry> Windows =
            new Dictionary<string, WindowLayoutEntry>();
    }

    internal sealed class WindowLayoutEntry
    {
        public int Width,
            Height;
    }

    internal static class WindowLayout
    {
        static IntPtr ownerHandle;
        static string statePath;
        static readonly Dictionary<Form, Placement> windows = new Dictionary<Form, Placement>();

        public static void Configure(IntPtr owner, string path)
        {
            ownerHandle = owner;
            statePath = path;
        }

        public static void Attach(Form form, Size preferred, Size minimum)
        {
            if (windows.ContainsKey(form))
                return;
            var placement = new Placement(form, preferred, minimum, statePath);
            windows.Add(form, placement);
        }

        public static void Restore(Form form)
        {
            Placement value;
            if (windows.TryGetValue(form, out value))
                value.Schedule(true);
        }

        sealed class Placement
        {
            readonly Form form;
            readonly Size minimum;
            readonly string path,
                key;
            Size preferred,
                dragStart;
            string profile,
                dragProfile;
            bool pending,
                adjusting,
                dragging,
                clamped,
                disposed,
                useOwner;

            public Placement(Form value, Size defaultSize, Size min, string file)
            {
                form = value;
                minimum = min;
                path = file;
                key = form.GetType().Name == "Form" ? form.Text : form.GetType().Name;
                preferred = defaultSize;
                try
                {
                    if (!String.IsNullOrEmpty(path) && File.Exists(path))
                    {
                        var data = Json.Read<WindowLayoutData>(File.ReadAllText(path));
                        WindowLayoutEntry entry;
                        if (
                            data.Windows != null
                            && data.Windows.TryGetValue(key, out entry)
                            && entry != null
                            && entry.Width >= Math.Max(300, min.Width)
                            && entry.Height >= Math.Max(200, min.Height)
                            && entry.Width <= 4096
                            && entry.Height <= 4096
                        )
                            preferred = new Size(entry.Width, entry.Height);
                    }
                }
                catch (Exception fallbackError)
                {
                    DiagnosticLog.Record("WindowLayout fallback", fallbackError);
                }
                form.Shown += (s, e) => Schedule(true);
                form.DpiChanged += (s, e) => Schedule(false);
                form.LocationChanged += (s, e) =>
                {
                    if (form.Visible && !adjusting && Profile(Screen.FromControl(form)) != profile)
                        Schedule(false);
                };
                form.SizeChanged += (s, e) =>
                {
                    if (
                        form.Visible
                        && !adjusting
                        && form.WindowState == FormWindowState.Normal
                        && !Screen.FromControl(form).WorkingArea.Contains(form.Bounds)
                    )
                        Schedule(false);
                };
                form.ResizeBegin += (s, e) =>
                {
                    dragging = true;
                    clamped = false;
                    dragStart = form.Size;
                    dragProfile = Profile(Screen.FromControl(form));
                };
                form.ResizeEnd += (s, e) =>
                {
                    if (
                        !adjusting
                        && !clamped
                        && dragProfile == Profile(Screen.FromControl(form))
                        && form.Size != dragStart
                        && form.WindowState == FormWindowState.Normal
                    )
                    {
                        preferred = WindowGeometry.Logical(form.Size, Factor());
                        Save();
                    }
                    dragging = false;
                    Schedule(false);
                };
                SystemEvents.DisplaySettingsChanged += DisplayChanged;
                form.Disposed += (s, e) =>
                {
                    disposed = true;
                    SystemEvents.DisplaySettingsChanged -= DisplayChanged;
                    windows.Remove(form);
                };
            }

            float Factor()
            {
                return WindowGeometry.Scale(
                    form.AutoScaleMode == AutoScaleMode.Dpi
                        ? form.CurrentAutoScaleDimensions.Width
                        : form.DeviceDpi
                );
            }

            string Profile(Screen screen)
            {
                return screen.DeviceName
                    + "|"
                    + screen.WorkingArea
                    + "|"
                    + Factor().ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            void DisplayChanged(object sender, EventArgs args)
            {
                Schedule(false);
            }

            public void Schedule(bool followOwner)
            {
                useOwner |= followOwner;
                if (disposed || pending || !form.IsHandleCreated)
                    return;
                pending = true;
                try
                {
                    form.BeginInvoke(
                        new Action(() =>
                        {
                            pending = false;
                            if (!disposed && !form.IsDisposed)
                            {
                                bool owner = useOwner;
                                useOwner = false;
                                Apply(owner);
                            }
                        })
                    );
                }
                catch (InvalidOperationException)
                {
                    pending = false;
                }
            }

            void Apply(bool followOwner)
            {
                if (adjusting || form.WindowState != FormWindowState.Normal)
                    return;
                var screen = followOwner
                    ? (
                        form.Owner != null ? Screen.FromControl(form.Owner)
                        : ownerHandle != IntPtr.Zero ? Screen.FromHandle(ownerHandle)
                        : Screen.FromControl(form)
                    )
                    : Screen.FromControl(form);
                var area = screen.WorkingArea;
                float scale = Factor();
                var bounds = WindowGeometry.Fit(
                    preferred,
                    area,
                    scale,
                    form.Location,
                    followOwner || !area.IntersectsWith(form.Bounds)
                );
                adjusting = true;
                try
                {
                    form.MinimumSize = new Size(
                        Math.Min((int)Math.Round(minimum.Width * scale), bounds.Width),
                        Math.Min((int)Math.Round(minimum.Height * scale), bounds.Height)
                    );
                    if (form.Bounds != bounds)
                    {
                        if (dragging)
                            clamped = true;
                        form.Bounds = bounds;
                    }
                    profile = Profile(screen);
                }
                finally
                {
                    adjusting = false;
                }
            }

            void Save()
            {
                if (String.IsNullOrEmpty(path))
                    return;
                try
                {
                    string fingerprint = StateStore.Fingerprint(path);
                    var data = File.Exists(path)
                        ? Json.Read<WindowLayoutData>(File.ReadAllText(path))
                        : new WindowLayoutData();
                    if (data.Windows == null)
                        data.Windows = new Dictionary<string, WindowLayoutEntry>();
                    data.Windows[key] = new WindowLayoutEntry
                    {
                        Width = preferred.Width,
                        Height = preferred.Height,
                    };
                    StateStore.Write(path, Json.Write(data), fingerprint, true);
                }
                catch (Exception fallbackError)
                {
                    DiagnosticLog.Record("WindowLayout fallback", fallbackError);
                }
            }
        }
    }
}
