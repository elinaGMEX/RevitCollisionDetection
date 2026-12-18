using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

class RibbonIconTests
{
    static int checks;

    static void Check(bool value, string name)
    {
        checks++;
        if (!value)
            throw new Exception(name);
    }

    [STAThread]
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            var file = Path.Combine(args[1], new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(file) ? Assembly.LoadFrom(file) : null;
        };
        var product = Assembly.LoadFrom(args[0]);
        var fit = product
            .GetType("SectionCheck.RibbonAppearance")
            .GetMethod("FitIcon", BindingFlags.Static | BindingFlags.NonPublic);
        var context = new object();
        var picture = new Image
        {
            Width = 32,
            Height = 32,
            Source = BitmapFrame.Create(new Uri(Path.GetFullPath(args[2]))),
        };
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        grid.Children.Add(picture);
        var border = new Border
        {
            Child = grid,
            Height = 32,
            MaxHeight = 32,
            ClipToBounds = true,
        };
        var button = new Button
        {
            Width = 72,
            Height = 64,
            Content = border,
            DataContext = context,
        };
        button.ApplyTemplate();
        button.Measure(new Size(72, 64));
        button.Arrange(new Rect(0, 0, 72, 64));
        button.UpdateLayout();
        fit.Invoke(null, new object[] { picture });
        button.Measure(new Size(72, 64));
        button.Arrange(new Rect(0, 0, 72, 64));
        button.UpdateLayout();
        Check(picture.Width == 56 && picture.Height == 56, "Restore readable 56 DIP icon");
        Check(picture.Stretch == Stretch.Uniform, "Image keeps proportions");
        Check(grid.RowDefinitions[0].ActualHeight >= 56, "Old fixed 32 DIP template row grows");
        Check(
            grid.ColumnDefinitions[0].ActualWidth >= 56,
            "Old fixed 32 DIP template column grows"
        );
        Check(border.ActualHeight >= 56, "Containing border no longer clips to 32 DIP");
        var bounds = picture
            .TransformToAncestor(button)
            .TransformBounds(new Rect(new Point(0, 0), picture.RenderSize));
        Check(
            bounds.Left >= 0
                && bounds.Top >= 0
                && bounds.Right <= button.ActualWidth + 0.001
                && bounds.Bottom <= button.ActualHeight + 0.001,
            "Full icon fits inside button hit area"
        );
        Directory.CreateDirectory(args[3]);
        foreach (double dpi in new[] { 96d, 144d, 192d })
        {
            var image = new RenderTargetBitmap(
                (int)Math.Ceiling(button.ActualWidth * dpi / 96),
                (int)Math.Ceiling(button.ActualHeight * dpi / 96),
                dpi,
                dpi,
                PixelFormats.Pbgra32
            );
            image.Render(button);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var stream = File.Create(Path.Combine(args[3], "icon-" + dpi + "dpi.png")))
                encoder.Save(stream);
            Check(
                image.PixelWidth >= 72 * dpi / 96 && image.PixelHeight >= 64 * dpi / 96,
                "Layout renders full button at " + dpi + " DPI"
            );
        }
        Console.WriteLine(
            "Ribbon icon layout checks passed: "
                + checks
                + ". Physical Revit ribbon still needs visual acceptance."
        );
    }
}
