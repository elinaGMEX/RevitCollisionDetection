using System;
using System.IO;
using System.Reflection;
using Autodesk.Revit.UI;
using Autodesk.Revit.Attributes;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace SectionCheck {
public class App : IExternalApplication {
 public Result OnStartup(UIControlledApplication application) {
  var panel=application.CreateRibbonPanel("Проверка пересечений в секции");
  var data=new PushButtonData("SectionCheck","\u200B",Assembly.GetExecutingAssembly().Location,typeof(Command).FullName);
  var button=panel.AddItem(data) as PushButton;
  button.ToolTip="Проверка пересечений в секции";
  button.LongDescription="Проверка водопровода, канализации, отопления, кабельных лотков и воздуховодов на выбранном этаже или всех этажах секции. По умолчанию — подвал.";
  button.LargeImage=Icon(56);button.Image=Icon(16);
  RibbonAppearance.Configure();application.Idling+=RibbonAppearance.OnIdle;
  return Result.Succeeded;
 }
 public Result OnShutdown(UIControlledApplication application){application.Idling-=RibbonAppearance.OnIdle;EscapeReset.Stop();CheckController.CloseAll();return Result.Succeeded;}
 static ImageSource Icon(int size) {
  using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("SectionCheck.ButtonIcon.png")){
   var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.DecodePixelWidth=size;image.StreamSource=stream;image.EndInit();image.Freeze();return image;
  }
 }
}
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public class Command : IExternalCommand {
 public Result Execute(ExternalCommandData commandData,ref string message,Autodesk.Revit.DB.ElementSet elements) {
  if(commandData.Application.ActiveUIDocument==null){TaskDialog.Show("Проверка пересечений в секции","Откройте проект Revit.");return Result.Cancelled;}
  try{
   CheckController.Open(commandData.Application,null);
   return Result.Succeeded;
  }
  catch(Exception ex){message=ex.ToString();return Result.Failed;}
 }
}
[Transaction(TransactionMode.Manual)]
public class ClearVisualizationCommand : IExternalCommand {
 public Result Execute(ExternalCommandData commandData,ref string message,Autodesk.Revit.DB.ElementSet elements) {
  if(commandData.Application.ActiveUIDocument==null)return Result.Cancelled;
  try{Visualization.Clear(commandData.Application.ActiveUIDocument.Document);return Result.Succeeded;}catch(Exception ex){message=ex.Message;return Result.Failed;}
 }
}
}
