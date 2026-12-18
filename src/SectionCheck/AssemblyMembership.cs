using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace SectionCheck
{
    public static class AssemblyMembership
    {
        public static bool CanOwnInterface(Element element)
        {
            if (element is MEPCurve)
                return true;
            if (!(element is FamilyInstance) || element.Category == null)
                return false;
            return new[]
            {
                BuiltInCategory.OST_PipeFitting,
                BuiltInCategory.OST_PipeAccessory,
                BuiltInCategory.OST_DuctFitting,
                BuiltInCategory.OST_DuctAccessory,
                BuiltInCategory.OST_CableTrayFitting,
            }.Contains((BuiltInCategory)element.Category.Id.IntegerValue);
        }

        public static bool CanContainMepAssembly(Element element)
        {
            if (CanOwnInterface(element))
                return true;
            if (!(element is FamilyInstance) || element.Category == null)
                return false;
            return new[]
            {
                BuiltInCategory.OST_MechanicalEquipment,
                BuiltInCategory.OST_PlumbingFixtures,
                BuiltInCategory.OST_DuctTerminal,
            }.Contains((BuiltInCategory)element.Category.Id.IntegerValue);
        }

        public static Element Root(Element element)
        {
            var seen = new HashSet<int>();
            while (element is FamilyInstance && seen.Add(element.Id.IntegerValue))
            {
                var parent = ((FamilyInstance)element).SuperComponent;
                if (parent == null || !CanContainMepAssembly(parent))
                    break;
                element = parent;
            }
            return element;
        }

        public static string PipingGroup(
            int ownPhysicalPorts,
            IEnumerable<Domain> parentDomains,
            IEnumerable<string> candidateGroups
        )
        {
            var domains = parentDomains.ToArray();
            if (
                ownPhysicalPorts != 0
                || domains.Length == 0
                || domains.Any(d => d != Domain.DomainPiping)
            )
                return null;
            var groups = candidateGroups.Where(g => g != Groups.Unknown).Distinct().ToArray();
            return groups.Length == 1 ? groups[0] : null;
        }
    }
}
