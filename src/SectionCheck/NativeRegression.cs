using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
namespace SectionCheck {
public static partial class Engine {
 // Creates only transient geometry; no elements, transactions, parameters or views are changed.
 public static string GeometryRegressionTests(Document document){int checks=0;var failures=new List<string>();Action<bool,string> test=(ok,name)=>{checks++;if(!ok)failures.Add(name);};
  var context=new Context{Doc=document,Path="native-regression",Transform=Transform.Identity};var settings=new Settings{MinimumClearanceMm=10};
  var scope=Boundaries.Make(new List<XYZ>{new XYZ(-2,-2,-1),new XYZ(2,-2,-1),new XYZ(2,2,-1),new XYZ(-2,2,-1)},3,true,"Transient native geometry fixture");
  Func<string,string,Solid,Node> node=(key,group,solid)=>{var points=Geometry.Corners(solid.GetBoundingBox()).ToArray();return new Node{Context=context,Info=new ElementInfo{Key=key,Group=group,HasBody=true},Min=new XYZ(points.Min(p=>p.X),points.Min(p=>p.Y),points.Min(p=>p.Z)),Max=new XYZ(points.Max(p=>p.X),points.Max(p=>p.Y),points.Max(p=>p.Z)),Parts=new List<Part>{new Part{Solid=solid,Kind="Тело"}}};};
  var first=node("fixture-a",Groups.Water,Geometry.Cylinder(XYZ.Zero,XYZ.BasisZ,50/304.8,100/304.8));
  var near=node("fixture-b",Groups.Sewer,Geometry.Cylinder(new XYZ(105/304.8,0,0),XYZ.BasisZ,50/304.8,100/304.8));
  bool verified;var gap=Clearance.Check(first,near,scope,settings,new LocalConnections(settings),out verified);test(verified&&gap!=null&&gap.Kind=="Недостаточный зазор"&&gap.ClearanceUpperMm.Value<10,"Native real-surface witness proves insufficient gap");
  var far=node("fixture-far",Groups.Sewer,Geometry.Cylinder(new XYZ(120/304.8,0,0),XYZ.BasisZ,50/304.8,100/304.8));gap=Clearance.Check(first,far,scope,settings,new LocalConnections(settings),out verified);test(verified&&gap==null,"Certified bounds prove sufficient gap");
  var diagonal=node("fixture-diagonal",Groups.Sewer,Geometry.Cylinder(new XYZ(75/304.8,75/304.8,0),XYZ.BasisZ,50/304.8,100/304.8));settings.MinimumClearanceMm=5;gap=Clearance.Check(first,diagonal,scope,settings,new LocalConnections(settings),out verified);test(!verified&&gap==null,"Inconclusive surface sampling never proves a pass");
  settings.MinimumClearanceMm=0;var overlap=node("fixture-overlap",Groups.Sewer,Geometry.Cylinder(new XYZ(80/304.8,0,0),XYZ.BasisZ,50/304.8,100/304.8));
  Func<Node,CheckReport> check=other=>{var report=new CheckReport{Model="transient",Section="test",ScopeConfirmed=true};Collisions.Check(new List<Node>{first,other},scope,settings,report,null);return report;};
  var body=check(overlap);test(body.Remaining.Count==1&&body.Remaining[0].Kind=="Физическое пересечение","Physical collision uses actual Solid");
  overlap.Info.Group=Groups.Water;var same=check(overlap);test(same.Remaining.Count==1,"Same system without physical connections is still checked");overlap.Info.Group=Groups.Sewer;
  overlap.Parts[0].Kind="Изоляция";var insulation=check(overlap);test(insulation.Remaining.Count==1&&insulation.Remaining[0].Kind=="Пересечение изоляции","Modeled insulation receives separate collision type");
  overlap.Info.Group=Groups.Evacuation;overlap.Parts[0].Kind="Тело";var zone=check(overlap);test(zone.Remaining.Count==1&&zone.Remaining[0].Kind=="Нарушение свободного габарита","Free volume collision receives separate type");
  var rule=new ZoneFamilyRule{HostModel="other-project",Group=Groups.Evacuation};test(!ZoneVolumes.Matches(rule,Identity.Model(document),document.Title,document),"Other project's zone rule cannot match");rule.HostModel=null;rule.SourceFile="different-source";test(!ZoneVolumes.Matches(rule,Identity.Model(document),document.Title,document),"Different source cannot inherit a zone rule");
  return Json.Write(new{Checks=checks,Passed=checks-failures.Count,Failures=failures,Geometry="Transient Solids only; project elements unchanged"});
 }
}
}
