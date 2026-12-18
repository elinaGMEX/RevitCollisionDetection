using System;
using System.Collections.Generic;
using System.Linq;

namespace SectionCheck
{
    public static class SectionSelection
    {
        public static List<string> Resolve(
            string current,
            IEnumerable<string> added,
            IEnumerable<string> available
        )
        {
            current = (current ?? "").Trim();
            return SectionCatalog
                .Sort(
                    (current == "Все секции" ? available : added.Concat(new[] { current }))
                        .Where(v => !String.IsNullOrWhiteSpace(v))
                        .Select(v => v.Trim())
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                )
                .ToList();
        }
    }
}
