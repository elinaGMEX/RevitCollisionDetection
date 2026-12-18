using System;
using System.Collections.Generic;
using System.Linq;

namespace SectionCheck
{
    public static class SystemPairs
    {
        public static readonly string[] SelectableGroups =
        {
            Groups.Sewer,
            Groups.Water,
            Groups.Trays,
            Groups.Heating,
            Groups.Ducts,
            Groups.Evacuation,
        };

        public static string[] FromGroups(IEnumerable<string> groups)
        {
            var selected = new HashSet<string>(groups.Select(Groups.Normalize));
            return All.Where(p =>
                    p.Split(new[] { " — " }, StringSplitOptions.None).All(selected.Contains)
                )
                .ToArray();
        }

        static readonly string[][] pairs =
        {
            new[] { Groups.Sewer, Groups.Sewer },
            new[] { Groups.Water, Groups.Water },
            new[] { Groups.Water, Groups.Sewer },
            new[] { Groups.Sewer, Groups.Trays },
            new[] { Groups.Sewer, Groups.Ducts },
            new[] { Groups.Water, Groups.Trays },
            new[] { Groups.Water, Groups.Ducts },
            new[] { Groups.Heating, Groups.Heating },
            new[] { Groups.Water, Groups.Heating },
            new[] { Groups.Sewer, Groups.Heating },
            new[] { Groups.Heating, Groups.Trays },
            new[] { Groups.Heating, Groups.Ducts },
            new[] { Groups.Ducts, Groups.Trays },
            new[] { Groups.Trays, Groups.Trays },
            new[] { Groups.Ducts, Groups.Ducts },
        };
        public static readonly string[] All = pairs
            .Concat(
                new[]
                {
                    Groups.Water,
                    Groups.Sewer,
                    Groups.Heating,
                    Groups.Ducts,
                    Groups.Trays,
                }.SelectMany(g => new[] { new[] { g, Groups.Evacuation } })
            )
            .Select(p => p[0] + " — " + p[1])
            .ToArray();

        public static string Group(string a, string b)
        {
            a = Groups.Normalize(a);
            b = Groups.Normalize(b);
            return All.FirstOrDefault(p => p == a + " — " + b || p == b + " — " + a);
        }

        public static string[] Selected(Settings settings)
        {
            var selected = settings.SelectedSystemComparisons ?? settings.EnabledPairs;
            return selected == null ? All.ToArray() : All.Where(selected.Contains).ToArray();
        }

        public static string[] GroupsIn(Settings settings)
        {
            return Selected(settings)
                .SelectMany(p => p.Split(new[] { " — " }, StringSplitOptions.None))
                .Distinct()
                .ToArray();
        }

        public static bool SameSelection(string[] a, string[] b)
        {
            return (a ?? All)
                .OrderBy(s => s, StringComparer.Ordinal)
                .SequenceEqual((b ?? All).OrderBy(s => s, StringComparer.Ordinal));
        }
    }

    public static class Specialists
    {
        public static readonly string[] Names = { "Все", "ВК", "ОВ", "ЭО" };

        public static bool Includes(Issue issue, string specialist)
        {
            if (specialist == "Все")
                return true;
            return new[]
            {
                issue.A == null ? null : issue.A.Group,
                issue.B == null ? null : issue.B.Group,
            }
                .Select(Groups.Normalize)
                .Any(g =>
                    specialist == "ВК" ? (g == Groups.Water || g == Groups.Sewer)
                    : specialist == "ОВ" ? (g == Groups.Heating || g == Groups.Ducts)
                    : specialist == "ЭО" && g == Groups.Trays
                );
        }
    }
}
