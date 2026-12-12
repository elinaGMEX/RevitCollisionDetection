using System;
using System.Collections.Generic;
using System.Linq;
namespace SectionCheck {
internal class PlanChoice {
 public string Key,Name;
 public bool IsBasement,CanShowPoint,IsOpen,IsActive,IsSummary,MatchesSection;
}
internal static class PlanSelection {
 public static PlanChoice Opened(IEnumerable<PlanChoice> plans) {
  return plans.Where(p=>p.IsBasement&&p.CanShowPoint&&p.IsOpen)
   .OrderByDescending(p=>p.IsActive).ThenByDescending(p=>p.MatchesSection)
   .ThenByDescending(p=>p.IsSummary).ThenBy(p=>p.Name,StringComparer.OrdinalIgnoreCase).FirstOrDefault();
 }
 public static List<PlanChoice> Summaries(IEnumerable<PlanChoice> plans,string configuredName) {
  var available=plans.Where(p=>p.IsBasement&&p.CanShowPoint);
  if(!String.IsNullOrWhiteSpace(configuredName))return available.Where(p=>String.Equals(p.Name,configuredName,StringComparison.OrdinalIgnoreCase)).ToList();
  return available.Where(p=>p.IsSummary).OrderByDescending(p=>p.MatchesSection).ThenBy(p=>p.Name,StringComparer.OrdinalIgnoreCase).ToList();
 }
}
}
