using System;

namespace SectionCheck
{
    public static class PipeDiameterFilter
    {
        public static readonly int[] Diameters =
        {
            6,
            8,
            10,
            15,
            20,
            25,
            32,
            40,
            50,
            63,
            65,
            75,
            80,
            90,
            100,
            110,
            125,
            150,
            160,
            200,
            250,
            300,
            350,
            400,
            450,
            500,
            600,
            800,
            1000,
        };

        public static bool Matches(Issue issue, double? minimumDiameterMm)
        {
            return !minimumDiameterMm.HasValue
                || issue == null
                || (
                    !BelowThreshold(issue.A, minimumDiameterMm.Value)
                    && !BelowThreshold(issue.B, minimumDiameterMm.Value)
                );
        }

        static bool BelowThreshold(ElementInfo element, double diameter)
        {
            if (element == null || diameter <= 0)
                return false;
            double largest = 0;
            if (element.PipeDiameterMm.HasValue)
                largest = ValidMaximum(largest, element.PipeDiameterMm.Value);
            if (element.PipeConnectorDiametersMm != null)
                foreach (double value in element.PipeConnectorDiametersMm)
                    largest = ValidMaximum(largest, value);
            return largest > 0 && largest < diameter - 0.000001;
        }

        static double ValidMaximum(double current, double value)
        {
            return value > current && !Double.IsInfinity(value) ? value : current;
        }
    }
}
