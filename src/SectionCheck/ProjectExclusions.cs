using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;

namespace SectionCheck
{
    public sealed class ProjectExclusionDecision
    {
        public Exclusion Pair;
        public bool Excluded;
        public string ChangedUtc,
            ChangedBy;
    }

    public sealed class ProjectExclusionState
    {
        public int SchemaVersion = 1;
        public string Model;
        public List<ProjectExclusionDecision> Decisions = new List<ProjectExclusionDecision>();

        [ScriptIgnore]
        public string LoadedFingerprint;
    }

    public sealed class ProjectExclusionImport
    {
        public string Format,
            Model;
        public int SchemaVersion;
        public List<Exclusion> Exclusions;
    }

    public static class ProjectExclusionData
    {
        public static string Key(Exclusion pair)
        {
            return Json.Write(
                new[] { pair.Model, pair.Section ?? "", Identity.Pair(pair.A, pair.B) }
            );
        }

        public static void Validate(ProjectExclusionState state, string model)
        {
            if (
                state == null
                || state.SchemaVersion != 1
                || String.IsNullOrEmpty(model)
                || state.Model != model
                || state.Decisions == null
            )
                throw new InvalidDataException(
                    "Не удалось прочитать общие исключения проекта: неверная схема или модель."
                );
            foreach (var decision in state.Decisions)
                if (
                    decision == null
                    || decision.Pair == null
                    || decision.Pair.Model != model
                    || String.IsNullOrEmpty(decision.Pair.A)
                    || String.IsNullOrEmpty(decision.Pair.B)
                    || decision.Pair.A == decision.Pair.B
                    || String.IsNullOrWhiteSpace(decision.Pair.Reason)
                )
                    throw new InvalidDataException(
                        "В общих исключениях проекта обнаружена неполная запись."
                    );
            if (state.Decisions.GroupBy(d => Key(d.Pair)).Any(g => g.Count() > 1))
                throw new InvalidDataException(
                    "В общих исключениях проекта обнаружены повторяющиеся записи."
                );
        }

        static ProjectExclusionState Copy(ProjectExclusionState state, string model)
        {
            if (state == null)
                return new ProjectExclusionState { Model = model };
            Validate(state, model);
            return Json.Read<ProjectExclusionState>(Json.Write(state));
        }

        public static ProjectExclusionState Rebase(
            ProjectExclusionState state,
            string legacy,
            string model
        )
        {
            if (state == null || state.Model == model)
                return state;
            // DataStorage travels with this document through its first save and Save As.
            // Accept a previous location only for the same ProjectInformation identity.
            if (
                state.Model != legacy
                && !state.Model.StartsWith(legacy + "@", StringComparison.Ordinal)
            )
                throw new InvalidDataException("Исключения относятся к другому проекту.");
            Validate(state, state.Model);
            var oldModel = state.Model;
            var copy = Json.Read<ProjectExclusionState>(Json.Write(state));
            copy.Model = model;
            foreach (var decision in copy.Decisions)
            {
                decision.Pair.Model = model;
                decision.Pair.A = RebaseKey(decision.Pair.A, oldModel, model);
                decision.Pair.B = RebaseKey(decision.Pair.B, oldModel, model);
            }
            return copy;
        }

        static string RebaseKey(string key, string oldModel, string model)
        {
            return key.StartsWith(oldModel + "|", StringComparison.Ordinal)
                ? model + key.Substring(oldModel.Length)
                : key;
        }

        public static ProjectExclusionState Merge(
            IEnumerable<ProjectExclusionState> states,
            string model
        )
        {
            var decisions = new Dictionary<string, ProjectExclusionDecision>();
            foreach (var state in states)
            {
                Validate(state, model);
                foreach (var decision in state.Decisions)
                {
                    string key = Key(decision.Pair);
                    ProjectExclusionDecision previous;
                    // ISO timestamps may contain different offsets; compare instants, with a stable tie break.
                    if (
                        !decisions.TryGetValue(key, out previous)
                        || Changed(decision) > Changed(previous)
                        || Changed(decision) == Changed(previous)
                            && String.CompareOrdinal(Json.Write(decision), Json.Write(previous)) > 0
                    )
                        decisions[key] = decision;
                }
            }
            return new ProjectExclusionState
            {
                Model = model,
                Decisions = decisions
                    .OrderBy(p => p.Key, StringComparer.Ordinal)
                    .Select(p => Json.Read<ProjectExclusionDecision>(Json.Write(p.Value)))
                    .ToList(),
            };
        }

