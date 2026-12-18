using System;

namespace SectionCheck
{
    internal static class IssueCategories
    {
        public static readonly string[] Names =
        {
            "Канализация — канализация",
            "Лотки ЭО — канализация",
            "Воздуховоды — канализация",
            "Воздуховоды — лотки ЭО",
            "Водопровод со всеми системами",
            "Отопление со всеми системами",
            "Лотки ЭО — лотки ЭО",
            "Воздуховоды — воздуховоды",
            "Пути эвакуации",
            "Прочее",
        };

        public static int Index(Issue issue)
        {
            var a = issue.A == null ? Groups.Unknown : Groups.Normalize(issue.A.Group);
            var b = issue.B == null ? Groups.Unknown : Groups.Normalize(issue.B.Group);
            if (ZoneVolumes.IsZone(a) || ZoneVolumes.IsZone(b))
                return 8;
            if (a == Groups.Trays && b == Groups.Trays)
                return 6;
            if (a == Groups.Ducts && b == Groups.Ducts)
                return 7;
            if (a == Groups.Heating || b == Groups.Heating)
                return 5;
            if (Pair(a, b, Groups.Sewer, Groups.Ducts))
                return 2;
            if (Pair(a, b, Groups.Sewer, Groups.Trays))
                return 1;
            if (a == Groups.Water || b == Groups.Water)
                return 4;
            if (a == Groups.Sewer && b == Groups.Sewer)
                return 0;
            if (Pair(a, b, Groups.Ducts, Groups.Trays))
                return 3;
            return 9;
        }

        static bool Pair(string a, string b, string x, string y)
        {
            return a == x && b == y || a == y && b == x;
        }
    }
}
