using System;
using System.Collections;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using SectionCheck;

class WindowLayoutTests
{
    static Type layout;
    static int checks;

    static void Check(bool value, string name)
    {
        checks++;
        if (!value)
            throw new Exception(name);
    }

    static void Call(string name, params object[] args)
    {
        layout.GetMethod(name, BindingFlags.Public | BindingFlags.Static).Invoke(null, args);
    }

    static Form Open()
    {
        var f = new Form
        {
            Text = "Window restoration fixture",
            Size = new Size(1280, 900),
            MinimumSize = new Size(680, 430),
            AutoScaleDimensions = new SizeF(96, 96),
            AutoScaleMode = AutoScaleMode.Dpi,
            Font = new Font("Segoe UI", 9),
        };
        Call("Attach", f, new Size(1280, 900), new Size(680, 430));
        f.Show();
        Application.DoEvents();
        Application.DoEvents();
        return f;
    }

    static float Scale(Form f)
    {
        return WindowGeometry.Scale(f.CurrentAutoScaleDimensions.Width);
    }

    [STAThread]
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            string path = Path.Combine(args[0], new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
        Run(args);
    }

    static void Run(string[] args)
    {
        layout = typeof(WindowGeometry).Assembly.GetType("SectionCheck.WindowLayout");
        string folder = Path.Combine(args[1], Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "window-layout.json");
        Call("Configure", IntPtr.Zero, file);
        using (var f = Open())
        {
            Check(
                Screen.FromControl(f).WorkingArea.Contains(f.Bounds),
                "Initial bounds fit actual screen after automatic scaling"
            );
            typeof(Form)
                .GetMethod("OnResizeBegin", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(f, new object[] { EventArgs.Empty });
            float scale = Scale(f);
            f.Size = new Size((int)(900 * scale), (int)(600 * scale));
            typeof(Form)
                .GetMethod("OnResizeEnd", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(f, new object[] { EventArgs.Empty });
            Application.DoEvents();
            Check(File.Exists(file), "Manual logical preferred size is persisted");
            Check(
                WindowGeometry.Logical(f.Size, scale) == new Size(900, 600),
                "Manual preferred size is respected"
            );
        }
        string original = File.ReadAllText(file);
        using (var f = Open())
        {
            Check(
                WindowGeometry.Logical(f.Size, Scale(f)) == new Size(900, 600),
                "Reopened form restores logical preferred size"
            );
            f.Size = f.MinimumSize;
            Application.DoEvents();
        }
        Check(
            File.ReadAllText(file) == original,
            "Programmatic small-screen clamp does not overwrite preference"
        );
        using (var f = Open())
        {
            Check(
                WindowGeometry.Logical(f.Size, Scale(f)) == new Size(900, 600),
                "Reopening after constrained size restores full preferred dimensions"
            );
            Call("Restore", f);
            Application.DoEvents();
            Check(
                Screen.FromControl(f).WorkingArea.Contains(f.Bounds),
                "Restored form remains inside screen"
            );
        }
        var registry = (IDictionary)
            layout.GetField("windows", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        Check(registry.Count == 0, "Disposed forms release layout tracking");
        File.WriteAllText(file, "damaged");
        using (var f = Open())
            Check(
                Screen.FromControl(f).WorkingArea.Contains(f.Bounds),
                "Corrupt optional layout state does not prevent opening"
            );
        Console.WriteLine("Window lifecycle checks passed: " + checks);
    }
}
