using System;
using System.Linq;
using System.Text.RegularExpressions;
using SectionCheck;

class PlanSelectionTests
{
    static int count;

    static void Check(bool value, string name)
    {
        count++;
        if (!value)
            throw new Exception(name);
    }

    static PlanChoice Plan(string name, bool inside = true)
    {
        return new PlanChoice
        {
            Name = name,
            Key = name,
            CanShowPoint = inside,
            IsBasement = true,
            IsSummary = Regex.IsMatch(name, PlanSelection.SummaryPattern, RegexOptions.IgnoreCase),
        };
    }

    static void Main()
    {
        var summary = Plan("Сводный план подвала");
        var general = Plan("Общий план подвала");
        general.IsOpen = general.IsActive = true;
        Check(
            PlanSelection.ForNavigation(new[] { general, summary }, null, null).Single() == summary,
            "Closed summary beats active open general plan"
        );
        Check(
            PlanSelection.Opened(new[] { general }) == null,
            "General open plan is not a summary"
        );
        Check(
            !general.IsSummary && !Plan("План общего расположения").IsSummary,
            "Drafting names do not imply summary"
        );
        Check(
            PlanSelection.ForNavigation(new[] { general }, null, null).Count == 0,
            "Single general plan is not an implicit fallback"
        );
        Check(
            PlanSelection.ForNavigation(new[] { general, summary }, general.Key, null).Single()
                == general,
            "Explicit user choice is remembered"
        );
        Check(
            PlanSelection.ForNavigation(new[] { general, summary }, "deleted", null).Single()
                == summary,
            "Deleted preference cannot force a general fallback"
        );
        Check(
            PlanSelection.ForNavigation(new[] { general, summary }, null, summary.Name).Single()
                == summary,
            "Configured summary supported"
        );
        var outside = Plan("Сводный план", false);
        Check(
            PlanSelection.ForNavigation(new[] { outside }, outside.Key, null).Count == 0,
            "Crop excluding collision rejected"
        );
        var other = Plan("Сводный план другого этажа");
        other.IsBasement = false;
        Check(
            PlanSelection.ForNavigation(new[] { other }, other.Key, null).Count == 0,
            "Other floor rejected"
        );
        var fourth = Plan("04_Этаж(+10,200)");
        Check(
            PlanSelection.ForNavigation(new[] { fourth }, null, null).Count == 0,
            "Bare level name requires explicit summary assignment"
        );
        Check(
            PlanSelection.ForNavigation(new[] { fourth }, fourth.Key, null).Single() == fourth,
            "Assigned fourth floor plan opens automatically"
        );
        summary.IsOpen = true;
        Check(
            PlanSelection.Opened(new[] { general, summary }) == summary,
            "Opened actual summary remains usable"
        );
        Check(
            PlanSelection.IsSummaryView(
                "-01_Подвал(-3,050)(1)",
                "#Сводный",
                PlanSelection.SummaryPattern
            ),
            "Browser project section identifies actual unnamed coordination plan"
        );
        Check(
            !PlanSelection.IsSummaryView(
                "ЗС-01 Отверстия",
                "#Отверстия",
                PlanSelection.SummaryPattern
            ),
            "A shared view type does not make an opening plan a coordination plan"
        );
        Check(
            PlanSelection.IsWholeFloorName("-01_Подвал(-3,050)(1)", "-01_Подвал(-3,050)"),
            "Duplicated whole-floor name is recognized"
        );
        var whole = Plan("-01_Подвал(-3,050)(1)");
        whole.IsSummary = true;
        whole.IsWholeFloorSummary = true;
        var detail = Plan("Сводный дренажные приямки");
        Check(
            PlanSelection.ForNavigation(new[] { detail, whole }, null, null).Single() == whole,
            "Whole-floor coordination preferred over specialized detail"
        );
        Console.WriteLine("PASS: " + count + " summary navigation checks");
    }
}
