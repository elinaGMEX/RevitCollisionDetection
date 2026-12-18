using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace SectionCheck
{
    internal static class CheckSignature
    {
        public static string For(Settings settings)
        {
            var value = CanonicalJson.Write(
                new
                {
                    RuntimeModule = typeof(Engine).Assembly.ManifestModule.ModuleVersionId.ToString(),
                    JointGeometryRule = "equipment-owned-assembly-v5",
                    Pairs = SystemPairs.Selected(settings),
                    ModelPairs = settings.ModelComparisons == null
                        ? null
                        : settings
                            .ModelComparisons.Select(p => new
                            {
                                Key = ComparisonSelection.Key(p.FirstKey, p.SecondKey),
                                Enabled = p.Enabled && p.Available,
                            })
                            .OrderBy(p => p.Key, StringComparer.Ordinal)
                            .ToArray(),
                    settings.VolumeToleranceMm3,
                    settings.ContactToleranceMm,
                    settings.ConnectionZoneLengthMm,
                    settings.MountingAxisToleranceMm,
                    settings.GridAgreementToleranceMm,
                    settings.StandardMountings,
                    settings.FireCollarNamePattern,
                    settings.HostPipeParameters,
                    settings.RequiredGroups,
                    settings.ExpectedLinks,
                    settings.SourceRoleFiles,
                    settings.RequireSourceManifest,
                    TrayProfiles = settings
                        .TrayJointProfiles.OrderBy(p => p.Key, StringComparer.Ordinal)
                        .ThenBy(p => p.GeometryHash, StringComparer.Ordinal)
                        .ToArray(),
                    settings.CheckInsulation,
                    settings.MinimumClearanceMm,
                    settings.LocalJointMaxHops,
                    settings.LocalJointMaxDiameters,
                    settings.UseGridSectionBounds,
                    settings.SectionNumberAfterSlash,
                    settings.SectionGridNamePattern,
                    settings.CheckPhaseName,
                    settings.BasementCeilingOffsetMm,
                    settings.Scopes,
                    settings.GridBoundaryRules,
                    Zones = settings
                        .ZoneFamilies.OrderBy(z => z.Family)
                        .ThenBy(z => z.Type)
                        .ThenBy(z => z.Group)
                        .ToArray(),
                }
            );
            using (var hash = SHA256.Create())
                return "Coordination-"
                    + typeof(Engine).Assembly.GetName().Version
                    + "-"
                    + BitConverter
                        .ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(value)))
                        .Replace("-", "");
        }
    }
}
