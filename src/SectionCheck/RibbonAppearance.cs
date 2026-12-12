using System;
using System.Windows;
using System.Windows.Media;
using Autodesk.Windows;
namespace SectionCheck {
internal static class RibbonAppearance {
 static bool applied;
 public static void Configure(){var ribbon=ComponentManager.Ribbon;if(ribbon==null)return;foreach(var tab in ribbon.Tabs)foreach(var panel in tab.Panels)foreach(var item in panel.Source.Items){if(item.Id==null)continue;if(item.Id.EndsWith("%SectionCheckClear",StringComparison.Ordinal))item.IsVisible=false;if(!item.Id.EndsWith("%SectionCheck",StringComparison.Ordinal))continue;item.ShowText=false;item.ShowImage=true;item.Size=RibbonItemSize.Large;item.Width=64;}}
 public static void OnIdle(object sender,Autodesk.Revit.UI.Events.IdlingEventArgs args){if(applied)return;Configure();applied=Resize(ComponentManager.Ribbon,false);}
 static bool Resize(DependencyObject obj,bool inside){if(obj==null)return false;var element=obj as FrameworkElement;if(element!=null){var item=element.DataContext as RibbonItem;if(item!=null&&item.Id!=null)inside=item.Id.EndsWith("%SectionCheck",StringComparison.Ordinal);if(inside&&element.Name=="mImage"){element.Width=56;element.Height=56;return true;}}bool found=false;for(int i=0;i<VisualTreeHelper.GetChildrenCount(obj);i++)found=Resize(VisualTreeHelper.GetChild(obj,i),inside)||found;return found;}
}
}
