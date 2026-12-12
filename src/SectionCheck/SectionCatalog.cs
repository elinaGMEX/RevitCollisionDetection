using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
namespace SectionCheck {
internal static class SectionCatalog {
 internal static readonly Regex NamedSection=new Regex(@"(?:секция|секции|section|секц\.)\s*№?\s*([0-9]+[а-яa-z]?(?:[-.][0-9]+)?)",RegexOptions.IgnoreCase);
 public static string[] Collect(Document host,Settings settings){
  var values=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  foreach(var scope in settings.Scopes.Where(s=>s.Model==Identity.Model(host)))Add(values,scope.Section);
  var contexts=Links.Collect(host,new CheckReport(),settings);
  foreach(var doc in contexts.Select(c=>c.Doc).Distinct()){
   var names=new HashSet<string>(settings.SectionParameters);var filters=new List<ElementFilter>();
   foreach(ParameterElement parameter in new FilteredElementCollector(doc).OfClass(typeof(ParameterElement)))if(names.Contains(parameter.Name))filters.Add(new ElementParameterFilter(ParameterFilterRuleFactory.CreateHasValueParameterRule(parameter.Id)));
   filters.Add(new ElementMulticategoryFilter(new[]{BuiltInCategory.OST_Rooms,BuiltInCategory.OST_MEPSpaces,BuiltInCategory.OST_VolumeOfInterest,BuiltInCategory.OST_Grids}));
   foreach(var element in new FilteredElementCollector(doc).WhereElementIsNotElementType().WherePasses(new LogicalOrFilter(filters))){
    foreach(var name in settings.SectionParameters){var p=element.LookupParameter(name);if(p==null)continue;string value=p.StorageType==StorageType.String?p.AsString():p.StorageType==StorageType.Integer?p.AsInteger().ToString():null;Add(values,value);}
    if(element.Category!=null&&element.Category.Id.IntegerValue==(int)BuiltInCategory.OST_VolumeOfInterest)foreach(Match match in NamedSection.Matches(element.Name))Add(values,match.Groups[1].Value);
    if(element is Grid){var match=Regex.Match(GridBounds.Clean(element.Name),@"^[СC](\d+)/",RegexOptions.IgnoreCase);if(match.Success)Add(values,match.Groups[1].Value);}
   }
  }
  return Sort(values);
 }
 internal static void Add(HashSet<string> values,string text){if(String.IsNullOrWhiteSpace(text))return;text=text.Trim();var match=NamedSection.Match(text);if(match.Success)text=match.Groups[1].Value;if(Regex.IsMatch(text,@"^[0-9]+[а-яa-z]?(?:[-.][0-9]+)?$",RegexOptions.IgnoreCase))values.Add(text);}
 internal static string[] Sort(IEnumerable<string> values){return values.OrderBy(v=>Regex.Replace(v,@"\d+",m=>m.Value.PadLeft(12,'0')),StringComparer.OrdinalIgnoreCase).ToArray();}
}
}