        static DateTimeOffset Changed(ProjectExclusionDecision decision)
        {
            DateTimeOffset value;
            return DateTimeOffset.TryParse(
                decision.ChangedUtc,
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal,
                out value
            )
                ? value
                : DateTimeOffset.MinValue;
        }

        public static ProjectExclusionState Migrate(
            ProjectExclusionState state,
            string model,
            IEnumerable<Exclusion> legacy
        )
        {
            var next = Copy(state, model);
            var keys = new HashSet<string>(next.Decisions.Select(d => Key(d.Pair)));
            foreach (var pair in legacy.Where(e => e.Model == model))
                if (keys.Add(Key(pair)))
                    next.Decisions.Add(
                        new ProjectExclusionDecision
                        {
                            Pair = Json.Read<Exclusion>(Json.Write(pair)),
                            Excluded = true,
                            ChangedUtc = pair.CreatedUtc,
                            ChangedBy = pair.Author,
                        }
                    );
            Validate(next, model);
            return next;
        }

        public static ProjectExclusionState Replace(
            ProjectExclusionState state,
            string model,
            IEnumerable<Exclusion> desired
        )
        {
            var next = Copy(state, model);
            var pairs = desired
                .Where(e => e.Model == model)
                .GroupBy(Key)
                .ToDictionary(g => g.Key, g => g.First());
            var known = new HashSet<string>();
            foreach (var decision in next.Decisions)
            {
                string key = Key(decision.Pair);
                known.Add(key);
                Exclusion pair;
                bool active = pairs.TryGetValue(key, out pair);
                if (
                    decision.Excluded != active
                    || active && Json.Write(decision.Pair) != Json.Write(pair)
                )
                {
                    decision.Excluded = active;
                    if (active)
                        decision.Pair = Json.Read<Exclusion>(Json.Write(pair));
                    decision.ChangedUtc = DateTime.UtcNow.ToString("o");
                    decision.ChangedBy = Environment.UserName;
                }
            }
            foreach (var pair in pairs.Where(p => !known.Contains(p.Key)).Select(p => p.Value))
                next.Decisions.Add(
                    new ProjectExclusionDecision
                    {
                        Pair = Json.Read<Exclusion>(Json.Write(pair)),
                        Excluded = true,
                        ChangedUtc = DateTime.UtcNow.ToString("o"),
                        ChangedBy = Environment.UserName,
                    }
                );
            Validate(next, model);
            return next;
        }

        public static ProjectExclusionState Import(
            ProjectExclusionState state,
            string model,
            string json
        )
        {
            var data = Json.Read<ProjectExclusionImport>(json);
            if (
                data == null
                || data.Format != "GMEX.SectionCheck.Exclusions"
                || data.SchemaVersion != 1
                || data.Model != model
                || data.Exclusions == null
                || data.Exclusions.Any(e => e == null || e.Model != model)
            )
                throw new InvalidDataException(
                    "Файл исключений относится к другой модели или имеет неверный формат."
                );
            return Migrate(state, model, data.Exclusions);
        }

        public static void Apply(Settings settings, string model, ProjectExclusionState state)
        {
            if (state == null)
                return;
            Validate(state, model);
            settings.Exclusions.RemoveAll(e => e.Model == model);
            settings.Exclusions.AddRange(
                state
                    .Decisions.Where(d => d.Excluded)
                    .Select(d => Json.Read<Exclusion>(Json.Write(d.Pair)))
            );
            settings.ExclusionReasonsHistory = state
                .Decisions.OrderByDescending(d => d.ChangedUtc ?? "")
                .Select(d => d.Pair.Reason)
                .Concat(settings.ExclusionReasonsHistory)
                .Where(r => !String.IsNullOrWhiteSpace(r))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(20)
                .ToList();
        }
    }

    public static class ProjectExclusions
    {
        public static readonly Guid SchemaId = new Guid("69b1de69-10e8-4e53-ae95-ed85b45d770f");

        static Schema GetSchema()
        {
            var schema = Schema.Lookup(SchemaId);
            if (schema != null)
                return schema;
            var builder = new SchemaBuilder(SchemaId);
            builder.SetSchemaName("GMEX_SectionCheck_ProjectExclusions");
            builder.SetVendorId("GMEX");
            builder.SetReadAccessLevel(AccessLevel.Public);
            builder.SetWriteAccessLevel(AccessLevel.Public);
            builder.AddSimpleField("Payload", typeof(string));
            return builder.Finish();
        }

