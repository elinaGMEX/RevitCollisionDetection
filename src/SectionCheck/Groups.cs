using System;
using System.Linq;

namespace SectionCheck
{
    internal static class Groups
    {
        public const string Water = "Водопровод",
            Sewer = "Канализация",
            Ducts = "Воздуховоды",
            Trays = "Кабельные лотки",
            Heating = "Отопление",
            Evacuation = "Пути эвакуации",
            DoorZone = "Зоны открывания дверей",
            ServiceZone = "Зоны обслуживания",
            Unknown = "Не определено";

        public static string Normalize(string group)
        {
            switch (group)
            {
                case "В":
                    return Water;
                case "К":
                    return Sewer;
                case "ОВ":
                    return Ducts;
                case "ЭО":
                    return Trays;
                case "?":
                    return Unknown;
                default:
                    return group;
            }
        }

        public static string Piping(string classification)
        {
            switch (classification)
            {
                case "DomesticColdWater":
                case "DomesticHotWater":
                    return Water;
                case "Sanitary":
                case "Storm":
                    return Sewer;
                case "SupplyHydronic":
                case "ReturnHydronic":
                case "HydronicSupply":
                case "HydronicReturn":
                    return Heating;
                default:
                    return Unknown;
            }
        }

        public static string Responsible(string a, string b)
        {
            Func<string, string> section = g =>
                g == Water || g == Sewer ? "Водоснабжение и канализация"
                : g == Heating ? "Отопление"
                : g == Ducts ? "Вентиляция"
                : g == Trays ? "Электроснабжение"
                : "Требуется определить раздел";
            return String.Join(" + ", new[] { section(a), section(b) }.Distinct());
        }
    }
}
