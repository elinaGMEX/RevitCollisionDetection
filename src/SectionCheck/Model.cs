using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Autodesk.Revit.DB;

namespace SectionCheck
{
    public class Settings
    {
        public List<CollisionNote> CollisionNotes = new List<CollisionNote>();

        [ScriptIgnore]
        public List<string> EnabledPairs = null;
        public List<ZoneFamilyRule> ZoneFamilies = new List<ZoneFamilyRule>();
        public List<string> ExclusionReasonsHistory = new List<string>();
        public List<string> SelectedSystemComparisons = null;
        public List<ModelComparisonRule> ModelComparisons = null;

        [ScriptIgnore]
        public string LoadedFingerprint;
        public int MaxRunSeconds = 300;
        public string[] ExpectedLinks = new string[0];
        public bool RequireSourceManifest = true;
        public Dictionary<string, string> SourceRoleFiles = new Dictionary<string, string>();
        public List<TrayJointProfile> TrayJointProfiles = SectionCheck.TrayJointProfiles.Defaults();
        public bool CheckInsulation = false;
        public double MinimumClearanceMm = 0;
        public int LocalJointMaxHops = 6;
        public double LocalJointMaxDiameters = 2;
        public int SchemaVersion = 1;
        public double VolumeToleranceMm3 = 0.01,
            ContactToleranceMm = 0.01,
            ConnectionZoneLengthMm = 2;
        public string[] SectionParameters = new[] { "ADSK_Номер секции", "Номер секции", "Секция" };
        public string[] RequiredGroups = new[]
        {
            Groups.Water,
            Groups.Sewer,
            Groups.Trays,
            Groups.Ducts,
            Groups.Heating,
        };
        public string CheckPhaseName = null;
        public List<ScopeOverride> Scopes = new List<ScopeOverride>();
        public List<Exclusion> Exclusions = new List<Exclusion>();
        public string FireCollarNamePattern =
            @"противопож.*муфт|муфт.*противопож|fire[ -]?(stop|collar)";
        public string[] HostPipeParameters = new[]
        {
            "SectionCheck_HostPipe",
            "UniqueId трубы",
            "ID трубы",
        };
        public double MountingAxisToleranceMm = 0.5;
        public List<MountingOverride> StandardMountings = new List<MountingOverride>();
        public string BasementPlanPattern = @"подвал|basement";
        public double BasementCeilingOffsetMm = 300;
        public string BasementSummaryPlanPattern = PlanSelection.SummaryPattern;
        public Dictionary<string, string> SummaryPlans = new Dictionary<string, string>();
        public string BasementSummaryPlanName = null;
        public double VisualizationZoomHalfSizeMm = 1000;
        public bool IncludeNestedOverlayModels = false;
        public List<string> SelectedLevelKeys = new List<string>();
        public bool CheckAllFloors = false;
        public bool UseGridSectionBounds = true;
        public bool SectionNumberAfterSlash = true;
        public string SectionGridNamePattern = @"^[СC]{section}/[^/]+$";
        public double GridAgreementToleranceMm = 1;
        public List<GridBoundaryRule> GridBoundaryRules = new List<GridBoundaryRule>();

        public static Settings Load(string path)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException("Не найден конфигурационный файл", path);
            var bytes = File.ReadAllBytes(path);
            var s = Json.Read<Settings>(
                System.Text.Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF')
            );
            if (s == null)
                throw new InvalidDataException("Конфигурация пуста.");
            if (s.ZoneFamilies != null)
                s.ZoneFamilies.RemoveAll(r =>
                    r != null && (r.Group == Groups.DoorZone || r.Group == Groups.ServiceZone)
                );
            s.EnabledPairs = null; // 0.1.13: all supported pairs; legacy UI selection is no longer a feature.
            if (s.BasementSummaryPlanPattern == @"сводн|общий|общего|summary|overall|coordination")
                s.BasementSummaryPlanPattern = PlanSelection.SummaryPattern;
            Validation.Settings(s);
            s.LoadedFingerprint = StateStore.BytesFingerprint(bytes);

