using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
namespace SectionCheck {
public class CoverageIssue {public string Code,Description,Action,Details;}
internal static class Coverage {
 public static void Add(CheckReport report,string code,string description,string action,string details) {
  if(report.CoverageIssues.Any(i=>i.Code==code&&i.Details==details))return;
  report.CoverageIssues.Add(new CoverageIssue{Code=code,Description=description,Action=action,Details=details});report.Limitations.Add(description);
 }
 public static void CheckGroups(List<Context> contexts,List<Node> scoped,Settings settings,CheckReport report) {
  foreach(string group in settings.RequiredGroups) {
   if(scoped.Any(n=>n.Info.HasBody&&n.Info.Group==group)||ExistsInSources(contexts,group))continue;
   string action=group==Groups.Heating?"Подключите или загрузите модель отопления, которая должна входить в проверку.":"Проверьте состав и загрузку исходных моделей этого раздела.";
   Add(report,"group_missing_"+group,"В доступных источниках нет данных раздела «"+group+"».",action,"Во всём доступном наборе моделей не найдены реальные элементы этой группы; отсутствие элементов только в выбранной секции само по себе не считается ошибкой.");
  }
 }
 static bool ExistsInSources(List<Context> contexts,string group) {
  foreach(var c in contexts) {
   if(group==Groups.Trays&&new FilteredElementCollector(c.Doc).OfCategory(BuiltInCategory.OST_CableTray).WhereElementIsNotElementType().Any())return true;
   if(group==Groups.Ducts&&new FilteredElementCollector(c.Doc).OfCategory(BuiltInCategory.OST_DuctCurves).WhereElementIsNotElementType().Any())return true;
   if(group!=Groups.Water&&group!=Groups.Sewer&&group!=Groups.Heating)continue;
   var cache=new Dictionary<int,string>();
   foreach(var e in new FilteredElementCollector(c.Doc).WherePasses(new ElementMulticategoryFilter(new List<BuiltInCategory>{BuiltInCategory.OST_PipeCurves,BuiltInCategory.OST_FlexPipeCurves})).WhereElementIsNotElementType()) {
    var p=e.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM);if(p==null||p.StorageType!=StorageType.ElementId)continue;
    int id=p.AsElementId().IntegerValue;string g;
    if(!cache.TryGetValue(id,out g)){var type=c.Doc.GetElement(p.AsElementId()) as Autodesk.Revit.DB.Plumbing.PipingSystemType;g=type==null?Groups.Unknown:Groups.Piping(type.SystemClassification.ToString());cache[id]=g;}
    if(g==group)return true;
   }
  }
  return false;
 }
}
}
