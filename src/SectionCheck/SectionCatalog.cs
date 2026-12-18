using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;

namespace SectionCheck
{
    internal static class SectionCatalog
    {
        internal static readonly Regex NamedSection = new Regex(
            @"(?:секция|секции|section|секц\.)\s*№?\s*([0-9]+[а-яa-z]?(?:[-.][0-9]+)?)",
            RegexOptions.IgnoreCase
        );

        public static string[] Collect(Document host, Settings settings)
        {
            return CollectCore(host, settings, true);
        }

        public static string[] CollectForStartup(Document host, Settings settings)
        {
            return CollectCore(host, settings, false);
        }

        static string[] CollectCore(Document host, Settings settings, bool includeElementParameters)
        {
            var values = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var model = Identity.Model(host);
            foreach (var scope in settings.Scopes.Where(s => s.Model == model))
                Add(values, scope.Section);
            foreach (
                var rule in settings.GridBoundaryRules.Where(r =>
                    String.IsNullOrEmpty(r.Model) || r.Model == model
                )
            )
                Add(values, rule.Section);
            var contexts = Links.Collect(host, new CheckReport(), settings);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<Parameter> read = p =>
            {
                if (p == null)
                    return;
                string text =
                    p.StorageType == StorageType.String ? p.AsString()
                    : p.StorageType == StorageType.Integer ? p.AsInteger().ToString()
                    : null;
                if (!String.IsNullOrWhiteSpace(text) && seen.Add(text.Trim()))
                    Add(values, text);
            };
            foreach (var doc in contexts.Select(c => c.Doc).Distinct())
            {
                var names = new HashSet<string>(settings.SectionParameters);
                var parameters = includeElementParameters
                    ? new FilteredElementCollector(doc)
                        .OfClass(typeof(ParameterElement))
                        .Cast<ParameterElement>()
                        .Where(p => names.Contains(p.Name))
                        .ToArray()
                    : new ParameterElement[0];
                var definitions = parameters.Select(p => p.GetDefinition()).ToArray();
                var semanticIds = new HashSet<int>();
                var semantic = new ElementMulticategoryFilter(
                    new[]
                    {
                        BuiltInCategory.OST_Rooms,
                        BuiltInCategory.OST_MEPSpaces,
                        BuiltInCategory.OST_VolumeOfInterest,
                        BuiltInCategory.OST_Grids,
                    }
                );
                foreach (
                    var element in new FilteredElementCollector(doc)
                        .WhereElementIsNotElementType()
                        .WherePasses(semantic)
                )
                {
                    semanticIds.Add(element.Id.IntegerValue);
                    foreach (var name in settings.SectionParameters)
                        read(element.LookupParameter(name));
                    if (
                        element.Category != null
                        && element.Category.Id.IntegerValue
                            == (int)BuiltInCategory.OST_VolumeOfInterest
                    )
                        foreach (Match match in NamedSection.Matches(element.Name))
                            Add(values, match.Groups[1].Value);
                    if (element is Grid)
                    {
                        var number = SectionAxisNames.Number(element.Name, settings);
                        if (number != null)
                            Add(values, number);
                    }
                }
                if (parameters.Length == 0)
                    continue;
                var filters = parameters
                    .Select(p =>
                        (ElementFilter)
                            new ElementParameterFilter(
                                ParameterFilterRuleFactory.CreateHasValueParameterRule(p.Id)
                            )
                    )
                    .ToList();
                foreach (
                    var element in new FilteredElementCollector(doc)
                        .WhereElementIsNotElementType()
                        .WherePasses(new LogicalOrFilter(filters))
                )
                {
                    if (semanticIds.Contains(element.Id.IntegerValue))
                        continue;
                    foreach (var definition in definitions)
                        read(element.get_Parameter(definition));
                }
            }
            return Sort(values);
        }

        internal static void Add(HashSet<string> values, string text)
        {
            if (String.IsNullOrWhiteSpace(text))
                return;
            text = text.Trim();
            var match = NamedSection.Match(text);
            if (match.Success)
                text = match.Groups[1].Value;
            if (Regex.IsMatch(text, @"^[0-9]+[а-яa-z]?(?:[-.][0-9]+)?$", RegexOptions.IgnoreCase))
                values.Add(text);
        }

        internal static string[] Sort(IEnumerable<string> values)
        {
            return values
                .OrderBy(
                    v => Regex.Replace(v, @"\d+", m => m.Value.PadLeft(12, '0')),
                    StringComparer.OrdinalIgnoreCase
                )
                .ToArray();
        }
    }
}
