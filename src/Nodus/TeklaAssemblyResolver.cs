// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;

namespace NodusApp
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
        private static readonly List<string> _failures = new List<string>();
        public static IReadOnlyList<string> SearchDirectories => _dirs;
        public static IReadOnlyList<string> Failures => _failures;

        public static string Diagnostics() =>
            "Search folders:\n  " + (_dirs.Count == 0 ? "(none found)" : string.Join("\n  ", _dirs)) +
            (_failures.Count == 0 ? "" : "\n\nProblems:\n  " + string.Join("\n  ", _failures.Distinct().Take(20)));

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

            // build-time install folder (same DLLs the project was compiled against)
            var built = typeof(TeklaAssemblyResolver).Assembly.GetCustomAttributes(typeof(AssemblyMetadataAttribute), false)
                .OfType<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "TeklaBinDir")?.Value;
            if (!string.IsNullOrWhiteSpace(built) && Directory.Exists(built)) _dirs.Add(built);

            // 1. running Tekla Structures (most reliable: exactly the version we connect to)
            try
            {
                foreach (var p in System.Diagnostics.Process.GetProcessesByName("TeklaStructures"))
                {
                    try
                    {
                        var dir = Path.GetDirectoryName(p.MainModule.FileName);
                        if (Directory.Exists(dir)) _dirs.Add(dir);
                    }
                    catch { /* access denied */ }
                }
            }
            catch { }

            // 2. registry entries of installed versions
            try
            {
                using (var key = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64)
                    .OpenSubKey(@"SOFTWARE\Trimble\Tekla Structures"))
                {
                    if (key != null)
                        foreach (var ver in key.GetSubKeyNames().OrderByDescending(v => v, StringComparer.OrdinalIgnoreCase))
                            using (var vk = key.OpenSubKey(ver + @"\setup") ?? key.OpenSubKey(ver))
                            {
                                if (vk == null) continue;
                                foreach (var name in vk.GetValueNames())
                                {
                                    if (!(vk.GetValue(name) is string val) || val.Length < 3) continue;
                                    foreach (var cand in new[] { val, Path.Combine(val, "bin"), Path.Combine(val, "nt", "bin") })
                                        if (Directory.Exists(cand) && File.Exists(Path.Combine(cand, "TeklaStructures.exe"))) _dirs.Add(cand);
                                }
                            }
                }
            }
            catch { }

            // 3. default installation folders
            foreach (var root in new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                @"C:\Program Files",
                @"C:\TeklaStructures",
            }.Distinct())
            {
                var ts = root.EndsWith("TeklaStructures", StringComparison.OrdinalIgnoreCase) ? root : Path.Combine(root, "Tekla Structures");
                if (!Directory.Exists(ts)) continue;
                foreach (var verDir in Directory.GetDirectories(ts).OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
                {
                    foreach (var bin in new[] { Path.Combine(verDir, "bin"), Path.Combine(verDir, "nt", "bin") })
                        if (Directory.Exists(bin)) _dirs.Add(bin);
                }
            }

            // Tekla 2026+: net48 runtime assemblies (Tekla.Structures.dll, ...) live in bin\Net48Runtime
            var expanded = new List<string>();
            foreach (var d in _dirs)
            {
                var rt = Path.Combine(d, "Net48Runtime");
                if (Directory.Exists(rt)) expanded.Add(rt);
                expanded.Add(d);
            }
            var unique = expanded.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            _dirs.Clear();
            _dirs.AddRange(unique);
            AppDomain.CurrentDomain.AssemblyResolve += Resolve;
        }

        private static Assembly Resolve(object sender, ResolveEventArgs args)
        {
            var name = new AssemblyName(args.Name);
            // any dependency of the Tekla API (Tekla*, Trimble*, DotNetKit, ...) is resolved from the installation
            if (name.Name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase)) return null;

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
                    try { return Assembly.LoadFrom(file); }
                    catch (Exception ex) { _failures.Add($"{file}: {ex.Message}"); }
                }
            }
            _failures.Add($"{name.Name} {name.Version}: not found");
            return null;
        }
    }
}
