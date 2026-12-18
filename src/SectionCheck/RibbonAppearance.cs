using System;
using System.Windows;
using System.Windows.Media;
using Autodesk.Windows;

namespace SectionCheck
{
    internal static class RibbonAppearance
    {
        internal const int LargeIconSize = 56;
        static DateTime nextCheck = DateTime.MinValue;

        public static void Configure()
        {
            var ribbon = ComponentManager.Ribbon;
            if (ribbon == null)
                return;
            foreach (var tab in ribbon.Tabs)
            foreach (var panel in tab.Panels)
            foreach (var item in panel.Source.Items)
            {
                if (item.Id == null)
                    continue;
                if (item.Id.EndsWith("%SectionCheckClear", StringComparison.Ordinal))
                    item.IsVisible = false;
                if (!item.Id.EndsWith("%SectionCheck", StringComparison.Ordinal))
                    continue;
                item.ShowText = false;
                item.ShowImage = true;
                item.Size = RibbonItemSize.Large;
                item.Width = 72;
            }
        }

        // Revit can recreate the ribbon template after the first idle/layout pass.
        // Keep a throttled observer instead of marking the first image fixed forever.
        public static void OnIdle(object sender, Autodesk.Revit.UI.Events.IdlingEventArgs args)
        {
            var now = DateTime.UtcNow;
            if (now < nextCheck)
                return;
            nextCheck = now.AddMilliseconds(500);
            Configure();
            Resize(ComponentManager.Ribbon, false);
        }

        static bool Resize(DependencyObject obj, bool inside)
        {
            if (obj == null)
                return false;
            var element = obj as FrameworkElement;
            if (element != null)
            {
                var item = element.DataContext as RibbonItem;
                if (item != null && item.Id != null)
                    inside = item.Id.EndsWith("%SectionCheck", StringComparison.Ordinal);
                var picture = element as System.Windows.Controls.Image;
                if (inside && element.Name == "mImage" && picture != null)
                {
                    var parent = VisualTreeHelper.GetParent(picture) as FrameworkElement;
                    bool clipped =
                        picture.IsVisible
                        && parent != null
                        && (
                            parent.ActualWidth < LargeIconSize - 0.5
                            || parent.ActualHeight < LargeIconSize - 0.5
                        );
                    if (
                        picture.Width != LargeIconSize
                        || picture.Height != LargeIconSize
                        || picture.Stretch != Stretch.Uniform
                        || picture.Margin != new Thickness(0)
                        || picture.ActualWidth > LargeIconSize + 0.5
                        || picture.ActualHeight > LargeIconSize + 0.5
                        || clipped
                    )
                        FitIcon(picture);
                    return true;
                }
            }
            bool found = false;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(obj); i++)
                found = Resize(VisualTreeHelper.GetChild(obj, i), inside) || found;
            return found;
        }

        // Expanding only mImage recreates the old clipped icon when its template cell
        // remains 32px high. Grow the containing cell, stopping at this button's root.
        static void FitIcon(System.Windows.Controls.Image picture)
        {
            picture.Width = LargeIconSize;
            picture.Height = LargeIconSize;
            picture.Stretch = Stretch.Uniform;
            picture.StretchDirection = System.Windows.Controls.StretchDirection.Both;
            picture.HorizontalAlignment = HorizontalAlignment.Center;
            picture.VerticalAlignment = VerticalAlignment.Center;
            picture.Margin = new Thickness(0);
            picture.ClipToBounds = false;
            picture.SnapsToDevicePixels = true;
            picture.UseLayoutRounding = true;
            object context = picture.DataContext;
            DependencyObject child = picture;
            for (int depth = 0; depth < 8; depth++)
            {
                var parent = VisualTreeHelper.GetParent(child) as FrameworkElement;
                if (
                    parent == null
                    || context == null
                    || !Object.ReferenceEquals(parent.DataContext, context)
                )
                    break;
                bool button = parent is System.Windows.Controls.Control;
                if (
                    !(parent is System.Windows.Controls.Panel)
                    && !(parent is System.Windows.Controls.Border)
                    && !(parent is System.Windows.Controls.ContentPresenter)
                    && !button
                )
                    break;
                double minimum = LargeIconSize + (button ? 8 : 0);
                parent.MinHeight = Math.Max(parent.MinHeight, minimum);
                parent.MinWidth = Math.Max(parent.MinWidth, minimum);
                if (parent.Height < minimum)
                    parent.Height = Double.NaN;
                if (parent.Width < minimum)
                    parent.Width = Double.NaN;
                if (parent.MaxHeight < minimum)
                    parent.MaxHeight = Double.PositiveInfinity;
                if (parent.MaxWidth < minimum)
                    parent.MaxWidth = Double.PositiveInfinity;
                var grid = parent as System.Windows.Controls.Grid;
                var member = child as UIElement;
                if (grid != null && member != null)
                {
                    int row = System.Windows.Controls.Grid.GetRow(member),
                        column = System.Windows.Controls.Grid.GetColumn(member);
                    if (
                        System.Windows.Controls.Grid.GetRowSpan(member) == 1
                        && row < grid.RowDefinitions.Count
                    )
                    {
                        var definition = grid.RowDefinitions[row];
                        definition.MinHeight = Math.Max(definition.MinHeight, LargeIconSize);
                        if (definition.Height.IsAbsolute && definition.Height.Value < LargeIconSize)
                            definition.Height = GridLength.Auto;
                    }
                    if (
                        System.Windows.Controls.Grid.GetColumnSpan(member) == 1
                        && column < grid.ColumnDefinitions.Count
                    )
                    {
                        var definition = grid.ColumnDefinitions[column];
                        definition.MinWidth = Math.Max(definition.MinWidth, LargeIconSize);
                        if (definition.Width.IsAbsolute && definition.Width.Value < LargeIconSize)
                            definition.Width = GridLength.Auto;
                    }
                }
                if (button)
                    break;
                child = parent;
            }
        }
    }
}
