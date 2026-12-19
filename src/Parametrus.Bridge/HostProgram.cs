// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Parametrus.Bridge
{
    /// <summary>Finds and starts the host program (FreeCAD, Blender) on Windows and Linux.</summary>
    public static class HostProgram
    {
        public static bool IsWindows => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

        /// <summary>First existing file of: env variable, the given candidates, the names on PATH, AppImages in ~/Applications and ~/Downloads.</summary>
        public static string Find(string envVar, IEnumerable<string> candidates, params string[] names)
        {
            var env = string.IsNullOrEmpty(envVar) ? null : Parametrus.Core.Compat.LegacyNames.Env(envVar);
            if (!string.IsNullOrEmpty(env) && File.Exists(env)) return env;
            var hit = (candidates ?? Enumerable.Empty<string>()).FirstOrDefault(File.Exists);
            if (hit != null) return hit;
            var path = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Where(p => p.Length > 0);
            foreach (var dir in path)
                foreach (var n in names)
                {
                    var f = Path.Combine(dir, IsWindows && !n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? n + ".exe" : n);
                    if (File.Exists(f)) return f;
                }
            if (!IsWindows)
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                foreach (var d in new[] { "Applications", "Downloads", "bin", ".local/bin" }.Select(x => Path.Combine(home, x)).Where(Directory.Exists))
                    foreach (var n in names)
                    {
                        var app = Directory.GetFiles(d, "*.AppImage").Where(f => Path.GetFileName(f).StartsWith(n, StringComparison.OrdinalIgnoreCase)).OrderByDescending(f => f).FirstOrDefault();
                        if (app != null) return app;
                    }
            }
            return null;
        }

        /// <summary>
        /// Refreshes an already installed addon folder from the embedded resources (prefix "name/") when a file differs,
        /// so a new Parametrus never talks to an old addon. Folders without the addon are left alone. Returns the updated folders.
        /// </summary>
        public static List<string> UpdateInstalled(System.Reflection.Assembly asm, string prefix, IEnumerable<string> addonDirs)
        {
            var updated = new List<string>();
            var res = asm.GetManifestResourceNames().Where(r => r.StartsWith(prefix, StringComparison.Ordinal)).ToList();
            foreach (var dir in addonDirs.Where(Directory.Exists))
            {
                try
                {
                    bool changed = false;
                    foreach (var r in res)
                    {
                        byte[] data;
                        using (var s = asm.GetManifestResourceStream(r))
                        using (var m = new MemoryStream()) { s.CopyTo(m); data = m.ToArray(); }
                        var f = Path.Combine(dir, r.Substring(prefix.Length));
                        if (File.Exists(f) && File.ReadAllBytes(f).SequenceEqual(data)) continue;
                        File.WriteAllBytes(f, data);
                        changed = true;
                    }
                    if (changed) updated.Add(dir);
                }
                catch { /* read-only or locked: the version check on the node reports it */ }
            }
            return updated;
        }

        /// <summary>
        /// Installs the addon into every given folder (creating it) and refreshes changed files of existing copies.
        /// <paramref name="marker"/> is a file of the addon that tells whether it was there before. Returns the folders
        /// where the addon was newly installed.
        /// </summary>
        public static List<string> EnsureInstalled(System.Reflection.Assembly asm, string prefix, IEnumerable<string> addonDirs, string marker)
        {
            var dirs = addonDirs.Distinct().ToList();
            var before = dirs.Where(d => File.Exists(Path.Combine(d, marker))).ToList();
            foreach (var d in dirs.Except(before))
                try { Directory.CreateDirectory(d); } catch { /* no rights: skipped */ }
            UpdateInstalled(asm, prefix, dirs);
            foreach (var d in dirs.Where(d => File.Exists(Path.Combine(d, marker)))) RemoveLegacyAddon(d, marker);
            return dirs.Except(before).Where(d => File.Exists(Path.Combine(d, marker))).ToList();
        }

        /// <summary>
        /// The addon was called "NodusBridge" / "nodus_bridge" before the rename to Parametrus: the old folder next to the new one is
        /// removed (otherwise two bridges would start and fight for the same port).
        /// </summary>
        private static void RemoveLegacyAddon(string newDir, string marker)
        {
            try
            {
                var legacy = Path.Combine(Path.GetDirectoryName(newDir) ?? "", Path.GetFileName(newDir).Replace("Parametrus", "Nodus").Replace("parametrus", "nodus"));
                var legacyMarker = marker.Replace("parametrus", "nodus");
                if (!string.Equals(legacy, newDir, StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(legacy, legacyMarker)))
                    Directory.Delete(legacy, true);
            }
            catch { /* locked or read-only: left as it is */ }
        }

        /// <summary>Starts the program detached (Windows: shell execute, Linux: direct).</summary>
        public static string Start(string exe, string args = "")
        {
            try
            {
                Process.Start(new ProcessStartInfo(exe, args ?? "") { UseShellExecute = IsWindows });
                return "Started " + exe + (string.IsNullOrEmpty(args) ? "" : " " + args);
            }
            catch (Exception ex) { return $"Could not start {exe}: {ex.Message}"; }
        }
    }
}
