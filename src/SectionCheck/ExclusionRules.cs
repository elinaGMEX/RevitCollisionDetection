using System;
using System.Collections.Generic;
using System.Linq;

namespace SectionCheck
{
    // Exclusions are a user decision about stable element identities, not a geometry certificate.
    public static class ExclusionRules
    {
        public static bool PairMatches(
            Exclusion exclusion,
            string model,
            string first,
            string second
        )
        {
            return exclusion != null
                && !String.IsNullOrEmpty(model)
                && exclusion.Model == model
                && !String.IsNullOrEmpty(first)
                && !String.IsNullOrEmpty(second)
                && !String.IsNullOrEmpty(exclusion.A)
                && !String.IsNullOrEmpty(exclusion.B)
                && Identity.Pair(exclusion.A, exclusion.B) == Identity.Pair(first, second);
        }

        public static bool InScope(Exclusion exclusion, string model, string section)
        {
            return exclusion != null
                && !String.IsNullOrEmpty(model)
                && exclusion.Model == model
                && !String.IsNullOrEmpty(exclusion.A)
                && !String.IsNullOrEmpty(exclusion.B)
                && (String.IsNullOrEmpty(exclusion.Section) || exclusion.Section == section);
        }

        public static HashSet<string> Pairs(
            IEnumerable<Exclusion> exclusions,
            string model,
            string section
        )
        {
            return new HashSet<string>(
                exclusions
                    .Where(e => InScope(e, model, section))
                    .Select(e => Identity.Pair(e.A, e.B))
            );
        }
    }
}
