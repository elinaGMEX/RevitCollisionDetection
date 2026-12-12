using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
namespace SectionCheck {
internal static class Collisions {
 static readonly string[][] Pairs={new[]{Groups.Sewer,Groups.Sewer},new[]{Groups.Water,Groups.Water},new[]{Groups.Water,Groups.Sewer},new[]{Groups.Sewer,Groups.Trays},new[]{Groups.Sewer,Groups.Ducts},new[]{Groups.Water,Groups.Trays},new[]{Groups.Water,Groups.Ducts},new[]{Groups.Heating,Groups.Heating},new[]{Groups.Water,Groups.Heating},new[]{Groups.Sewer,Groups.Heating},new[]{Groups.Heating,Groups.Trays},new[]{Groups.Heating,Groups.Ducts},new[]{Groups.Ducts,Groups.Trays}};
 public static readonly string[] Matrix=Pairs.Select(p=>p[0]+" — "+p[1]).ToArray();
 public static string Group(string a,string b) {
  a=Groups.Normalize(a);b=Groups.Normalize(b);
  for(int i=0;i<Pairs.Length;i++)if(Pairs[i][0]==a&&Pairs[i][1]==b||Pairs[i][0]==b&&Pairs[i][1]==a)return Matrix[i];return null;
 }
 public static HashSet<string> Check(List<Node> nodes,Scope scope,Settings settings,CheckReport report,Func<bool> cancelled) {
  var tested=new HashSet<string>();var ordered=nodes.OrderBy(n=>n.Min.X).ToList();double tol=settings.VolumeToleranceMm3/Math.Pow(304.8,3);
  foreach(var n in nodes)foreach(var part in n.Parts){var pts=Geometry.Corners(part.Solid.GetBoundingBox()).ToList();part.Min=new XYZ(pts.Min(p=>p.X),pts.Min(p=>p.Y),pts.Min(p=>p.Z));part.Max=new XYZ(pts.Max(p=>p.X),pts.Max(p=>p.Y),pts.Max(p=>p.Z));}
  var exclusions=new HashSet<string>(settings.Exclusions.Where(e=>e.Model==report.Model&&(String.IsNullOrEmpty(e.Section)||e.Section==report.Section)).Select(e=>Identity.Pair(e.A,e.B)));
  var hidden=new HashSet<string>();
  for(int i=0;i<ordered.Count;i++) {
   if(cancelled!=null&&cancelled()){report.Cancelled=true;break;}
   var a=ordered[i];for(int j=i+1;j<ordered.Count&&ordered[j].Min.X<=a.Max.X+settings.ContactToleranceMm/304.8;j++) {
    var b=ordered[j];string group=Group(a.Info.Group,b.Info.Group);if(group==null)continue;
    if(!Geometry.Overlap(a.Min,a.Max,b.Min,b.Max,settings.ContactToleranceMm/304.8))continue;
    string key=Identity.Pair(a.Info.Key,b.Info.Key);report.CandidatePairs++;
    if(exclusions.Contains(key)){report.Excluded++;hidden.Add(key);continue;}
    if(StandardAssemblies.IsExpectedPair(a,b)){report.StandardPairs.Add(key);continue;}
    if(!a.Info.HasBody||!b.Info.HasBody)continue;
    var failures=new List<string>();var hits=new List<Issue>();XYZ contact=null;bool nativeFallbackUsed=false;
    if(a.Errors.Count>0||b.Errors.Count>0)failures.Add("Неполные данные геометрии элемента; см. реестр элементов");
    List<Solid> zones=new List<Solid>();try{zones=Geometry.JointZones(a,b,settings);report.ConnectionZones+=zones.Count;}catch(Exception ex){failures.Add("Соединение: "+ex.Message);}
    foreach(var pa in a.Parts)foreach(var pb in b.Parts) {
     if(!Geometry.Overlap(pa.Min,pa.Max,pb.Min,pb.Max,settings.ContactToleranceMm/304.8))continue;
     try {
      var intersection=Geometry.IntersectOutsideJoints(pa.Solid,pb.Solid,zones,tol,a.Element is Autodesk.Revit.DB.Plumbing.Pipe);
      if(intersection.Volume<=tol) {
       if(contact==null) {
        try{var p=Geometry.Contact(pa.Solid,pb.Solid);if(p!=null&&Geometry.Overlap(p,p,scope.Min,scope.Max,0)&&!zones.Any(z=>PointIn(z,p)))contact=p;}
        catch(Exception ex){report.CollectionNotes.Add("Объёмного пересечения нет (проверено Solid); точное касание не уточнено: "+key+"; "+ex.Message);}
       }
       continue;
      }
      intersection=Geometry.Intersect(intersection,scope.Solid);
      if(intersection.Volume>tol) {
       var issue=new Issue{Key=key,A=a.Info,B=b.Info,Group=group,Kind="Тело — тело",PointMm=Geometry.Mm(intersection.ComputeCentroid()),Responsible=Groups.Responsible(a.Info.Group,b.Info.Group)};
       hits.Add(issue);
      }
     }catch(Exception ex){
      if(Geometry.NativeConfirmsNoIntersection(a,pa.Solid,b,pb.Solid))nativeFallbackUsed=true;
      else failures.Add("Solid: "+ex.Message);
     }
    }
    report.TestedPairs++;
    if(failures.Count==0)tested.Add(key);
    if(nativeFallbackUsed&&failures.Count==0&&hits.Count==0)report.NativeClearedPairs.Add(key);
    if(hits.Count>0)report.Remaining.Add(hits[0]);
    if(failures.Count>0)report.Unverified.Add(new Issue{Key=key,A=a.Info,B=b.Info,Group=group,Kind="Не проверено",Reason=failures.All(s=>s.StartsWith("Solid:"))?"Пересечение не удалось вычислить однозначно даже после повторной геометрической проверки. Требуется проверка этой пары.":String.Join("; ",failures.Distinct()),TechnicalReason=String.Join("; ",failures.Distinct())});
    if(hits.Count==0&&contact!=null)report.Touches.Add(new Issue{Key=key,A=a.Info,B=b.Info,Group=group,Kind="Касание",PointMm=Geometry.Mm(contact)});
   }
  }
  // Apply exclusions also to any diagnostic pairs, including recheck inputs.
  report.Unverified.RemoveAll(x=>x.Key!=null&&hidden.Contains(x.Key));
  return tested;
 }
 static bool PointIn(Solid solid,XYZ point) {
  var line=Line.CreateBound(point-XYZ.BasisZ,point+XYZ.BasisZ);
  using(var options=new SolidCurveIntersectionOptions())using(var cut=solid.IntersectWithCurve(line,options)) {
   for(int i=0;i<cut.SegmentCount;i++){var segment=cut.GetCurveSegment(i);if(point.DistanceTo(segment.GetEndPoint(0))+point.DistanceTo(segment.GetEndPoint(1))<=segment.Length+1e-9)return true;}
  }
  return false;
 }
}
}
