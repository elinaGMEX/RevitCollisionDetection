using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Autodesk.Revit.DB;

namespace SectionCheck
{
    internal static class SourceContext
    {
        public static string For(List<Context> contexts, Settings settings)
        {
            var records = contexts
                .Select(c => new
                {
                    Model = Identity.Model(c.Doc),
                    File = String.IsNullOrEmpty(c.Doc.PathName) ? c.Doc.Title : c.Doc.PathName,
                    Instance = c.Path,
                    Transform = new[]
                    {
                        c.Transform.Origin.X,
                        c.Transform.Origin.Y,
                        c.Transform.Origin.Z,
                        c.Transform.BasisX.X,
                        c.Transform.BasisX.Y,
                        c.Transform.BasisX.Z,
                        c.Transform.BasisY.X,
                        c.Transform.BasisY.Y,
                        c.Transform.BasisY.Z,
                        c.Transform.BasisZ.X,
                        c.Transform.BasisZ.Y,
                        c.Transform.BasisZ.Z,
                    },
                    Phases = c.Doc.Phases.Cast<Phase>().Select(p => p.Name).ToArray(),
                })
                .OrderBy(r => r.Instance)
                .ToArray();
            using (var hash = SHA256.Create())
                return Convert.ToBase64String(
                    hash.ComputeHash(Encoding.UTF8.GetBytes(Json.Write(records)))
                );
        }
    }
}
