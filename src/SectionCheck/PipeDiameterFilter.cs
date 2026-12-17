using System;
namespace SectionCheck {
public static class PipeDiameterFilter {
 public static bool Matches(Issue issue,bool enabled){return !enabled||issue==null||(!BelowThreshold(issue.A)&&!BelowThreshold(issue.B));}
 static bool BelowThreshold(ElementInfo element){return element!=null&&element.PipeDiameterMm.HasValue&&element.PipeDiameterMm.Value>0&&element.PipeDiameterMm.Value<50.0-0.000001;}
}
}
