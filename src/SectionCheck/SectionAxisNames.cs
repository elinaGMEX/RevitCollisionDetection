using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace SectionCheck
{
    public static class SectionAxisNames
    {
        public static string Number(string name, Settings settings)
        {
            name = String.Concat(
                (name ?? "").Where(c =>
                    !Char.IsWhiteSpace(c)
                    && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.Format
                )
            );
            var pattern = settings.SectionNumberAfterSlash
                ? @"^(?![СCS][0-9]+/)[^/]+/(?<section>[0-9]+)[сcs]?$"
                : settings.SectionGridNamePattern.Replace(
                    "{section}",
                    @"(?<section>[0-9]+[а-яa-z]?(?:[-.][0-9]+)?)"
                );
            var match = Regex.Match(name, pattern, RegexOptions.IgnoreCase);
            return match.Success ? match.Groups["section"].Value : null;
        }
    }
}