            s.RequiredGroups = s
                .RequiredGroups.Select(Groups.Normalize)
                .Concat(new[] { Groups.Heating })
                .Distinct()
                .ToArray();
            return s;
        }
    }

    public class ZoneFamilyRule
    {
        public string HostModel,
            HostFile,
            SourceModel,
            SourceFile,
            Family,
            Type,
            Group;
    }

    public class ScopeOverride
    {
        public string Model,
            Section,
            LevelKey;
        public double[][] PolygonMm;
        public double MinZMm,
            MaxZMm;
    }

    public class Exclusion
    {
        public string Model,
            Section,
            A,
            B,
            Reason,
            SourceContext,
            CreatedUtc,
            Author;
    }

    public class MountingOverride
    {
        public string Model,
            Accessory,
            Pipe,
            Evidence;
    }

    public static class Json
    {
        public static string Write(object value)
        {
            return new JavaScriptSerializer
            {
                MaxJsonLength = int.MaxValue,
                RecursionLimit = 300,
            }.Serialize(value);
        }

        public static T Read<T>(string text)
        {
            return new JavaScriptSerializer
            {
                MaxJsonLength = int.MaxValue,
                RecursionLimit = 300,
            }.Deserialize<T>(text);
        }
    }

    public class Issue
    {
        public int Number;
        public double[][] IntersectionPointsMm;
        public string[] IntersectionKinds;
        public string Group,
            Kind,
            Reason,
            TechnicalReason,
            Key,
            LevelKey;
        public string WorkflowStatus,
            Assignee,
            Comment,
            NoteUpdatedUtc;
        public string[] Floors,
            Sections;
        public ElementInfo A,
            B;
        public double[] PointMm;
        public double? DepthMm,
            ClearanceUpperMm,
            RequiredClearanceMm;
        public string Responsible;
    }

    public class ElementInfo
    {
        public string Key,
            UniqueId,
            Model,
            File,
            InstancePath,
            Name,
            System,
            Group,
            GeometrySource;
        public int Id;
        public bool HasBody;
        public double? PipeDiameterMm;
        public double[] PipeConnectorDiametersMm;
        public double[] MinMm,
            MaxMm;
    }

    public class LinkInfo
    {
        public string Model,
            Path,
            Name,
            Status,
            ReferenceType,
            FilePath;
        public bool RequiredForHost;
        public double[] Transform;
    }

    public class Summary
    {
        public string Group,
            Result;
        public int Found,
            Fixed,
            Remaining,
            Unverified,
            Excluded;
    }

    public class CheckReport
    {
        public Dictionary<string, int> CollisionNumbers = new Dictionary<string, int>();
        public string DisplayScope;
        public string EngineVersion = typeof(Engine).Assembly.GetName().Version.ToString(3),
            RunId = Guid.NewGuid().ToString("N"),
            Section,
            Model,
            StartedUtc,
            FinishedUtc,
            Status;
        public string EngineBuild = RuntimeEntry.Probe(),
            EngineModule = typeof(Engine).Assembly.ManifestModule.ModuleVersionId.ToString();
        public List<ModelComparisonRule> ModelComparisons = new List<ModelComparisonRule>();
        public List<string> SelectedSections = new List<string>();
        public List<CheckReport> SectionReports = new List<CheckReport>();
        public List<FloorChoice> SelectedFloors = new List<FloorChoice>();
        public List<FloorResult> FloorResults = new List<FloorResult>();
        public string CheckMode;
        public string[] CheckedPairs;
        public bool InsulationChecked;
        public double MinimumClearanceMm;
        public string SourceContext;
        public List<ElementInfo> Unlocated = new List<ElementInfo>();
        public List<string> Unsupported = new List<string>();
        public List<string> ConnectionEvidence = new List<string>();
        public string ScopeSource;
        public double[] ScopeMinMm,
            ScopeMaxMm;
        public double[][] ScopePolygonMm;
        public bool ScopeConfirmed,
            Cancelled;
        public List<string> Limitations = new List<string>();
        public List<CoverageIssue> CoverageIssues = new List<CoverageIssue>();
        public List<LinkInfo> Links = new List<LinkInfo>();
        public List<string> AvailableSourceRoles = new List<string>();
        public List<ElementInfo> Inventory = new List<ElementInfo>();
        public List<Issue> Remaining = new List<Issue>(),
            Unverified = new List<Issue>(),
            Touches = new List<Issue>();
        public List<Summary> Summary = new List<Summary>();
        public List<string> ResolvedKeys = new List<string>();
        public List<Issue> Resolved = new List<Issue>();
        public List<Issue> RecheckPending = new List<Issue>();
        public List<string> StandardPairs = new List<string>();

        public List<string> CollectionNotes = new List<string>();
        public int CandidatePairs,
            TestedPairs,
            ConnectionZones,
            Excluded;
        public string CoordinateSystem = "Внутренние координаты основной модели; мм";
    }

    internal class Context
    {
        public Document Doc;
        public Transform Transform;
        public string Path;
        public List<Document> Ancestors;
    }

    internal class Scope
    {
        public Solid Solid;
        public XYZ Min,
            Max;
        public List<XYZ> Polygon;
        public bool Confirmed;
        public string Source;
    }

    internal class Part
    {
        public Solid Solid;
        public string Kind;
        public XYZ Min,
            Max;
    }

    internal class Node
    {
        public Element Element;
        public Context Context;
        public ElementInfo Info;
        public XYZ Min,
            Max;
        public List<Part> Parts = new List<Part>();
        public List<string> Errors = new List<string>();
        public HashSet<string> MountedOn = new HashSet<string>();
    }

    public static class Identity
    {
        public static string LegacyModel(Document d)
        {
            return d.ProjectInformation.UniqueId;
        }

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<
            Document,
            UnsavedIdentity
        > unsaved = new System.Runtime.CompilerServices.ConditionalWeakTable<
            Document,
            UnsavedIdentity
        >();

        sealed class UnsavedIdentity
        {
            public readonly string Value = Guid.NewGuid().ToString("N");
        }

        public static string ModelKey(string projectId, string location)
        {
            return projectId
                + "@"
                + StateStore.BytesFingerprint(
                    System.Text.Encoding.UTF8.GetBytes(
                        location.Replace('/', (char)92).Trim().ToUpperInvariant()
                    )
                );
        }

        public static string Model(Document d)
        {
            string location = d.PathName;
            if (d.IsWorkshared)
            {
                var central = d.GetWorksharingCentralModelPath();
                if (central != null)
                    location = ModelPathUtils.ConvertModelPathToUserVisiblePath(central);
            }
            if (String.IsNullOrWhiteSpace(location))
                location = "unsaved:" + unsaved.GetValue(d, ignored => new UnsavedIdentity()).Value;
            return ModelKey(LegacyModel(d), location);
        }

        public static string Key(Document d, string path, Element e)
        {
            return Model(d) + "|" + path + "|" + e.UniqueId;
        }

        public static string Pair(string a, string b)
        {
            return String.CompareOrdinal(a, b) < 0 ? a + " <> " + b : b + " <> " + a;
        }
    }
}
