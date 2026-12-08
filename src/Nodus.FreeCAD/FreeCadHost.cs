// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using Nodus.Bridge;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Nodus.Core.Graph;
using Nodus.Core.Hosting;

namespace Nodus.FreeCAD
{
    /// <summary>Host adapter of Nodus.</summary>
    public sealed class FreeCadHost : HostAdapterBase
    {
        public override string Name => "FreeCAD";
        public override string NodeIdPrefix => "freecad.";
        protected override IEnumerable<string> RunExcluded => new[] { "freecad.model.delete", "freecad.doc.save" };

        public override bool CheckConnection(out string detail)
        {
            var ok = FreeCadContext.IsConnected;
            var p = FreeCadContext.LastPing;
            var vp = ok ? FreeCadContext.Connection.VersionProblem : null;
            detail = ok ? vp ?? $"FreeCAD {(string)p?["freecad"]}, bridge {(string)p?["bridge"]}, document {(string)p?["doc"]?["label"] ?? "none"}" : FreeCadContext.LastError;
            return ok && vp == null;
        }

        public override string Diagnostics()
        {
            var sb = new StringBuilder();
            var c = FreeCadContext.Client;
            sb.AppendLine($"Bridge address: {c.HostName}:{c.Port} (env NODUS_FREECAD_HOST / NODUS_FREECAD_PORT)");
            sb.AppendLine(FreeCadContext.IsConnected ? "Bridge answers: " + FreeCadContext.LastPing?.ToJsonString() : "Bridge not reachable: " + FreeCadContext.LastError);
            sb.AppendLine();
            sb.AppendLine("FreeCAD user Mod folders (bridge installed?):");
            foreach (var m in BridgeInstaller.ModFolders()) sb.AppendLine($"  {m}  {(File.Exists(Path.Combine(m, "NodusBridge", "nodus_bridge.py")) ? "installed" : "-")}");
            var exe = BridgeInstaller.FindFreeCad();
            sb.AppendLine("FreeCAD program: " + (exe ?? "not found (env NODUS_FREECAD_EXE)"));
            return sb.ToString();
        }

        public override IEnumerable<HostCommand> Commands => new[]
        {
            new HostCommand("FreeCAD: _start FreeCAD", BridgeInstaller.StartFreeCad, "Starts FreeCAD (the bridge starts with it) with an empty document.", briefMessage: true),
            new HostCommand("FreeCAD: identical members as _links on/off", () => Nodus.Bridge.BridgeSettings.ToggleShare("FreeCAD", "App::Link to one hidden master"),
                "On (default): beams/columns with the same section, length and attributes link to one shared master – much faster for big models."),
        };
    }

    /// <summary>Installs the embedded NodusBridge addon into FreeCAD and finds/starts FreeCAD.</summary>
    public static class BridgeInstaller
    {
        /// <summary>User Mod folders of FreeCAD: 1.0 uses &lt;AppData&gt;/FreeCAD/Mod, 1.1+ a folder per version
        /// (&lt;AppData&gt;/FreeCAD/v1-1/Mod, v26-3/Mod ...); Linux ~/.local/share/FreeCAD/...</summary>
        public static IEnumerable<string> ModFolders()
        {
            var roots = new List<string>();
            var env = Environment.GetEnvironmentVariable("NODUS_FREECAD_MOD");
            if (!string.IsNullOrEmpty(env)) { yield return env; yield break; }
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (HostProgram.IsWindows && !string.IsNullOrEmpty(appData)) roots.Add(Path.Combine(appData, "FreeCAD"));
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(home)) roots.Add(Path.Combine(home, ".local", "share", "FreeCAD"));
            foreach (var r in roots.Distinct())
                foreach (var m in ModFoldersIn(r)) yield return m;
        }

