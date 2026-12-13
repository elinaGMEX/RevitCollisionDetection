using System;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
namespace SectionCheck {
internal static class CheckSignature {
 public static string For(Settings settings){var value=Json.Write(new{Pairs=SystemPairs.Selected(settings),settings.CheckInsulation,settings.MinimumClearanceMm,settings.LocalJointMaxHops,settings.LocalJointMaxDiameters,settings.UseGridSectionBounds,settings.SectionNumberAfterSlash,settings.SectionGridNamePattern,settings.CheckPhaseName,settings.Scopes,settings.GridBoundaryRules,Zones=settings.ZoneFamilies.OrderBy(z=>z.Family).ThenBy(z=>z.Type).ThenBy(z=>z.Group).ToArray()});using(var hash=SHA256.Create())return "Coordination-"+typeof(Engine).Assembly.GetName().Version+"-"+BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-","");}
}
}
