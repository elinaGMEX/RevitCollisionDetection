using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using SectionCheck;

class ProjectExclusionTests
{
    static int checks;

    static void Check(bool value, string name)
    {
        checks++;
        if (!value)
            throw new Exception(name);
    }

    static void Reject(Action action, string name)
    {
        bool rejected = false;
        try
        {
            action();
        }
        catch (InvalidDataException)
        {
            rejected = true;
        }
        Check(rejected, name);
    }

    static Exclusion Pair(string a, string b, string section = "1")
    {
        return new Exclusion
        {
            Model = "project",
            A = a,
            B = b,
            Section = section,
            Reason = "accepted",
            SourceContext = "old sources",
            CreatedUtc = "2026-12-16T01:00:00Z",
            Author = "Engineer",
        };
    }

    static Settings Client(ProjectExclusionState state)
    {
        var settings = new Settings();
        ProjectExclusionData.Apply(settings, "project", state);
        return settings;
    }

    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            var path = Path.Combine(args[0], new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
        Run(args);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run(string[] args)
    {
        var first = Pair("link/element-a", "link/element-b");
        var second = Pair("link/element-c", "link/element-d");
        var other = Pair("x", "y");
        other.Model = "other";
        var state = ProjectExclusionData.Migrate(null, "project", new[] { first, second, other });
        Check(state.Decisions.Count == 2, "Only this project migrates");
        Check(
            Client(state).Exclusions.Count == 2,
            "New colleague with empty settings sees shared exclusions"
        );
        var fresh = Json.Read<ProjectExclusionState>(Json.Write(state));
        Check(
            Client(fresh).Exclusions.Count == 2,
            "Serialized model data carries exclusions to another client"
        );
        Check(
            Client(fresh).Exclusions.All(e => e.Author == "Engineer" && e.Reason == "accepted"),
            "Reason and author travel with decisions"
        );
        var issue = new Issue
        {
            A = new ElementInfo { Key = first.A },
            B = new ElementInfo { Key = first.B },
            Sections = new[] { "1" },
        };
        var report = new CheckReport
        {
            Model = "project",
            Section = "1",
            SourceContext = "new computer sources",
        };
        Check(
            UxExclusions.Hides(report, issue, Client(fresh).Exclusions),
            "Colleague does not display the previously excluded collision"
        );
        Check(
            ExclusionRules
                .Pairs(Client(fresh).Exclusions, "project", "1")
                .Contains(Identity.Pair(first.A, first.B)),
            "Engine skips the same shared pair"
        );
        fresh = ProjectExclusionData.Replace(fresh, "project", new[] { second });
        Check(Client(fresh).Exclusions.Count == 1, "Returning a pair changes the shared list");
        Check(
            fresh.Decisions.Count == 2
                && !fresh.Decisions.Single(d => d.Pair.A == first.A).Excluded,
            "Removed decision is retained"
        );
        Check(
            Client(state).Exclusions.Count == 2,
            "Editing a snapshot does not mutate its predecessor"
        );
        fresh = ProjectExclusionData.Migrate(fresh, "project", new[] { first, second });
        Check(Client(fresh).Exclusions.Count == 1, "Old computer cannot resurrect a returned pair");
        fresh = Json.Read<ProjectExclusionState>(Json.Write(fresh));
        fresh = ProjectExclusionData.Migrate(fresh, "project", new[] { first });
        Check(Client(fresh).Exclusions.Count == 1, "Return decision survives save and reload");
        Check(
            Client(fresh).ExclusionReasonsHistory.Contains("accepted"),
            "Shared reason history includes returned decisions"
        );
        var reversed = Pair(first.B, first.A);
        reversed.SourceContext = "different context";
        fresh = ProjectExclusionData.Migrate(fresh, "project", new[] { reversed });
        Check(
            fresh.Decisions.Count == 2 && Client(fresh).Exclusions.Count == 1,
            "Swapped elements and changed source context do not bypass the return decision"
        );
        reversed.Reason = "new explicit decision";
        fresh = ProjectExclusionData.Replace(fresh, "project", new[] { second, reversed });
        Check(
            Client(fresh).Exclusions.Count == 2,
            "Explicit new exclusion can re-exclude a returned pair"
        );
        Check(
            Client(fresh).Exclusions.Any(e => e.Reason == "new explicit decision"),
            "New reason replaces the old decision"
        );
        var scoped = Pair(first.A, first.B, "2");
        fresh = ProjectExclusionData.Migrate(fresh, "project", new[] { scoped });
        Check(fresh.Decisions.Count == 3, "Different sections remain separate");
        var global = Pair(first.A, first.B, null);
        fresh = ProjectExclusionData.Migrate(fresh, "project", new[] { global });
        Check(
            fresh.Decisions.Count == 4,
            "Global decision remains distinct from a section decision"
        );
        var settings = Client(fresh);
        settings.Exclusions[0].Reason = "local mutation";
        Check(
            !fresh.Decisions.Any(d => d.Pair.Reason == "local mutation"),
            "Client does not mutate stored decisions by reference"
        );
        settings.Exclusions.Add(other);
        ProjectExclusionData.Apply(settings, "project", fresh);
        Check(
            settings.Exclusions.Any(e => e.Model == "other"),
            "Other project settings are preserved"
        );
        var empty = ProjectExclusionData.Replace(fresh, "project", new Exclusion[0]);
        Check(
            Client(empty).Exclusions.Count == 0 && empty.Decisions.Count == 4,
            "Empty active list retains all return decisions"
        );
        Check(
            Client(
                ProjectExclusionData.Migrate(
                    empty,
                    "project",
                    new[] { first, second, scoped, global }
                )
            ).Exclusions.Count == 0,
            "All old local copies remain suppressed after clearing shared exclusions"
        );
        string export = Json.Write(
            new ProjectExclusionImport
            {
                Format = "GMEX.SectionCheck.Exclusions",
                SchemaVersion = 1,
                Model = "project",
                Exclusions = new System.Collections.Generic.List<Exclusion> { first, second },
            }
        );
        var imported = ProjectExclusionData.Import(null, "project", export);
        Check(
            imported.Decisions.Count == 2,
            "Portable legacy records can be moved into project storage"
        );
        Check(
            ProjectExclusionData.Import(empty, "project", export).Decisions.Count == 4
                && Client(ProjectExclusionData.Import(empty, "project", export)).Exclusions.Count
                    == 0,
            "Import cannot resurrect a decision already returned by a colleague"
        );
        Reject(
            () => ProjectExclusionData.Import(null, "different project", export),
            "Import from another project is rejected"
        );
        Reject(
            () =>
                ProjectExclusionData.Validate(
                    new ProjectExclusionState { Model = "project", SchemaVersion = 2 },
                    "project"
                ),
            "Unknown schema is rejected"
        );
        Reject(
            () => ProjectExclusionData.Validate(state, "different project"),
            "State for a different model is rejected"
        );
        var corrupt = Json.Read<ProjectExclusionState>(Json.Write(state));
        corrupt.Decisions.Add(corrupt.Decisions[0]);
        Reject(
            () => ProjectExclusionData.Validate(corrupt, "project"),
            "Duplicate stored decisions are rejected"
        );
        corrupt = Json.Read<ProjectExclusionState>(Json.Write(state));
        corrupt.Decisions[0].Pair.Reason = "";
        Reject(
            () => ProjectExclusionData.Validate(corrupt, "project"),
            "Missing reason is rejected"
        );
        var merged = ProjectExclusionData.Merge(new[] { state, empty }, "project");
        Check(
            Client(merged).Exclusions.Count == 0,
            "Latest return decisions win across duplicate storages"
        );
        Check(
            Json.Write(merged)
                == Json.Write(ProjectExclusionData.Merge(new[] { empty, state }, "project")),
            "Merge does not depend on storage enumeration order"
        );
        var independent = ProjectExclusionData.Migrate(
            null,
            "project",
            new[] { Pair("new-a", "new-b") }
        );
        Check(
            ProjectExclusionData.Merge(new[] { state, independent }, "project").Decisions.Count
                == 3,
            "Independent storage records are preserved"
        );
        if (Environment.GetEnvironmentVariable("SECTIONCHECK_REFERENCE_ONLY") != "1")
        {
            var controller = typeof(Settings).Assembly.GetType("SectionCheck.CheckController");
            var resolve = controller.GetMethod(
                "ResolveConfigPath",
                BindingFlags.Static | BindingFlags.NonPublic
            );
            Check(
                (string)resolve.Invoke(null, new object[] { null })
                    == Path.Combine(
                        Path.GetDirectoryName(typeof(Settings).Assembly.Location),
                        "settings.json"
                    ),
                "Installer null path resolves beside runtime"
            );
            Check(
                (string)resolve.Invoke(null, new object[] { "custom.json" }) == "custom.json",
                "Loader explicit path is preserved"
            );
        }
        else
            Console.WriteLine(
                "The 2 Revit UI controller path checks require native Revit; shared-data checks run below."
            );
        if (args.Length > 1)
        {
            string source = File.ReadAllText(args[1]);
            var payload = Json.Read<ProjectExclusionImport>(source);
            var migrated = ProjectExclusionData.Import(null, payload.Model, source);
            Check(
                migrated.Decisions.Count
                    == payload.Exclusions.GroupBy(ProjectExclusionData.Key).Count(),
                "Real saved exclusions are migrated without loss"
            );
            var colleague = new Settings();
            ProjectExclusionData.Apply(
                colleague,
                payload.Model,
                Json.Read<ProjectExclusionState>(Json.Write(migrated))
            );
            Check(
                colleague.Exclusions.Count == migrated.Decisions.Count,
                "Real exclusion list is available to a colleague with empty local settings"
            );
        }
        Console.WriteLine("Shared project exclusion checks passed: " + checks);
    }
}
