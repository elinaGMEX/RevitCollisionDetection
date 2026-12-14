using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
namespace SectionCheck {
public static partial class Engine {
 public static CheckReport Run(Document document,string section,Settings settings,CheckReport previous,Func<bool> cancelled) {
  try{Validation.Settings(settings);}catch(Exception ex){var invalid=new CheckReport{Section=section,Model=Identity.Model(document)};Coverage.Add(invalid,"settings_invalid","Проверка не выполнена: неверные настройки.","Исправьте конфигурацию.",ex.Message);Finish(invalid);return invalid;}
  var clock=System.Diagnostics.Stopwatch.StartNew();var requestedCancel=cancelled;cancelled=()=>requestedCancel!=null&&requestedCancel()||clock.Elapsed.TotalSeconds>settings.MaxRunSeconds;
  List<FloorChoice> selected;try{selected=Floors.Selected(document,settings);}catch(Exception ex){var failed=new CheckReport{Section=section,Model=Identity.Model(document),StartedUtc=DateTime.UtcNow.ToString("o")};Coverage.Add(failed,"floor_missing","Этажи проверки не определены.","Выберите доступные этажи в списке.",ex.Message);Finish(failed);return failed;}
  var runs=new List<CheckReport>();foreach(var floor in selected){if(cancelled!=null&&cancelled())break;runs.Add(RunFloor(document,section,settings,PreviousFloor(previous,floor),cancelled,floor));if(runs.Last().Cancelled)break;}
  if(runs.Count==1&&selected.Count==1)return runs[0];
  var combined=new CheckReport{InsulationChecked=settings.CheckInsulation,MinimumClearanceMm=settings.MinimumClearanceMm,CheckedPairs=SystemPairs.Selected(settings),CheckMode=CheckSignature.For(settings),Section=section.Trim(),Model=Identity.Model(document),StartedUtc=runs.Count==0?DateTime.UtcNow.ToString("o"):runs[0].StartedUtc,SelectedFloors=selected,ScopeSource="Отдельные объёмы выбранных этажей",ScopeConfirmed=runs.Count==selected.Count&&runs.All(r=>r.ScopeConfirmed),Cancelled=runs.Count<selected.Count||runs.Any(r=>r.Cancelled)};
  combined.ModelComparisons=runs.Count==0?new List<ModelComparisonRule>():runs[0].ModelComparisons;combined.SourceContext=runs.FirstOrDefault()==null?null:runs[0].SourceContext;foreach(var run in runs){combined.Unlocated.AddRange(run.Unlocated);combined.Unsupported.AddRange(run.Unsupported);combined.ConnectionEvidence.AddRange(run.ConnectionEvidence);combined.FloorResults.AddRange(run.FloorResults);combined.Limitations.AddRange(run.Limitations);combined.CoverageIssues.AddRange(run.CoverageIssues);combined.Remaining.AddRange(run.Remaining);combined.Unverified.AddRange(run.Unverified);combined.Touches.AddRange(run.Touches);combined.Resolved.AddRange(run.Resolved);combined.Inventory.AddRange(run.Inventory);combined.Links.AddRange(run.Links);combined.StandardPairs.AddRange(run.StandardPairs);combined.NativeClearedPairs.AddRange(run.NativeClearedPairs);combined.CollectionNotes.AddRange(run.CollectionNotes);combined.CandidatePairs+=run.CandidatePairs;combined.TestedPairs+=run.TestedPairs;combined.ConnectionZones+=run.ConnectionZones;combined.Excluded+=run.Excluded;}
  combined.Remaining=MergeIssues(combined.Remaining);combined.Unverified=MergeIssues(combined.Unverified);combined.Touches=MergeIssues(combined.Touches);combined.Resolved=MergeIssues(combined.Resolved);var activeKeys=new HashSet<string>(combined.Remaining.Concat(combined.Unverified).Select(i=>i.Key));combined.Resolved.RemoveAll(i=>activeKeys.Contains(i.Key));combined.ResolvedKeys=combined.Resolved.Select(i=>i.Key).ToList();combined.Inventory=combined.Inventory.GroupBy(i=>i.Key).Select(g=>g.First()).ToList();combined.Links=combined.Links.GroupBy(i=>i.Path).Select(g=>g.First()).ToList();combined.Limitations=combined.Limitations.Distinct().ToList();combined.CoverageIssues=combined.CoverageIssues.GroupBy(i=>i.Description).Select(g=>g.First()).ToList();combined.CollectionNotes=combined.CollectionNotes.Distinct().ToList();combined.StandardPairs=combined.StandardPairs.Distinct().ToList();combined.NativeClearedPairs=combined.NativeClearedPairs.Distinct().Where(k=>!activeKeys.Contains(k)).ToList();foreach(var floor in selected.Where(f=>!combined.FloorResults.Any(r=>r.Key==f.Key)))combined.FloorResults.Add(new FloorResult{Key=floor.Key,Name=floor.Name,Status="Не проверено: проверка прервана"});Finish(combined);return combined;
 }
 static List<Issue> MergeIssues(List<Issue> issues){return issues.GroupBy(i=>(i.Key??(i.A==null?"?":i.A.Key))+"|"+i.Kind+"|"+(i.B==null?i.Reason:"")).Select(g=>{var first=g.First();first.Floors=g.SelectMany(i=>i.Floors??new string[0]).Distinct().ToArray();return first;}).ToList();}
 static CheckReport PreviousFloor(CheckReport previous,FloorChoice floor){if(previous==null)return null;var scope=previous.FloorResults.FirstOrDefault(f=>f.Key==floor.Key);if(scope==null)return null;return new CheckReport{CheckedPairs=previous.CheckedPairs,CheckMode=previous.CheckMode,Section=previous.Section,Model=previous.Model,ScopeConfirmed=scope.ScopeConfirmed,ScopeMinMm=scope.MinMm,ScopeMaxMm=scope.MaxMm,ScopePolygonMm=scope.PolygonMm,SourceContext=previous.SourceContext,MinimumClearanceMm=previous.MinimumClearanceMm,InsulationChecked=previous.InsulationChecked,Remaining=previous.Remaining.Where(i=>i.Floors!=null&&i.Floors.Contains(floor.Name)).ToList()};}
 static CheckReport RunFloor(Document document,string section,Settings settings,CheckReport previous,Func<bool> cancelled,FloorChoice floor) {
  if(document.Application.VersionNumber!="2023")throw new InvalidOperationException("Эта сборка предназначена для Revit 2023.");

  if(String.IsNullOrWhiteSpace(section))throw new ArgumentException("Укажите номер секции");
  var report=new CheckReport{InsulationChecked=settings.CheckInsulation,MinimumClearanceMm=settings.MinimumClearanceMm,CheckedPairs=SystemPairs.Selected(settings),CheckMode=CheckSignature.For(settings),SelectedFloors=new List<FloorChoice>{floor},Section=section.Trim(),Model=Identity.Model(document),StartedUtc=DateTime.UtcNow.ToString("o")};
  var contexts=Links.Collect(document,report,settings);Coverage.CheckSourceContexts(contexts,settings,report);report.SourceContext=SourceContext.For(contexts,settings);Scope scope;
  try {scope=Boundaries.Resolve(document,contexts,report.Section,settings,report,floor);}
  catch(Exception ex){Coverage.Add(report,"scope_missing","Этаж «"+floor.Name+"»: границы секции не определены.",settings.UseGridSectionBounds?"Проверьте названия и согласованность секционных осей. Для сложного контура укажите их порядок в GridBoundaryRules.":"Проверьте уровни и задайте контур этого этажа в настройках.",ex.Message);report.FloorResults.Add(new FloorResult{Key=floor.Key,Name=floor.Name,Status="Не проверено"});Finish(report);return report;}
  report.ScopeConfirmed=scope.Confirmed;report.ScopeSource=scope.Source;report.ScopeMinMm=Geometry.Mm(scope.Min);report.ScopeMaxMm=Geometry.Mm(scope.Max);report.ScopePolygonMm=scope.Polygon.Select(Geometry.Mm).ToArray();
  List<Node> nodes;try{nodes=Collection.Collect(contexts,scope,settings,report,cancelled);}catch(OperationCanceledException){report.Cancelled=true;report.FloorResults.Add(new FloorResult{Key=floor.Key,Name=floor.Name,MinMm=report.ScopeMinMm,MaxMm=report.ScopeMaxMm,PolygonMm=report.ScopePolygonMm,ScopeConfirmed=scope.Confirmed});Finish(report);return report;}
  Coverage.CheckGroups(contexts,nodes,settings,report);
  Collisions.Check(nodes,scope,settings,report,cancelled);
  Recheck.Apply(previous,report,nodes,settings);CollisionNotes.Apply(report,settings);
  foreach(var issue in report.Remaining.Concat(report.Unverified).Concat(report.Touches).Concat(report.Resolved)){issue.LevelKey=floor.Key;issue.Floors=new[]{floor.Name};}
  report.FloorResults.Add(new FloorResult{Key=floor.Key,Name=floor.Name,MinMm=report.ScopeMinMm,MaxMm=report.ScopeMaxMm,PolygonMm=report.ScopePolygonMm,ScopeConfirmed=scope.Confirmed,ScopeSource=scope.Source});
  Finish(report);return report;
 }
 internal static void Finish(CheckReport r) {
  if(r.SelectedSections.Count==0&&!String.IsNullOrWhiteSpace(r.Section))r.SelectedSections.Add(r.Section);foreach(var issue in r.Remaining.Concat(r.Unverified).Concat(r.Touches).Concat(r.Resolved))if(issue.Sections==null)issue.Sections=new[]{r.Section};
  foreach(var group in r.CheckedPairs??Collisions.Matrix) {
   var remaining=r.Remaining.Where(x=>x.Group==group).Select(x=>x.Key).Distinct().Count();
   int unknown=r.Unverified.Count(x=>x.Group==group||x.B==null&&GroupContains(group,x.Group));
   int fixedCount=r.Resolved.Count(x=>x.Group==group);
   r.Summary.Add(new Summary{Result=ResultLabels.State(r,remaining,unknown,true),Group=group,Found=remaining+fixedCount,Fixed=fixedCount,Remaining=remaining,Unverified=unknown});
  }
  int unassigned=r.Unverified.Count(x=>x.Group==Groups.Unknown);if(unassigned>0)r.Summary.Add(new Summary{Group="Система не определена",Unverified=unassigned});
  r.Status=r.Cancelled?"Прервано":r.Limitations.Count>0||r.Unverified.Count>0||!r.ScopeConfirmed?"Проверка неполная":"Проверка выполнена";
  r.FinishedUtc=DateTime.UtcNow.ToString("o");
  foreach(var floor in r.FloorResults)if(floor.Status==null)floor.Status=r.Status;
 }
 static bool GroupContains(string pair,string group) {return pair.Split(new[]{" — "},StringSplitOptions.None).Contains(group);}
 public static string RunJson(Document document,string section,string configPath) {
  return Json.Write(Run(document,section,Settings.Load(configPath),null,null));
 }
 public static string RunToFolder(Document document,string section,string configPath,string folder) {
  bool before=document.IsModified;var started=DateTime.UtcNow;
  var report=Run(document,section,Settings.Load(configPath),null,null);
  string path=Reporting.Save(report,folder);
  return Json.Write(new { Probe="SectionCheck-native-test",Report=path,Status=report.Status,Elements=report.Inventory.Count,BodyPairs=report.Remaining.Count,Unverified=report.Unverified.Count,Limitations=report.Limitations.Count,Seconds=(DateTime.UtcNow-started).TotalSeconds,ModifiedBefore=before,ModifiedAfter=document.IsModified,Summary=report.Summary });
 }
 public static string SelfTest() {
  var failures=new List<string>();int checks=0;
  Action<bool,string> test=(ok,name)=>{checks++;if(!ok)failures.Add(name);};
  var a=Geometry.Cylinder(XYZ.Zero,XYZ.BasisZ,50/304.8,100/304.8);
  var b=Geometry.Cylinder(new XYZ(80/304.8,0,0),XYZ.BasisZ,50/304.8,100/304.8);
  test(Geometry.Intersect(a,b).Volume>0,"Solid intersection");
  var far=Geometry.Cylinder(new XYZ(110/304.8,0,0),XYZ.BasisZ,50/304.8,100/304.8);
  test(Geometry.Intersect(a,far).Volume<1e-12,"Separate solids");
  var joint=Geometry.Cylinder(XYZ.Zero,XYZ.BasisZ,60/304.8,10/304.8);
  test(Geometry.Difference(a,joint).Volume>0,"Joint zone leaves remote body");
  test(Geometry.IntersectOutsideJoints(a,b,new List<Solid>{joint},1e-12,true).Volume>1e-12,"Overlap outside joint remains a collision");
  var socket=Geometry.Cylinder(new XYZ(0,0,-1/304.8),XYZ.BasisZ,200/304.8,102/304.8);
  test(Geometry.IntersectOutsideJoints(a,b,new List<Solid>{socket},1e-12,true).Volume<=1e-12,"Overlap fully inside joint is excluded");
  test(Geometry.IntersectOutsideJoints(a,b,new List<Solid>(),1e-12,true).Volume>1e-12,"Unconnected overlap is never excluded");
  var localSocket=new SocketRegion(Transform.Identity,60/304.8,60/304.8,10/304.8,false);
  test(SocketRegion.Outside(a,localSocket.Planes,1e-12).Sum(s=>s.Volume)>1e-12,"Remote collision survives socket subtraction");
  var fullSocket=new SocketRegion(Transform.Identity,60/304.8,60/304.8,110/304.8,false);
  test(fullSocket.Contains(a)&&SocketRegion.Outside(a,fullSocket.Planes,1e-12).Count==0,"Actual solid wholly inside socket is excluded");
  var looseRoundSocket=new SocketRegion(Transform.Identity,60/304.8,60/304.8,110/304.8,true);
  test(SocketRegion.Outside(a,looseRoundSocket.Planes,1e-12).Count==0,"Null empty half-space cut is an empty region, not a failed check");
  var roundSocket=new SocketRegion(Transform.Identity,50/304.8,50/304.8,110/304.8,true);
  test(!roundSocket.Contains(new XYZ(49/304.8,49/304.8,0)),"Round socket does not exempt rectangle corners");
  var moved=SolidUtils.CreateTransformed(a,Transform.CreateTranslation(new XYZ(1000/304.8,0,0)));
  test(Math.Abs((moved.GetBoundingBox().Transform.OfPoint(moved.GetBoundingBox().Min).X-a.GetBoundingBox().Transform.OfPoint(a.GetBoundingBox().Min).X)*304.8-1000)<1e-6,"Linked coordinates");
  var parent=Transform.CreateRotation(XYZ.BasisZ,Math.PI/2);var child=Transform.CreateTranslation(new XYZ(2,0,0));
  test(parent.Multiply(child).OfPoint(XYZ.Zero).DistanceTo(new XYZ(0,2,0))<1e-9,"Nested transform composition");
  test(Identity.Pair("a","b")==Identity.Pair("b","a"),"Pair deduplication");
  test(Identity.Pair("host|x","link|x")!=Identity.Pair("host|x","link2|x"),"Instances distinct");
  test(Collisions.Matrix.Length==20&&Collisions.Group(Groups.Trays,Groups.Ducts)==Groups.Ducts+" — "+Groups.Trays&&Collisions.Group(Groups.Water,Groups.Sewer)==Groups.Water+" — "+Groups.Sewer,"Check matrix with heating");
  test(typeof(Settings).GetField("MainInsulationMm")==null,"No implicit calculated insulation");
  return Json.Write(new{Checks=checks,Passed=checks-failures.Count,Failures=failures});
 }
}
internal static class Recheck {
 public static void Apply(CheckReport previous,CheckReport current,List<Node> nodes,Settings settings) {
  if(previous==null)return;
  if(previous.CheckMode!=current.CheckMode||!SystemPairs.SameSelection(previous.CheckedPairs,current.CheckedPairs)||previous.Model!=current.Model||previous.Section!=current.Section||previous.MinimumClearanceMm!=current.MinimumClearanceMm||previous.InsulationChecked!=current.InsulationChecked||previous.SourceContext!=current.SourceContext){current.CollectionNotes.Add("Предыдущая проверка несопоставима: изменились настройки, состав исходников, модель или секция. Исчезнувшие пары не считаются исправленными.");return;}
  var active=new HashSet<string>(current.Remaining.Concat(current.Unverified).Where(x=>x.Key!=null).Select(x=>x.Key));
  var map=nodes.ToDictionary(n=>n.Info.Key);
  bool sameScope=!current.Cancelled&&current.Limitations.Count==0&&Validation.SamePolygon(previous.ScopePolygonMm,current.ScopePolygonMm)&&previous.ScopeConfirmed&&current.ScopeConfirmed&&previous.ScopeMinMm!=null&&current.ScopeMinMm!=null&&previous.ScopeMinMm.SequenceEqual(current.ScopeMinMm)&&previous.ScopeMaxMm.SequenceEqual(current.ScopeMaxMm);
  foreach(var issue in previous.Remaining) {
   if(active.Contains(issue.Key))continue;
   if(current.StandardPairs.Contains(issue.Key))continue;
   if(settings.Exclusions.Any(e=>e.Model==current.Model&&e.SourceContext==current.SourceContext&&(String.IsNullOrEmpty(e.Section)||e.Section==current.Section)&&Identity.Pair(e.A,e.B)==issue.Key))continue;
   Node a,b;
   if(!sameScope||!map.TryGetValue(issue.A.Key,out a)||!map.TryGetValue(issue.B.Key,out b)||a.Errors.Count>0||b.Errors.Count>0) {
    current.Unverified.Add(new Issue{Key=issue.Key,A=issue.A,B=issue.B,Group=issue.Group,Kind="Повторная проверка",Reason="Исчезновение из выборки не подтверждает исправление: изменился контур, недоступен элемент или неполная геометрия"});continue;
   }
   current.ResolvedKeys.Add(issue.Key);
   current.Resolved.Add(issue);
  }
 }
}
}
