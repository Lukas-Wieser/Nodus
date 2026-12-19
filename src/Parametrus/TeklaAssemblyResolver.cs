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

namespace ParametrusApp
{
    /// <summary>
    /// Loads Tekla Open API assemblies from the local Tekla Structures installation at runtime,
    /// so they never have to be shipped with Parametrus.
    /// Search order: env PARAMETRUS_TEKLA_BIN, the running Tekla Structures (any version from 2023 on, independent of the
    /// version Parametrus was built against), parametrus.settings.json "TeklaBinPath", the build-time folder,
    /// C:\Program Files\Tekla Structures\&lt;version&gt;\bin (matching the requested version first, otherwise newest).
    /// All Tekla DLLs come from one installation.
    /// </summary>
    public static class TeklaAssemblyResolver
    {
        private static readonly List<string> _dirs = new List<string>();
        private static readonly List<string> _failures = new List<string>();
        public static IReadOnlyList<string> SearchDirectories => _dirs;
        public static IReadOnlyList<string> Failures => _failures;

        public static string Diagnostics()
        {
            var run = Running();
            return "Running Tekla: " + (run.Count == 0 ? "none" : string.Join(", ", run.Select(r => $"{r.Version} ({r.Bin})"))) +
                "\nTekla API loaded from: " + (LoadedFrom ?? "(not loaded yet)") +
                "\n\nSearch folders:\n  " + (_dirs.Count == 0 ? "(none found)" : string.Join("\n  ", _dirs)) +
                (_failures.Count == 0 ? "" : "\n\nProblems:\n  " + string.Join("\n  ", _failures.Distinct().Take(20)));
        }

        public static void Install(string appDir)
        {
            var env = Parametrus.Core.Compat.LegacyNames.Env("PARAMETRUS_TEKLA_BIN");
            if (!string.IsNullOrWhiteSpace(env)) _dirs.Add(env);

            try
            {
                var settings = Path.Combine(appDir, "parametrus.settings.json");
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

            // 1. running Tekla Structures (most reliable: exactly the version we connect to; also preferred in Resolve)
            foreach (var r in Running()) _dirs.Add(r.Bin);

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

        /// <summary>Running Tekla Structures programs: version (e.g. "2023.0") and bin folder.</summary>
        public static List<(string Version, string Bin)> Running()
        {
            var res = new List<(string, string)>();
            try
            {
                foreach (var p in System.Diagnostics.Process.GetProcessesByName("TeklaStructures"))
                {
                    try
                    {
                        var exe = p.MainModule.FileName;
                        var dir = Path.GetDirectoryName(exe);
                        if (!Directory.Exists(dir)) continue;
                        var m = System.Text.RegularExpressions.Regex.Match(exe, @"\\(\d{4}(?:\.\d+)?)\\");
                        var ver = m.Success ? m.Groups[1].Value : System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).ProductVersion;
                        res.Add((ver, dir));
                    }
                    catch { /* access denied */ }
                }
            }
            catch { }
            return res;
        }

        /// <summary>The folder the Tekla API is loaded from: the running Tekla (fixed once the first Tekla assembly is loaded).</summary>
        private static List<string> _preferred;

        private static List<string> Preferred()
        {
            if (_preferred != null) return _preferred;
            var list = new List<string>();
            var env = Parametrus.Core.Compat.LegacyNames.Env("PARAMETRUS_TEKLA_BIN");
            if (!string.IsNullOrWhiteSpace(env)) list.Add(env);       // explicit choice wins
            foreach (var r in Running()) list.Add(r.Bin);
            var res = new List<string>();
            foreach (var d in list)
            {
                var rt = Path.Combine(d, "Net48Runtime");
                if (Directory.Exists(rt)) res.Add(rt);
                res.Add(d);
            }
            return res.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Folder of the Tekla installation whose DLLs were loaded (null before the first one).</summary>
        public static string LoadedFrom { get; private set; }

        private static Assembly Resolve(object sender, ResolveEventArgs args)
        {
            var name = new AssemblyName(args.Name);
            // any dependency of the Tekla API (Tekla*, Trimble*, DotNetKit, ...) is resolved from the installation
            if (name.Name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase)) return null;

            var loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == name.Name);
            if (loaded != null) return loaded;

            // 1. the installation already used (never mix DLLs of two Tekla versions)
            // 2. the running Tekla: its DLLs are the only ones that connect to it (the remoting channel contains the version),
            //    whatever version Parametrus was compiled against (Tekla 2023 with a build against 2026 and the other way round)
            // 3. the installation whose folder name matches the requested major version (e.g. "2025.0"), then the others
            var major = name.Version?.Major.ToString() ?? "";
            var ordered = new List<string>();
            if (LoadedFrom != null)
            {
                var rt = Path.Combine(LoadedFrom, "Net48Runtime");
                if (Directory.Exists(rt)) ordered.Add(rt);
                ordered.Add(LoadedFrom);
                var parent = Path.GetDirectoryName(LoadedFrom);
                if (Path.GetFileName(LoadedFrom).Equals("Net48Runtime", StringComparison.OrdinalIgnoreCase) && parent != null) ordered.Add(parent);
            }
            ordered.AddRange(Preferred());
            ordered.AddRange(_dirs.OrderByDescending(d => d.IndexOf(major, StringComparison.Ordinal) >= 0));
            foreach (var dir in ordered.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var file = Path.Combine(dir, name.Name + ".dll");
                if (File.Exists(file))
                {
                    try
                    {
                        var a = Assembly.LoadFrom(file);
                        if (LoadedFrom == null && name.Name.StartsWith("Tekla.Structures", StringComparison.OrdinalIgnoreCase))
                        {
                            LoadedFrom = Path.GetFileName(dir).Equals("Net48Runtime", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(dir) : dir;
                            _preferred = new List<string>();     // fixed from now on
                        }
                        return a;
                    }
                    catch (Exception ex) { _failures.Add($"{file}: {ex.Message}"); }
                }
            }
            _failures.Add($"{name.Name} {name.Version}: not found");
            return null;
        }
    }
}
