using System;

namespace SectionCheck
{
    public static class FloorHeights
    {
        public static double? Upper(
            double minimum,
            double? nextLevel,
            bool basement,
            double ceilingOffsetMm
        )
        {
            if (!nextLevel.HasValue)
                return null;
            double maximum = nextLevel.Value - (basement ? ceilingOffsetMm : 0);
            if (maximum <= minimum)
                throw new InvalidOperationException(
                    "Верхняя граница этажа ниже его уровня. Проверьте отметки уровней и отступ до низа перекрытия подвала."
                );
            return maximum;
        }

        public static double[] ClipManual(double minimum, double maximum, FloorChoice floor)
        {
            if (floor.IsBasement)
            {
                if (!floor.MaxZMm.HasValue)
                    throw new InvalidOperationException(
                        "Для подвала не определена верхняя граница по низу перекрытия."
                    );
                minimum = Math.Max(minimum, floor.MinZMm);
                maximum = Math.Min(maximum, floor.MaxZMm.Value);
            }
            if (maximum <= minimum)
                throw new InvalidOperationException(
                    "Заданный контур не пересекает диапазон высот выбранного этажа."
                );
            return new[] { minimum, maximum };
        }
    }
}