        static DataStorage[] Storages(Document document)
        {
            return new FilteredElementCollector(document)
                .OfClass(typeof(DataStorage))
                .WherePasses(new ExtensibleStorageFilter(SchemaId))
                .Cast<DataStorage>()
                .OrderBy(d => d.Id.IntegerValue)
                .ToArray();
        }

        public static ProjectExclusionState Read(Document document)
        {
            var schema = Schema.Lookup(SchemaId);
            if (schema == null)
                return null;
            var storages = Storages(document);
            if (storages.Length == 0)
                return null;
            var states = new List<ProjectExclusionState>();
            var payloads = new List<string>();
            foreach (var storage in storages)
            {
                string json = storage.GetEntity(schema).Get<string>("Payload");
                if (String.IsNullOrEmpty(json) || json.Length > 16 * 1024 * 1024)
                    throw new InvalidDataException("Повреждены общие исключения проекта.");
                var state = ProjectExclusionData.Rebase(
                    Json.Read<ProjectExclusionState>(json),
                    Identity.LegacyModel(document),
                    Identity.Model(document)
                );
                ProjectExclusionData.Validate(state, Identity.Model(document));
                states.Add(state);
                payloads.Add(json);
            }
            var merged = ProjectExclusionData.Merge(states, Identity.Model(document));
            merged.LoadedFingerprint = StateStore.BytesFingerprint(
                Encoding.UTF8.GetBytes(Json.Write(payloads))
            );
            return merged;
        }

        public static ProjectExclusionState Write(
            Document document,
            ProjectExclusionState expected,
            ProjectExclusionState next
        )
        {
            if (document.IsReadOnly || document.IsLinked)
                throw new InvalidOperationException(
                    "Общие исключения можно изменять только в доступной для записи основной модели."
                );
            string model = Identity.Model(document);
            ProjectExclusionData.Validate(next, model);
            string json = Json.Write(next);
            if (json.Length > 16 * 1024 * 1024)
                throw new InvalidDataException("Превышен размер списка исключений проекта.");
            Action write = () =>
            {
                var current = Read(document);
                if (
                    (current == null ? null : current.LoadedFingerprint)
                    != (expected == null ? null : expected.LoadedFingerprint)
                )
                    throw new InvalidOperationException(
                        "Общие исключения изменились. Повторно откройте список и повторите действие."
                    );
                var storages = Storages(document);
                var storage = storages.FirstOrDefault();
                if (
                    document.IsWorkshared
                    && storages.Any(d =>
                        WorksharingUtils.GetCheckoutStatus(document, d.Id)
                        == CheckoutStatus.OwnedByOtherUser
                    )
                )
                    throw new InvalidOperationException(
                        "Общий список исключений занят другим пользователем. Попросите освободить элемент и обновите данные проекта."
                    );
                var schema = GetSchema();
                if (storage == null)
                {
                    storage = DataStorage.Create(document);
                    storage.Name = "GMEX — исключения коллизий";
                }
                var entity = new Entity(schema);
                entity.Set<string>("Payload", json);
                storage.SetEntity(entity);
                foreach (var duplicate in storages.Skip(1))
                    document.Delete(duplicate.Id);
            };
            if (document.IsModifiable)
            {
                using (var transaction = new SubTransaction(document))
                {
                    transaction.Start();
                    write();
                    if (transaction.Commit() != TransactionStatus.Committed)
                        throw new InvalidOperationException(
                            "Изменение общих исключений не сохранено в модели."
                        );
                }
            }
            else
            {
                using (
                    var transaction = new Transaction(document, "GMEX — общие исключения коллизий")
                )
                {
                    transaction.Start();
                    write();
                    if (transaction.Commit() != TransactionStatus.Committed)
                        throw new InvalidOperationException(
                            "Изменение общих исключений не сохранено в модели."
                        );
                }
            }
            next.LoadedFingerprint = StateStore.BytesFingerprint(
                Encoding.UTF8.GetBytes(Json.Write(new[] { json }))
            );
            return next;
        }

        public static ProjectExclusionState MigrateLegacy(
            Document document,
            Settings settings,
            out int migrated
        )
        {
            var current = Read(document);
            var next = ProjectExclusionData.Migrate(
                current,
                Identity.Model(document),
                settings.Exclusions
            );
            migrated = next.Decisions.Count - (current == null ? 0 : current.Decisions.Count);
            return migrated == 0 ? current : Write(document, current, next);
        }

        public static void Apply(Document document, Settings settings)
        {
            ProjectExclusionData.Apply(settings, Identity.Model(document), Read(document));
        }
    }
}
