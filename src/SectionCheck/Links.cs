using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
namespace SectionCheck {
internal static class Links {
 public static List<Context> Collect(Document host,CheckReport report,Settings settings) {
  var list=new List<Context>();
  Action<Context> visit=null;
  visit=c=>{
   list.Add(c);
   foreach(RevitLinkInstance link in new FilteredElementCollector(c.Doc).OfClass(typeof(RevitLinkInstance))) {
    string path=c.Path+"/"+link.UniqueId;var type=c.Doc.GetElement(link.GetTypeId()) as RevitLinkType;
    bool overlay=type!=null&&type.AttachmentType==AttachmentType.Overlay;
    bool required=LinkPolicy.RequiredForHost(c.Path!="host",overlay,settings.IncludeNestedOverlayModels);
    var d=link.GetLinkDocument();string file=null;try{file=ModelPathUtils.ConvertModelPathToUserVisiblePath(type.GetExternalFileReference().GetAbsolutePath());}catch{}
    var t=c.Transform.Multiply(link.GetTotalTransform());
    report.Links.Add(new LinkInfo{Model=d==null?null:Identity.Model(d),Path=path,Name=link.Name,FilePath=file,ReferenceType=overlay?"Overlay":"Attachment",RequiredForHost=required,Status=!required?"Вложенное наложение: не передаётся в основную модель":d==null?"Не загружена":"Загружена",Transform=new[]{t.BasisX.X,t.BasisX.Y,t.BasisX.Z,t.BasisY.X,t.BasisY.Y,t.BasisY.Z,t.BasisZ.X,t.BasisZ.Y,t.BasisZ.Z,t.Origin.X*304.8,t.Origin.Y*304.8,t.Origin.Z*304.8}});
    if(!required){report.CollectionNotes.Add("Вложенное наложение Overlay не входит в основную модель: "+link.Name);continue;}
    if(d==null) {Coverage.Add(report,"link_missing","Связь не загружена: "+(String.IsNullOrWhiteSpace(file)?link.Name:System.IO.Path.GetFileName(file)),"Загрузите эту модель через «Управление связями» в Revit. Если путь изменился, укажите правильный файл.",file+"; экземпляр "+path);continue;}
    if(c.Ancestors.Contains(d)) {Coverage.Add(report,"link_cycle","Обнаружена циклическая вложенная связь: "+link.Name,"Проверьте структуру вложений моделей.",path);continue;}
    var ancestors=new List<Document>(c.Ancestors);ancestors.Add(d);
    visit(new Context{Doc=d,Transform=t,Path=path,Ancestors=ancestors});
   }
  };
  visit(new Context{Doc=host,Transform=Transform.Identity,Path="host",Ancestors=new List<Document>{host}});
  return list;
 }
}
}
