using System;
using System.IO;
using System.Linq;

namespace SectionCheck
{
    internal static class Validation
    {
        public static void Finite(double value, string name)
        {
            if (Double.IsNaN(value) || Double.IsInfinity(value))
                throw new InvalidDataException(
                    "Настройка «" + name + "» должна быть конечным числом."
                );
        }

        public static void Settings(Settings s)
        {
            if (s != null && s.SchemaVersion != 1)
                throw new InvalidDataException("Не поддерживается версия схемы конфигурации.");
            if (s == null)
                throw new InvalidDataException("Конфигурация пуста.");
            foreach (
                var field in typeof(Settings).GetFields().Where(f => f.FieldType == typeof(double))
            )
                Finite((double)field.GetValue(s), field.Name);
            if (
                s.Scopes == null
                || s.GridBoundaryRules == null
                || s.ZoneFamilies == null
                || s.CollisionNotes == null
                || s.Exclusions == null
                || s.StandardMountings == null
                || s.RequiredGroups == null
                || s.SectionParameters == null
                || s.HostPipeParameters == null
                || s.SelectedLevelKeys == null
                || s.ExpectedLinks == null
            )
                throw new InvalidDataException("Списки конфигурации не могут быть null.");
            if (s.ExpectedLinks.Any(String.IsNullOrWhiteSpace))
                throw new InvalidDataException("Имя обязательной модели не может быть пустым.");
            if (s.BasementCeilingOffsetMm < 0 || s.BasementCeilingOffsetMm > 3000)
                throw new InvalidDataException(
                    "Отступ до низа перекрытия подвала должен быть от 0 до 3000 мм."
                );
            if (
                s.SourceRoleFiles == null
                || s.SourceRoleFiles.Any(p =>
                    !RequiredSources.Roles.Contains(p.Key) || p.Value == null
                )
            )
                throw new InvalidDataException("Некорректный состав разделов исходных моделей.");
            if (
                s.SummaryPlans == null
                || s.SummaryPlans.Any(p =>
                    String.IsNullOrWhiteSpace(p.Key) || String.IsNullOrWhiteSpace(p.Value)
                )
            )
                throw new InvalidDataException("Некорректное назначение сводных планов.");
            if (
                s.ExclusionReasonsHistory == null
                || s.ExclusionReasonsHistory.Any(r =>
                    String.IsNullOrWhiteSpace(r) || r.Length > 2000
                )
            )
                throw new InvalidDataException("Некорректная история причин исключений.");
            if (
                s.SelectedSystemComparisons != null
                && s.SelectedSystemComparisons.Any(p => p == null || !SystemPairs.All.Contains(p))
            )
                throw new InvalidDataException("Неизвестное сравнение инженерных систем.");
            if (
                s.ModelComparisons != null
                && (
                    s.ModelComparisons.Any(p =>
                        p == null
                        || String.IsNullOrWhiteSpace(p.FirstKey)
                        || String.IsNullOrWhiteSpace(p.SecondKey)
                        || String.IsNullOrWhiteSpace(p.FirstLabel)
                        || String.IsNullOrWhiteSpace(p.SecondLabel)
                    )
                    || s.ModelComparisons.GroupBy(p =>
                            ComparisonSelection.Key(p.FirstKey, p.SecondKey)
                        )
                        .Any(g => g.Count() > 1)
                )
            )
                throw new InvalidDataException("Некорректный или повторяющийся выбор пар связей.");
            if (s.TrayJointProfiles == null)
                throw new InvalidDataException("Список профилей посадки не может быть null.");
            foreach (var profile in s.TrayJointProfiles)
            {
                if (
                    profile == null
                    || String.IsNullOrWhiteSpace(profile.Key)
                    || String.IsNullOrWhiteSpace(profile.GeometryHash)
                    || String.IsNullOrWhiteSpace(profile.Evidence)
                    || profile.Ports == null
                    || profile.Ports.Count == 0
                )
                    throw new InvalidDataException("Неполный профиль посадки лотка.");
                foreach (var port in profile.Ports)
                {
                    if (
                        port == null
                        || String.IsNullOrWhiteSpace(port.PortKey)
                        || port.MinMm == null
                        || port.MaxMm == null
                        || port.Alignment == null
                        || port.MinMm.Length != 3
                        || port.MaxMm.Length != 3
                        || port.Alignment.Length != 3
                    )
                        throw new InvalidDataException("Неполное описание порта профиля посадки.");
                    for (int i = 0; i < 3; i++)
                    {
                        Finite(port.MinMm[i], "TrayJointProfile.MinMm");
                        Finite(port.MaxMm[i], "TrayJointProfile.MaxMm");
                        Finite(port.Alignment[i], "TrayJointProfile.Alignment");
                        if (
                            port.MaxMm[i] <= port.MinMm[i]
                            || Math.Abs(port.Alignment[i]) > 1.000001
                            || Math.Max(Math.Abs(port.MinMm[i]), Math.Abs(port.MaxMm[i])) > 5000
                        )
                            throw new InvalidDataException("Некорректные границы профиля посадки.");
                    }
                }
            }
            foreach (var scope in s.Scopes)
            {
                if (
                    scope == null
                    || scope.PolygonMm == null
                    || scope.PolygonMm.Length < 3
                    || scope.PolygonMm.Any(p => p == null || (p.Length != 2 && p.Length != 3))
                )
                    throw new InvalidDataException(
                        "Контур должен содержать минимум три точки X;Y."
                    );
                Finite(scope.MinZMm, "MinZMm");
                Finite(scope.MaxZMm, "MaxZMm");
                foreach (var point in scope.PolygonMm)
                foreach (var v in point)
                    Finite(v, "PolygonMm");
                if (scope.MaxZMm <= scope.MinZMm)
                    throw new InvalidDataException("Верх контура должен быть выше низа.");
            }
            if (
                s.RequiredGroups.Any(g => g == null)
                || s.ZoneFamilies.Any(r => r == null)
                || s.GridBoundaryRules.Any(r => r == null)
                || s.Exclusions.Any(r => r == null)
                || s.CollisionNotes.Any(r => r == null)
                || s.StandardMountings.Any(r => r == null)
                || s.EnabledPairs != null && s.EnabledPairs.Any(p => p == null)
            )
                throw new InvalidDataException("В конфигурации обнаружена пустая запись.");
            if (
                s.ZoneFamilies.Any(r =>
                    String.IsNullOrWhiteSpace(r.Family) || !ZoneVolumes.Names.Contains(r.Group)
                )
            )
                throw new InvalidDataException("Некорректное назначение семейства свободной зоны.");
            if (s.CollisionNotes.Any(n => !SectionCheck.CollisionNotes.Statuses.Contains(n.Status)))
                throw new InvalidDataException("Неизвестный рабочий статус коллизии.");
            if (String.IsNullOrWhiteSpace(s.SectionGridNamePattern))
                throw new InvalidDataException("Не задан шаблон секционных осей.");
            if (
                s.VolumeToleranceMm3 <= 0
                || s.ContactToleranceMm < 0
                || s.ConnectionZoneLengthMm < 0
                || s.GridAgreementToleranceMm <= 0
                || s.MountingAxisToleranceMm < 0
                || s.VisualizationZoomHalfSizeMm <= 0
                || s.MinimumClearanceMm < 0
                || s.MinimumClearanceMm > 5000
                || s.LocalJointMaxHops < 1
                || s.LocalJointMaxHops > 8
                || s.LocalJointMaxDiameters <= 0
                || s.LocalJointMaxDiameters > 4
                || s.MaxRunSeconds < 1
            )
                throw new InvalidDataException("Недопустимый диапазон настроек проверки.");
        }

        public static bool SamePolygon(double[][] a, double[][] b)
        {
            if (a == null || b == null || a.Length != b.Length || a.Length < 3)
                return false;
            for (int offset = 0; offset < b.Length; offset++)
                foreach (int direction in new[] { 1, -1 })
                {
                    bool same = true;
                    for (int i = 0; i < a.Length; i++)
                    {
                        int j = (offset + direction * i + b.Length) % b.Length;
                        if (
                            a[i] == null
                            || b[j] == null
                            || a[i].Length < 2
                            || b[j].Length < 2
                            || a[i]
                                .Take(2)
                                .Concat(b[j].Take(2))
                                .Any(v => Double.IsNaN(v) || Double.IsInfinity(v))
                            || Math.Abs(a[i][0] - b[j][0]) > 0.001
                            || Math.Abs(a[i][1] - b[j][1]) > 0.001
                        )
                        {
                            same = false;
                            break;
                        }
                    }
                    if (same)
                        return true;
                }
            return false;
        }
    }
}
