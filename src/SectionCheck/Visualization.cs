using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Forms=System.Windows.Forms;
namespace SectionCheck {
internal static class Visualization {
 class DisplayState {public ElementId View;public Dictionary<ElementId,OverrideGraphicSettings> Overrides=new Dictionary<ElementId,OverrideGraphicSettings>();public List<ElementId> Curves=new List<ElementId>();}
 static readonly Dictionary<Document,DisplayState> states=new Dictionary<Document,DisplayState>();
 public static bool HasDisplay {get{return states.Count>0;}}
 public static void Show(UIApplication app,Issue issue,CheckReport report,Settings settings) {
  var uidoc=app.ActiveUIDocument;var doc=uidoc.Document;
  var a=Resolve(doc,issue.A);var b=Resolve(doc,issue.B);
  var sa=Geometry.Extract(a.Item1,a.Item2);var sb=Geometry.Extract(b.Item1,b.Item2);
  if(sa.Count==0||sb.Count==0)throw new InvalidOperationException("Геометрия элементов больше недоступна. Выполните новую проверку.");
  var point=issue.PointMm==null?(sa[0].ComputeCentroid()+sb[0].ComputeCentroid())/2:new XYZ(issue.PointMm[0]/304.8,issue.PointMm[1]/304.8,issue.PointMm[2]/304.8);
  var view=FindPlanForLevel(uidoc,point,report.Section,settings,issue.LevelKey);
  if(view==null)return;
  Clear(doc);uidoc.ActiveView=view;
  var references=new List<Reference>();
  foreach(var pair in new[]{Tuple.Create(issue.A,a.Item1),Tuple.Create(issue.B,b.Item1)}) {
   if(pair.Item1.InstancePath=="host")references.Add(new Reference(pair.Item2));
   else {var segments=pair.Item1.InstancePath.Split('/');var link=doc.GetElement(segments[1]) as RevitLinkInstance;if(link==null)throw new InvalidOperationException("Экземпляр связи недоступен");references.Add(segments.Length==2?new Reference(pair.Item2).CreateLinkReference(link):new Reference(link));}
  }
  var state=new DisplayState{View=view.Id};
  using(var tx=new Transaction(doc,"Показ пересечения на плане этажа")) {
   tx.Start();var red=new Color(220,40,40);var blue=new Color(30,100,230);
   Draw(doc,view,sa,red,state.Curves);Draw(doc,view,sb,blue,state.Curves);
   if(issue.A.InstancePath=="host"){state.Overrides[a.Item1.Id]=view.GetElementOverrides(a.Item1.Id);view.SetElementOverrides(a.Item1.Id,new OverrideGraphicSettings().SetProjectionLineColor(red).SetCutLineColor(red));}
   if(issue.B.InstancePath=="host"){state.Overrides[b.Item1.Id]=view.GetElementOverrides(b.Item1.Id);view.SetElementOverrides(b.Item1.Id,new OverrideGraphicSettings().SetProjectionLineColor(blue).SetCutLineColor(blue));}
   tx.Commit();
  }
  states[doc]=state;
  try{
   uidoc.Selection.SetReferences(references);
   var uiview=uidoc.GetOpenUIViews().FirstOrDefault(v=>v.ViewId==view.Id);
   if(uiview==null)throw new InvalidOperationException("Не удалось открыть выбранный план этажа.");
   var origin=new XYZ(0,0,view.GenLevel.ProjectElevation);var anchor=point-view.ViewDirection*((point-origin).DotProduct(view.ViewDirection));double size=settings.VisualizationZoomHalfSizeMm/304.8;
   uiview.ZoomAndCenterRectangle(anchor-view.RightDirection*size-view.UpDirection*size,anchor+view.RightDirection*size+view.UpDirection*size);
  }catch{Clear(doc);throw;}
 }
 public static void Clear(Document doc) {
  DisplayState state;if(!states.TryGetValue(doc,out state))return;
  using(var tx=new Transaction(doc,"Сброс показа пересечения")){
   tx.Start();var view=doc.GetElement(state.View) as View;
   if(view!=null)foreach(var item in state.Overrides)if(doc.GetElement(item.Key)!=null)view.SetElementOverrides(item.Key,item.Value);
   var ids=state.Curves.Where(id=>doc.GetElement(id)!=null).ToList();if(ids.Count>0)doc.Delete(ids);tx.Commit();
  }
  states.Remove(doc);
 }
 internal static ViewPlan FindPlan(UIDocument uidoc,XYZ point,string section,Settings settings) {
  return FindPlanForLevel(uidoc,point,section,settings,null);
 }
 internal static ViewPlan FindPlanForLevel(UIDocument uidoc,XYZ point,string section,Settings settings,string levelKey) {
  var doc=uidoc.Document;var open=new HashSet<int>(uidoc.GetOpenUIViews().Select(v=>v.ViewId.IntegerValue));
  var plans=new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().Where(v=>!v.IsTemplate&&v.GenLevel!=null&&(v.ViewType==ViewType.FloorPlan||v.ViewType==ViewType.EngineeringPlan)).ToList();
  var level=String.IsNullOrEmpty(levelKey)?null:doc.GetElement(levelKey) as Level;if(!String.IsNullOrEmpty(levelKey)&&level==null)throw new InvalidOperationException("Уровень коллизии больше недоступен. Выполните новую проверку.");if(level!=null)plans=plans.Where(v=>v.GenLevel.UniqueId==levelKey).ToList();
  var choices=plans.Select(v=>new PlanChoice{Key=v.UniqueId,Name=v.Name,IsBasement=level!=null||Regex.IsMatch(v.Name+" "+v.GenLevel.Name,settings.BasementPlanPattern,RegexOptions.IgnoreCase),CanShowPoint=InsideCrop(v,point),IsOpen=open.Contains(v.Id.IntegerValue),IsActive=v.Id==doc.ActiveView.Id,IsSummary=Regex.IsMatch(v.Name,settings.BasementSummaryPlanPattern,RegexOptions.IgnoreCase),MatchesSection=Regex.IsMatch(v.Name,@"секци[яи]\s*№?\s*"+Regex.Escape(section)+@"(?!\d)",RegexOptions.IgnoreCase)}).ToList();
  var target=PlanSelection.Opened(choices);
  if(target==null){bool basement=level==null||Regex.IsMatch(level.Name,settings.BasementPlanPattern,RegexOptions.IgnoreCase);var candidates=PlanSelection.Summaries(choices,basement?settings.BasementSummaryPlanName:null);
   if(candidates.Count==0)throw new InvalidOperationException("Нет подходящего открытого или сводного плана "+(level==null?"подвала":"этажа «"+level.Name+"»")+". Откройте нужный план и повторите показ. Новый вид не создаётся.");
   target=candidates.Count==1?candidates[0]:Choose(candidates);if(target==null)return null;
  }
  return plans.First(v=>v.UniqueId==target.Key);
 }
 static PlanChoice Choose(List<PlanChoice> candidates) {
  using(var form=new Forms.Form{Text="Выберите сводный план этажа",Width=700,Height=155,StartPosition=Forms.FormStartPosition.CenterScreen,FormBorderStyle=Forms.FormBorderStyle.FixedDialog}){
   var list=new Forms.ComboBox{Dock=Forms.DockStyle.Top,DropDownStyle=Forms.ComboBoxStyle.DropDownList};list.Items.AddRange(candidates.Select(c=>(object)c.Name).ToArray());list.SelectedIndex=0;
   var button=new Forms.Button{Text="Открыть план",Dock=Forms.DockStyle.Bottom,DialogResult=Forms.DialogResult.OK};form.Controls.Add(list);form.Controls.Add(button);form.AcceptButton=button;
   return form.ShowDialog()==Forms.DialogResult.OK?candidates[list.SelectedIndex]:null;
  }
 }
 static bool InsideCrop(ViewPlan view,XYZ point) {
  if(!view.CropBoxActive)return true;var box=view.CropBox;var p=box.Transform.Inverse.OfPoint(point);
  if(p.X<box.Min.X||p.X>box.Max.X||p.Y<box.Min.Y||p.Y>box.Max.Y)return false;
  try{using(var manager=view.GetCropRegionShapeManager()){var loops=manager.GetCropShape();if(loops.Count>0)return loops.Any(loop=>InsideLoop(loop,view,point));}}catch{}
  return true;
 }
 static bool InsideLoop(CurveLoop loop,View view,XYZ point) {
  var points=loop.SelectMany(c=>c.Tessellate()).ToList();double x=point.DotProduct(view.RightDirection),y=point.DotProduct(view.UpDirection);bool inside=false;
  for(int i=0,j=points.Count-1;i<points.Count;j=i++) {double xi=points[i].DotProduct(view.RightDirection),yi=points[i].DotProduct(view.UpDirection),xj=points[j].DotProduct(view.RightDirection),yj=points[j].DotProduct(view.UpDirection);if((yi>y)!=(yj>y)&&x<(xj-xi)*(y-yi)/(yj-yi)+xi)inside=!inside;}
  return inside;
 }
 static Tuple<Element,Transform> Resolve(Document host,ElementInfo info) {
  var doc=host;var transform=Transform.Identity;
  foreach(var segment in info.InstancePath.Split('/').Skip(1)){var link=doc.GetElement(segment) as RevitLinkInstance;if(link==null||link.GetLinkDocument()==null)throw new InvalidOperationException("Связь недоступна");transform=transform.Multiply(link.GetTotalTransform());doc=link.GetLinkDocument();}
  var e=doc.GetElement(info.UniqueId);if(e==null)throw new InvalidOperationException("Элемент удалён или заменён");return Tuple.Create(e,transform);
 }
 static void Draw(Document doc,ViewPlan view,List<Solid> solids,Color color,List<ElementId> ids) {
  var lines=new HashSet<string>();var origin=new XYZ(0,0,view.GenLevel.ProjectElevation);var normal=view.ViewDirection;
  Func<XYZ,XYZ> project=p=>p-normal*((p-origin).DotProduct(normal));
  foreach(var solid in solids)foreach(Edge edge in solid.Edges){var points=edge.Tessellate();for(int i=1;i<points.Count;i++){
   var p=project(points[i-1]);var q=project(points[i]);if(p.DistanceTo(q)<=doc.Application.ShortCurveTolerance)continue;
   string key=String.Join(",",new[]{p.X,p.Y,q.X,q.Y}.Select(v=>v.ToString("F6")));if(!lines.Add(key))continue;
   var curve=doc.Create.NewDetailCurve(view,Line.CreateBound(p,q));ids.Add(curve.Id);view.SetElementOverrides(curve.Id,new OverrideGraphicSettings().SetProjectionLineColor(color).SetProjectionLineWeight(5));
  }}
 }
}
}
