using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
namespace SectionCheck {
internal sealed class LocalConnections {
 sealed class Edge {public Connector From,To;}
 sealed class Route {public Connector Start,Incoming;public int Hops;public double Length;public HashSet<int> Visited;}
 readonly Settings settings;readonly Dictionary<string,List<Edge>> edges=new Dictionary<string,List<Edge>>();readonly Dictionary<string,SocketRegion> sockets=new Dictionary<string,SocketRegion>();readonly Dictionary<string,List<Tuple<SocketRegion,SocketRegion>>> pairs=new Dictionary<string,List<Tuple<SocketRegion,SocketRegion>>>();
 public int RegionCount{get{return pairs.Values.Sum(p=>p.Count);}}
 public LocalConnections(Settings value){settings=value;}
 static Element Host(Node node){var insulation=node.Element as InsulationLiningBase;return insulation==null?node.Element:node.Context.Doc.GetElement(insulation.HostElementId);}
 string Key(Context context,Element element){return context.Path+"|"+element.Id.IntegerValue;}
 List<Edge> Edges(Context context,Element element){var key=Key(context,element);List<Edge> found;if(edges.TryGetValue(key,out found))return found;found=new List<Edge>();foreach(var port in Geometry.Connectors(element).Where(Geometry.Physical)){if(!port.IsConnected)continue;foreach(Connector peer in port.AllRefs){if(!Geometry.Physical(peer)||peer.Owner.Id==element.Id||port.Domain!=peer.Domain)continue;if(port.IsConnectedTo(peer))found.Add(new Edge{From=port,To=peer});}}edges[key]=found;return found;}
 List<Tuple<SocketRegion,SocketRegion>> Pairs(Node a,Node b){var key=Identity.Pair(a.Info.Key,b.Info.Key);List<Tuple<SocketRegion,SocketRegion>> result;if(pairs.TryGetValue(key,out result))return result;result=new List<Tuple<SocketRegion,SocketRegion>>();
  if(a.Context.Path!=b.Context.Path||!a.Context.Doc.Equals(b.Context.Doc)||a.Info.Group!=b.Info.Group||a.Info.Group==Groups.Unknown||ZoneVolumes.IsZone(a.Info.Group)){pairs[key]=result;return result;}
  var firstElement=Host(a);var lastElement=Host(b);if(firstElement==null||lastElement==null)return result;
  var lastPorts=Geometry.Connectors(lastElement).Where(Geometry.Physical).ToList();if(lastPorts.Count==0){pairs[key]=result;return result;}double lastRadius=lastPorts.Max(c=>Geometry.PortRadius(c));
  foreach(var start in Edges(a.Context,firstElement)){double startRadius=Geometry.PortRadius(start.From);double maximum=2*Math.Max(startRadius,lastRadius)*settings.LocalJointMaxDiameters;var queue=new Queue<Route>();queue.Enqueue(new Route{Start=start.From,Incoming=start.To,Hops=1,Length=start.From.Origin.DistanceTo(start.To.Origin),Visited=new HashSet<int>{firstElement.Id.IntegerValue,start.To.Owner.Id.IntegerValue}});
   while(queue.Count>0){var route=queue.Dequeue();if((route.Length>maximum&&route.Hops>1)||route.Hops>settings.LocalJointMaxHops)continue;var owner=route.Incoming.Owner;
    if(owner.Id==lastElement.Id){double budget=2*Math.Max(startRadius,Geometry.PortRadius(route.Incoming))*settings.LocalJointMaxDiameters;if(route.Hops==1||route.Length<=budget){result.Add(Tuple.Create(Socket(a,route.Start),Socket(b,route.Incoming)));}break;}
    if(route.Hops>=settings.LocalJointMaxHops||!Bridge(owner))continue;
    foreach(var next in Edges(a.Context,owner)){int id=next.To.Owner.Id.IntegerValue;if(route.Visited.Contains(id)||next.From.Id==route.Incoming.Id)continue;double travel=route.Incoming.Origin.DistanceTo(next.From.Origin);var curve=owner as MEPCurve;if(curve!=null){var location=curve.Location as LocationCurve;if(location==null)continue;travel=Math.Max(travel,location.Curve.Length);}double length=route.Length+travel+next.From.Origin.DistanceTo(next.To.Origin);if(length>maximum)continue;var visited=new HashSet<int>(route.Visited);visited.Add(id);queue.Enqueue(new Route{Start=route.Start,Incoming=next.To,Hops=route.Hops+1,Length=length,Visited=visited});}
   }
  }pairs[key]=result;return result;
 }
 static bool Bridge(Element element){if(element is MEPCurve)return true;if(!(element is FamilyInstance)||element.Category==null)return false;return new[]{BuiltInCategory.OST_PipeFitting,BuiltInCategory.OST_PipeAccessory,BuiltInCategory.OST_DuctFitting,BuiltInCategory.OST_DuctAccessory,BuiltInCategory.OST_CableTrayFitting}.Contains((BuiltInCategory)element.Category.Id.IntegerValue);}
 SocketRegion Socket(Node node,Connector port){var key=node.Info.Key+"|"+port.Id;SocketRegion cached;if(sockets.TryGetValue(key,out cached))return cached;bool round=port.Shape==ConnectorProfileType.Round;double radius=Geometry.PortRadius(port),x=round?radius:port.Width/2,y=round?radius:port.Height/2;double pad=Math.Max(settings.ContactToleranceMm/304.8,node.Context.Doc.Application.ShortCurveTolerance);var frame=node.Context.Transform.Multiply(port.CoordinateSystem);var inverse=frame.Inverse;
  foreach(var part in node.Parts)foreach(Autodesk.Revit.DB.Edge edge in part.Solid.Edges){var points=edge.Tessellate();for(int i=1;i<points.Count;i++){var p=inverse.OfPoint(points[i-1]);var q=inverse.OfPoint(points[i]);double lo=0,hi=1;if(Math.Abs(q.Z-p.Z)<1e-12){if(Math.Abs(p.Z)>pad)continue;}else{double first=(-pad-p.Z)/(q.Z-p.Z),last=(pad-p.Z)/(q.Z-p.Z);lo=Math.Max(0,Math.Min(first,last));hi=Math.Min(1,Math.Max(first,last));if(lo>hi)continue;}foreach(double t in new[]{lo,hi}){var v=p+(q-p)*t;if(round)x=Math.Max(x,Math.Sqrt(v.X*v.X+v.Y*v.Y));else{x=Math.Max(x,Math.Abs(v.X));y=Math.Max(y,Math.Abs(v.Y));}}}}
  double depth=Math.Max(2*radius,settings.ConnectionZoneLengthMm/609.6);try{depth=Math.Max(depth,port.EngagementLength);}catch{}
  cached=new SocketRegion(frame,x+pad,y+pad,depth,round);sockets[key]=cached;return cached;
 }
 public bool Contains(Node a,Node b,XYZ point){return Pairs(a,b).Any(p=>p.Item1.Contains(point)&&p.Item2.Contains(point));}
 public List<Solid> Outside(Node a,Node b,Solid intersection,double tolerance){var pieces=new List<Solid>{intersection};foreach(var pair in Pairs(a,b)){var remaining=new List<Solid>();foreach(var piece in pieces){if(pair.Item1.Contains(piece)&&pair.Item2.Contains(piece))continue;remaining.AddRange(SocketRegion.Outside(piece,pair.Item1.Planes.Concat(pair.Item2.Planes),tolerance));}pieces=remaining;if(pieces.Count==0)break;}return pieces;}
 public List<Solid> Intersections(Node a,Node b,Solid sa,Solid sb,Scope scope,double tolerance){Exception failure;try{var intersection=Geometry.Intersect(sa,sb);if(intersection.Volume<=tolerance)return new List<Solid>();var scoped=Geometry.Intersect(intersection,scope.Solid);return scoped.Volume<=tolerance?new List<Solid>():Outside(a,b,scoped,tolerance);}catch(Exception ex){failure=ex;}
  if(Pairs(a,b).Count>0)foreach(bool trimA in new[]{true,false})try{var hits=new List<Solid>();foreach(var part in Outside(a,b,trimA?sa:sb,tolerance)){var intersection=Geometry.Intersect(part,trimA?sb:sa);if(intersection.Volume<=tolerance)continue;intersection=Geometry.Intersect(intersection,scope.Solid);if(intersection.Volume>tolerance)hits.Add(intersection);}return hits;}catch{}
  throw new InvalidOperationException("Не удалось проверить объём вне штатного соединения.",failure);
 }
}
}
