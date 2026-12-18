using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace SectionCheck
{
    internal static class CanonicalJson
    {
        public static string Write(object value)
        {
            return Node(Json.Read<object>(Json.Write(value)));
        }

        static string Node(object value)
        {
            var map = value as IDictionary<string, object>;
            if (map != null)
                return "{"
                    + String.Join(
                        ",",
                        map.Keys.OrderBy(k => k, StringComparer.Ordinal)
                            .Select(k => Json.Write(k) + ":" + Node(map[k]))
                    )
                    + "}";
            if (value is string || value == null)
                return Json.Write(value);
            var list = value as IEnumerable;
            if (list != null)
                return "[" + String.Join(",", list.Cast<object>().Select(Node)) + "]";
            return Json.Write(value);
        }
    }
}
