using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using SectionCheck.Updates;

class UpdateWindowTests
{
    static void Shot(Form form, string path)
    {
        Application.DoEvents();
        using (var image = new System.Drawing.Bitmap(form.Width, form.Height))
        {
            form.DrawToBitmap(image, new System.Drawing.Rectangle(0, 0, form.Width, form.Height));
            image.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        }
    }

    static System.Collections.Generic.IEnumerable<Control> Descendants(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var item in Descendants(child))
                yield return item;
        }
    }

    [STAThread]
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            string file = Path.Combine(args[0], new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(file) ? Assembly.LoadFrom(file) : null;
        };
        Run(args);
    }

    [System.Runtime.CompilerServices.MethodImpl(
        System.Runtime.CompilerServices.MethodImplOptions.NoInlining
    )]
    static void Run(string[] args)
    {
        Application.EnableVisualStyles();
        Directory.CreateDirectory(args[2]);
        var store = new UpdateStore(Path.Combine(args[2], "ui-profile"));
        store.Stage(Path.Combine(args[1], "v1"));
        store.Stage(Path.Combine(args[1], "v2"));
        var state = store.Read();
        state.Current = "v1";
        state.Previous = "v2";
        state.Channel = "DEV";
        state.AutoDev = false;
        state.Feed = args[1];
        store.Save(state);
        var manager = new UpdateManager(store);
        manager.Start();
        var app = new SectionCheck.Loader.App { Manager = manager, Root = store.Root };
        var loader = typeof(SectionCheck.Loader.App).Assembly;
        using (
            var form = (Form)
                Activator.CreateInstance(
                    loader.GetType("SectionCheck.Loader.UpdateWindow"),
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                    null,
                    new object[] { app },
                    null
                )
        )
        {
            form.Show();
            Application.DoEvents();
            foreach (string name in new[] { "Проверить обновления", "Обновить", "Откатить версию" })
                if (!Descendants(form).OfType<Button>().Any(b => b.Text == name && b.Visible))
                    throw new Exception("Missing update action: " + name);
            Shot(form, Path.Combine(args[2], "updates-window-lab.png"));
        }
        var assistant = Assembly.LoadFrom(args[3]);
        var helperStore = Activator.CreateInstance(
            assistant.GetType("SectionCheck.Updates.UpdateStore"),
            new object[] { store.Root }
        );
        using (
            var form = (Form)
                Activator.CreateInstance(
                    assistant.GetType("SectionCheck.Updater.AssistantWindow"),
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                    null,
                    new object[]
                    {
                        helperStore,
                        "v1",
                        Process.GetCurrentProcess().Id,
                        Path.Combine(args[0], "Revit.exe"),
                        false,
                        null,
                    },
                    null
                )
        )
        {
            form.Show();
            Application.DoEvents();
            if (Descendants(form).OfType<CheckBox>().Single().Checked)
                throw new Exception("Restart cannot be preselected by default");
            if (!Descendants(form).OfType<Button>().Any(b => b.Text == "Отменить ожидание"))
                throw new Exception("Waiting must be cancellable");
            Shot(form, Path.Combine(args[2], "restart-helper-lab.png"));
            form.Close();
        }
        Console.WriteLine(
            "Update UI checks passed: 5. Standalone forms; Revit native acceptance is separate."
        );
    }
}
