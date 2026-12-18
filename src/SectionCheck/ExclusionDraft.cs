using System;
using System.Collections.Generic;
using System.Linq;

namespace SectionCheck
{
    // A three-way merge prevents an open window from overwriting a colleague's decisions.
    public sealed class ExclusionDraft
    {
        readonly Dictionary<string, Exclusion> baseline,
            desired;

        static Dictionary<string, Exclusion> Index(IEnumerable<Exclusion> pairs)
        {
            return pairs
                .GroupBy(ProjectExclusionData.Key)
                .ToDictionary(g => g.Key, g => Json.Read<Exclusion>(Json.Write(g.First())));
        }

        public ExclusionDraft(IEnumerable<Exclusion> pairs)
        {
            baseline = Index(pairs);
            desired = Index(pairs);
        }

        static bool Same(Exclusion a, Exclusion b)
        {
            return Json.Write(a) == Json.Write(b);
        }

        IEnumerable<string> Changed
        {
            get
            {
                return baseline
                    .Keys.Union(desired.Keys)
                    .Where(k => !Same(Value(baseline, k), Value(desired, k)));
            }
        }

        static Exclusion Value(Dictionary<string, Exclusion> values, string key)
        {
            Exclusion value;
            return values.TryGetValue(key, out value) ? value : null;
        }

        public bool Dirty
        {
            get { return Changed.Any(); }
        }
        public int Count
        {
            get { return Changed.Count(); }
        }

        public void Stage(IEnumerable<Exclusion> pairs)
        {
            var next = Index(pairs);
            desired.Clear();
            foreach (var pair in next)
                desired.Add(pair.Key, pair.Value);
        }

        public List<Exclusion> Merge(IEnumerable<Exclusion> latest, bool checkConflicts)
        {
            var current = Index(latest);
            foreach (string key in Changed)
            {
                var before = Value(baseline, key);
                var after = Value(desired, key);
                var now = Value(current, key);
                if (checkConflicts && !Same(now, before) && !Same(now, after))
                    throw new InvalidOperationException(
                        "Эта пара изменена другим пользователем. Изменения окна сохранены в памяти. Обновите данные и согласуйте исключение перед повторным сохранением."
                    );
                if (after == null)
                    current.Remove(key);
                else
                    current[key] = Json.Read<Exclusion>(Json.Write(after));
            }
            return current.Values.ToList();
        }
    }

    public static class ElementPresentation
    {
        public static string SystemLabel(ElementInfo element)
        {
            return element == null || String.IsNullOrWhiteSpace(element.System)
                ? "Система не назначена"
                : "Система: " + element.System.Trim();
        }

        public static string Cell(ElementInfo element)
        {
            return element == null
                ? "—"
                : "ID " + element.Id + Environment.NewLine + SystemLabel(element);
        }
    }
}
