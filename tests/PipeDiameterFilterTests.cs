using System;
using SectionCheck;

class PipeDiameterFilterTests
{
    static int checks;

    static void Check(bool v, string m)
    {
        checks++;
        if (!v)
            throw new Exception(m);
    }

    static void Main()
    {
        foreach (
            string system in new[] { "ХВС", "ГВС", "Отопление", "Канализация", "Пожаротушение" }
        )
        foreach (
            string maker in new[] { "REHAU", "VALTEC", "Geberit", "Ostendorf", "Без производителя" }
        )
        foreach (string label in new[] { "DN50", "ДН50", "Дн50", "Ду50", "ДУ 50", "50 мм" })
        foreach (double diameter in new[] { 32.0, 40.0, 49.999, 50.0, 50.00000001, 63.0, 65.0 })
        foreach (bool swap in new[] { false, true })
        {
            var pipe = new ElementInfo
            {
                Name = maker + " " + label,
                System = system,
                PipeDiameterMm = diameter,
            };
            var other = new ElementInfo { Name = "Стена" };
            var issue = new Issue { A = swap ? other : pipe, B = swap ? pipe : other };
            Check(
                PipeDiameterFilter.Matches(issue, 50) == (diameter >= 50),
                maker + " " + label + " " + system + " " + diameter
            );
            Check(PipeDiameterFilter.Matches(issue, null), "Disabled");
        }
        Check(
            !PipeDiameterFilter.Matches(
                new Issue
                {
                    A = new ElementInfo { PipeDiameterMm = 50 },
                    B = new ElementInfo { PipeDiameterMm = 40 },
                },
                50
            ),
            "DN50 versus DN40 hidden"
        );
        Check(
            PipeDiameterFilter.Matches(
                new Issue
                {
                    A = new ElementInfo { PipeDiameterMm = 50 },
                    B = new ElementInfo { PipeDiameterMm = 50 },
                },
                50
            ),
            "DN50 versus DN50 visible"
        );
        Check(
            PipeDiameterFilter.Matches(
                new Issue
                {
                    A = new ElementInfo { Name = "DN50" },
                    B = null,
                },
                50
            ),
            "Unknown diameter preserved"
        );
        Check(
            PipeDiameterFilter.Matches(
                new Issue
                {
                    A = new ElementInfo { Name = "Стена" },
                    B = new ElementInfo { Name = "Воздуховод" },
                },
                50
            ),
            "Other elements preserved"
        );
        foreach (int selected in PipeDiameterFilter.Diameters)
        {
            var fitting = new ElementInfo
            {
                Name = "Переход",
                PipeConnectorDiametersMm = new[] { (double)selected, 1200.0 },
            };
            Check(
                PipeDiameterFilter.Matches(new Issue { A = fitting }, selected),
                "Fitting selected diameter"
            );
            Check(
                PipeDiameterFilter.Matches(new Issue { B = fitting }, selected),
                "Fitting second side"
            );
            Check(
                !PipeDiameterFilter.Matches(new Issue { A = fitting }, 1201),
                "Fitting below threshold"
            );
            Check(
                PipeDiameterFilter.Matches(new Issue { A = fitting }, null),
                "Disabled fitting filter"
            );
        }
        Console.WriteLine("PASS: " + checks + " checks");
    }
}
