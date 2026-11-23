using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;

namespace Nodus.Editor
{
    /// <summary>
    /// Loads Tekla Open API assemblies from the local Tekla Structures installation at runtime,
    /// so they never have to be shipped with Nodus.
    /// Search order: env NODUS_TEKLA_BIN, nodus.settings.json "TeklaBinPath",
    /// C:\Program Files\Tekla Structures\&lt;version&gt;\bin (matching the requested version first, otherwise newest).
    /// </summary>
    public static class TeklaAssemblyResolver
    {
        private static readonly List<string> _dirs = new List<string>();
        public static IReadOnlyList<string> SearchDirectories => _dirs;

        public static void Install(string appDir)
        {
            var env = Environment.GetEnvironmentVariable("NODUS_TEKLA_BIN");
            if (!string.IsNullOrWhiteSpace(env)) _dirs.Add(env);

            try
            {
                var settings = Path.Combine(appDir, "nodus.settings.json");
                if (File.Exists(settings))
                {
                    var p = (string)JsonNode.Parse(File.ReadAllText(settings))?["TeklaBinPath"];
                    if (!string.IsNullOrWhiteSpace(p)) _dirs.Add(p);
                }
            }
            catch { /* ignore invalid settings */ }

            foreach (var root in new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                @"C:\Program Files"
            }.Distinct())
            {
                var ts = Path.Combine(root, "Tekla Structures");
                if (!Directory.Exists(ts)) continue;
                foreach (var verDir in Directory.GetDirectories(ts).OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
                {
                    foreach (var bin in new[] { Path.Combine(verDir, "bin"), Path.Combine(verDir, "nt", "bin") })
                        if (Directory.Exists(bin)) _dirs.Add(bin);
                }
            }

            AppDomain.CurrentDomain.AssemblyResolve += Resolve;
        }

        private static Assembly Resolve(object sender, ResolveEventArgs args)
        {
            var name = new AssemblyName(args.Name);
            if (!(name.Name.StartsWith("Tekla", StringComparison.OrdinalIgnoreCase) ||
                  name.Name.StartsWith("Trimble", StringComparison.OrdinalIgnoreCase)))
                return null;

            var loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == name.Name);
            if (loaded != null) return loaded;

            // prefer the installation whose folder name matches the requested major version (e.g. "2025.0")
            var major = name.Version?.Major.ToString() ?? "";
            var ordered = _dirs.OrderByDescending(d => d.IndexOf(major, StringComparison.Ordinal) >= 0).ToList();
            foreach (var dir in ordered)
            {
                var file = Path.Combine(dir, name.Name + ".dll");
                if (File.Exists(file))
                {
                    try { return Assembly.LoadFrom(file); } catch { /* try next */ }
                }
            }
            return null;
        }
    }
}