        /// <summary>Mod folders below one FreeCAD user data folder: Mod and every version folder vMAJOR-MINOR/Mod.</summary>
        public static IEnumerable<string> ModFoldersIn(string root)
        {
            if (!Directory.Exists(root)) yield break;
            yield return Path.Combine(root, "Mod");
            foreach (var v in Directory.GetDirectories(root, "v*-*").OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                if (System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(v), @"^v\d+-\d+$")) yield return Path.Combine(v, "Mod");
        }

        /// <summary>Writes the addon files (embedded in this assembly) to <paramref name="modFolder"/>/NodusBridge.</summary>
        public static string InstallTo(string modFolder)
        {
            var dir = Path.Combine(modFolder, "NodusBridge");
            Directory.CreateDirectory(dir);
            var asm = typeof(BridgeInstaller).Assembly;
            int n = 0;
            foreach (var res in asm.GetManifestResourceNames().Where(r => r.StartsWith("NodusBridge/", StringComparison.Ordinal)))
            {
                using (var s = asm.GetManifestResourceStream(res))
                using (var f = File.Create(Path.Combine(dir, res.Substring("NodusBridge/".Length)))) s.CopyTo(f);
                n++;
            }
            return dir + $" ({n} files)";
        }

        /// <summary>Updates installed copies of the addon (start of Nodus).</summary>
        public static List<string> UpdateInstalled() =>
            HostProgram.UpdateInstalled(typeof(BridgeInstaller).Assembly, "NodusBridge/",
                ModFolders().Select(f => Path.Combine(f, "NodusBridge")).Where(d => File.Exists(Path.Combine(d, "nodus_bridge.py"))));

        /// <summary>Default user Mod folder when FreeCAD has never been started (no user data folder yet).</summary>
        public static string DefaultModFolder() => HostProgram.IsWindows
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FreeCAD", "Mod")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "FreeCAD", "Mod");

        /// <summary>
        /// Start of Nodus: installs the addon into every FreeCAD user Mod folder that lacks it and updates the others.
        /// Without any FreeCAD user folder it installs to the default one, but only if FreeCAD is found on this computer.
        /// </summary>
        public static List<string> EnsureInstalled()
        {
            var mods = ModFolders().ToList();
            if (mods.Count == 0 && FindFreeCad() != null) mods.Add(DefaultModFolder());
            return HostProgram.EnsureInstalled(typeof(BridgeInstaller).Assembly, "NodusBridge/",
                mods.Select(f => Path.Combine(f, "NodusBridge")), "nodus_bridge.py");
        }

        public static string FindFreeCad()
        {
            var cands = new List<string>();
            foreach (var pf in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs") })
            {
                if (string.IsNullOrEmpty(pf) || !Directory.Exists(pf)) continue;
                foreach (var d in Directory.GetDirectories(pf, "FreeCAD*").OrderByDescending(x => x))
                    cands.Add(Path.Combine(d, "bin", "freecad.exe"));
            }
            cands.AddRange(new[] { "/usr/bin/freecad", "/usr/local/bin/freecad", "/usr/bin/FreeCAD", "/snap/bin/freecad", "/var/lib/flatpak/exports/bin/org.freecad.FreeCAD" });
            return HostProgram.Find("NODUS_FREECAD_EXE", cands, "freecad", "FreeCAD");
        }

        public static string StartFreeCad()
        {
            var exe = FindFreeCad();
            if (FreeCadContext.Connection.IsConnected) return "FreeCAD with the Nodus bridge is already running; no second FreeCAD started.";   // it would find the bridge port taken
            if (exe == null) return "FreeCAD not found. Set NODUS_FREECAD_EXE to the FreeCAD program (freecad.exe, /usr/bin/freecad or the AppImage).";
            try { EnsureInstalled(); } catch { /* the connection check reports a missing bridge */ }
            Environment.SetEnvironmentVariable("NODUS_NEW_DOCUMENT", "1");   // the addon opens an empty document (child inherits it)
            try { return HostProgram.Start(exe); }
            finally { Environment.SetEnvironmentVariable("NODUS_NEW_DOCUMENT", null); }
        }
    }
}
