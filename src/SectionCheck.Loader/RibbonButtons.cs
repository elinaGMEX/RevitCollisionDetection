using System;
using System.Linq;
using System.Windows.Media;
using Autodesk.Revit.UI;

namespace SectionCheck.Loader
{
    public static class RibbonButtons
    {
        public const string UpdatesPanelName = "Обновления плагина";

        public static PushButton AddUpdatesButton(RibbonPanel panel, string loaderPath)
        {
            var existing = panel
                .GetItems()
                .OfType<PushButton>()
                .FirstOrDefault(i => i.Name == "SectionCheckUpdates");
            if (existing != null)
                return existing;
            var button = (PushButton)
                panel.AddItem(
                    new PushButtonData(
                        "SectionCheckUpdates",
                        "Обновления",
                        loaderPath,
                        "SectionCheck.Loader.UpdatesCommand"
                    )
                );
            button.ToolTip = "Проверить обновления, установить или откатить версию плагина";
            button.LargeImage = UpdateIcon();
            button.Image = button.LargeImage;
            return button;
        }

        public static void Separate(UIApplication ui, string loaderPath)
        {
            var panel = ui.GetRibbonPanels().FirstOrDefault(p => p.Name == UpdatesPanelName)
                ?? ui.CreateRibbonPanel(UpdatesPanelName);
            AddUpdatesButton(panel, loaderPath).Visible = true;
            foreach (var other in ui.GetRibbonPanels().Where(p => p.Name != UpdatesPanelName))
            foreach (var item in other.GetItems().Where(i => i.Name == "SectionCheckUpdates"))
                item.Visible = false;
        }

        public static ImageSource UpdateIcon()
        {
            var group = new DrawingGroup();
            var ink = new SolidColorBrush(Color.FromRgb(35, 91, 152));
            ink.Freeze();
            group.Children.Add(
                new GeometryDrawing(
                    null,
                    new Pen(ink, 2.8),
                    new EllipseGeometry(new System.Windows.Point(16, 16), 10, 10)
                )
            );
            group.Children.Add(
                new GeometryDrawing(
                    ink,
                    null,
                    Geometry.Parse("M 26,5 L 29,15 L 19,12 Z M 6,27 L 3,17 L 13,20 Z")
                )
            );
            group.Children.Add(
                new GeometryDrawing(
                    Brushes.Transparent,
                    null,
                    new RectangleGeometry(new System.Windows.Rect(0, 0, 32, 32))
                )
            );
            var image = new DrawingImage(group);
            image.Freeze();
            return image;
        }
    }
}
