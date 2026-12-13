using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
namespace SectionCheck {
// Convex calculation region. It never substitutes for the intersection of real element solids.
internal sealed class SocketRegion {
 readonly Transform frame;readonly List<Plane> planes=new List<Plane>();
 public IEnumerable<Plane> Planes{get{return planes;}}
 public SocketRegion(Transform transform,double x,double y,double depth,bool round){frame=transform;
  if(round){for(int i=0;i<32;i++){double angle=i*Math.PI/16;var axis=frame.BasisX*Math.Cos(angle)+frame.BasisY*Math.Sin(angle);planes.Add(Plane.CreateByNormalAndOrigin(-axis,frame.Origin+axis*x));}}
  else foreach(var pair in new[]{Tuple.Create(frame.BasisX,x),Tuple.Create(frame.BasisY,y)}){planes.Add(Plane.CreateByNormalAndOrigin(-pair.Item1,frame.Origin+pair.Item1*pair.Item2));planes.Add(Plane.CreateByNormalAndOrigin(pair.Item1,frame.Origin-pair.Item1*pair.Item2));}
  planes.Add(Plane.CreateByNormalAndOrigin(-frame.BasisZ,frame.Origin+frame.BasisZ*depth));planes.Add(Plane.CreateByNormalAndOrigin(frame.BasisZ,frame.Origin-frame.BasisZ*depth));
 }
 public bool Contains(XYZ point){return planes.All(p=>(point-p.Origin).DotProduct(p.Normal)>=-1e-10);}
 public bool Contains(Solid solid){var local=SolidUtils.CreateTransformed(solid,frame.Inverse);return Geometry.Corners(local.GetBoundingBox()).All(p=>Contains(frame.OfPoint(p)));}
 public static List<Solid> Outside(Solid solid,IEnumerable<Plane> region,double tolerance){var result=new List<Solid>();var inside=solid;
  foreach(var plane in region){var distances=Geometry.Corners(inside.GetBoundingBox()).Select(p=>(p-plane.Origin).DotProduct(plane.Normal)).ToArray();if(distances.Min()>=-1e-10)continue;if(distances.Max()<=0){result.Add(inside);return result;}
   var outside=BooleanOperationsUtils.CutWithHalfSpace(inside,Plane.CreateByNormalAndOrigin(-plane.Normal,plane.Origin));if(outside!=null&&outside.Volume>tolerance)result.Add(outside);
   inside=BooleanOperationsUtils.CutWithHalfSpace(inside,plane);if(inside==null||inside.Volume<=tolerance)return result;
  }return result;
 }
}
}
