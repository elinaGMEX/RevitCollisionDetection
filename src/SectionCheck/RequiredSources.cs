using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SectionCheck
{
    public sealed class ModelSource
    {
        public string Key,
            File,
            State;
        public bool Loaded,
            Included,
            IsHost;
        public bool Available
        {
            get { return Loaded && Included; }
        }

        public override string ToString()
        {
            return File + (IsHost ? " (основная модель)" : "");
        }
    }

    public sealed class ModelSourceSnapshot
    {
        public List<ModelSource> Sources = new List<ModelSource>();
        public string Signature;
    }

    public static class RequiredSources
    {
        public static readonly string[] Roles = { "ЭОМ", "ОВ1", "ОВ2", "ВК", "АР", "РБФ" };

        public static string Role(string file)
        {
            var name = Path.GetFileNameWithoutExtension((file ?? "").Trim());
            var match = Regex.Match(name, @"^([\p{L}]+\s*\d*)(?=[_\s.\-]|$)");
            if (!match.Success)
                return null;
            string token = match.Groups[1].Value.ToUpperInvariant().Replace(" ", "");
            var normalized = new StringBuilder();
            foreach (char c in token)
            {
                switch (c)
                {
                    case 'Э':
                        normalized.Append('E');
                        break;
                    case 'О':
                        normalized.Append('O');
                        break;
                    case 'М':
                        normalized.Append('M');
                        break;
                    case 'В':
                        normalized.Append('V');
                        break;
                    case 'К':
                        normalized.Append('K');
                        break;
                    case 'А':
                        normalized.Append('A');
                        break;
                    case 'Р':
                        normalized.Append('R');
                        break;
                    case 'Б':
                        normalized.Append('B');
                        break;
                    case 'Ф':
                        normalized.Append('F');
                        break;
                    default:
                        normalized.Append(c);
                        break;
                }
            }
            switch (normalized.ToString())
            {
                case "EOM":
                case "ROM":
                    return "ЭОМ";
                case "OV1":
                case "OB1":
                    return "ОВ1";
                case "OV2":
                case "OB2":
                    return "ОВ2";
                case "VK":
                case "BK":
                    return "ВК";
                case "AR":
                case "AP":
                    return "АР";
                case "RBF":
                case "PBF":
                    return "РБФ";
                default:
                    return null;
            }
        }

        public static bool CanServe(ModelSource source, string role)
        {
            return source != null
                && source.Available
                && (Role(source.File) == role || Role(source.File) == null);
        }

        public static Dictionary<string, string> Suggest(
            ModelSourceSnapshot snapshot,
            IEnumerable<string> previous
        )
        {
            var saved = new HashSet<string>(
                previous ?? new string[0],
                StringComparer.OrdinalIgnoreCase
            );
            var result = new Dictionary<string, string>();
            foreach (var role in Roles)
            {
                var candidates = snapshot
                    .Sources.Where(s => s.Available && Role(s.File) == role)
                    .ToList();
                var preferred = candidates.Where(s => saved.Contains(s.File)).ToList();
                result[role] =
                    preferred.Count > 0
                        ? preferred[0].Key
                        : candidates
                            .OrderByDescending(s => s.IsHost)
                            .ThenBy(s => s.File, StringComparer.OrdinalIgnoreCase)
                            .Select(s => s.Key)
                            .FirstOrDefault()
                            ?? "";
            }
            return result;
        }

        public static string State(ModelSourceSnapshot snapshot, string role, string key)
        {
            var selected = snapshot.Sources.FirstOrDefault(s => s.Key == key);
            if (selected != null && CanServe(selected, role))
                return selected.IsHost
                    ? "Основная модель открыта"
                    : "Загружена и доступна проверке";
            var known = snapshot.Sources.Where(s => Role(s.File) == role).ToList();
            if (known.Any(s => s.Available))
                return "Выберите загруженную модель";
            if (known.Any(s => s.Loaded && !s.Included))
                return "Загружена, но не передаётся в основную модель";
            return known.Count > 0
                ? "Не загружена / нет доступного экземпляра"
                : "Не найдена — загрузите модель или выберите её явно";
        }

        public static string[] Errors(
            ModelSourceSnapshot snapshot,
            IDictionary<string, string> choices
        )
        {
            var errors = new List<string>();
            var used = new HashSet<string>();
            foreach (var role in Roles)
            {
                string key;
                choices.TryGetValue(role, out key);
                var source = snapshot.Sources.FirstOrDefault(s => s.Key == key);
                if (!CanServe(source, role))
                {
                    errors.Add(role + ": " + State(snapshot, role, key));
                    continue;
                }
                if (!used.Add(key))
                    errors.Add(
                        role + ": один файл нельзя назначить нескольким обязательным разделам"
                    );
            }
            return errors.ToArray();
        }

        public static string[] SelectionErrors(
            ModelSourceSnapshot snapshot,
            IDictionary<string, string> choices
        )
        {
            var errors = new List<string>();
            var used = new HashSet<string>();
            foreach (var role in Roles)
            {
                string key;
                if (!choices.TryGetValue(role, out key) || String.IsNullOrEmpty(key))
                    continue;
                var source = snapshot.Sources.FirstOrDefault(s => s.Key == key);
                if (!CanServe(source, role))
                {
                    errors.Add(
                        role + ": выбранная модель больше недоступна или не соответствует разделу"
                    );
                    continue;
                }
                if (!used.Add(key))
                    errors.Add(role + ": один файл нельзя назначить нескольким разделам");
            }
            return errors.ToArray();
        }

        public static Dictionary<string, string> RoleFiles(
            ModelSourceSnapshot snapshot,
            IDictionary<string, string> choices
        )
        {
            var errors = SelectionErrors(snapshot, choices);
            if (errors.Length > 0)
                throw new InvalidOperationException(String.Join(Environment.NewLine, errors));
            return Roles.ToDictionary(
                r => r,
                r =>
                {
                    string key;
                    choices.TryGetValue(r, out key);
                    var source = snapshot.Sources.FirstOrDefault(s => s.Key == key);
                    return CanServe(source, r) ? source.File : "";
                }
            );
        }

        public static string[] Files(
            ModelSourceSnapshot snapshot,
            IDictionary<string, string> choices
        )
        {
            return RoleFiles(snapshot, choices)
                .Values.Where(f => !String.IsNullOrEmpty(f))
                .Concat(snapshot.Sources.Where(s => s.IsHost && s.Available).Select(s => s.File))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        public static bool HasRole(
            IEnumerable<ModelSource> sources,
            string role,
            IDictionary<string, string> assignedFiles
        )
        {
            var available = sources.Where(s => s.Available);
            if (available.Any(s => Role(s.File) == role))
                return true;
            string file;
            return assignedFiles != null
                && assignedFiles.TryGetValue(role, out file)
                && !String.IsNullOrEmpty(file)
                && available.Any(s =>
                    String.Equals(s.File, file, StringComparison.OrdinalIgnoreCase)
                    && CanServe(s, role)
                );
        }

        public static bool ExpectedPresent(
            IEnumerable<ModelSource> sources,
            string expected,
            IDictionary<string, string> assignedFiles
        )
        {
            var role = Role(expected);
            if (role == null && assignedFiles != null)
                role = assignedFiles
                    .Where(p =>
                        String.Equals(p.Value, expected, StringComparison.OrdinalIgnoreCase)
                    )
                    .Select(p => p.Key)
                    .FirstOrDefault();
            return role != null
                ? HasRole(sources, role, assignedFiles)
                : sources.Any(s =>
                    s.Available
                    && String.Equals(s.File, expected, StringComparison.OrdinalIgnoreCase)
                );
        }

        public static string[] MissingRoles(
            IEnumerable<ModelSource> sources,
            IDictionary<string, string> assignedFiles
        )
        {
            var list = sources.ToList();
            return Roles.Where(role => !HasRole(list, role, assignedFiles)).ToArray();
        }

        public static string Signature(IEnumerable<ModelSource> sources, string context)
        {
            return StateStore.BytesFingerprint(
                Encoding.UTF8.GetBytes(
                    CanonicalJson.Write(
                        new
                        {
                            Roles,
                            Context = context,
                            Sources = sources
                                .OrderBy(s => s.Key, StringComparer.Ordinal)
                                .Select(s => new
                                {
                                    s.Key,
                                    s.File,
                                    s.Loaded,
                                    s.Included,
                                    s.IsHost,
                                })
                                .ToArray(),
                        }
                    )
                )
            );
        }

        public static bool ConfirmationValid(
            ModelSourceSnapshot snapshot,
            IDictionary<string, string> choices,
            string confirmedSignature
        )
        {
            return !String.IsNullOrEmpty(confirmedSignature)
                && confirmedSignature == snapshot.Signature
                && SelectionErrors(snapshot, choices).Length == 0;
        }
    }
}
