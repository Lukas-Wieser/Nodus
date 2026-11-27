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
using System.Text;
using System.Text.Json.Nodes;
using Nodus.Bridge;
using Nodus.Core.Data;
using Nodus.Core.Graph;
using Nodus.Core.Hosting;
using Nodus.Core.Serialization;

namespace Nodus.Blender
{
    /// <summary>Reference to a Blender object (by name; Blender keeps names unique per file).</summary>
    public sealed class BlObject : IEquatable<BlObject>
    {
        public BlObject(string name, string type = null, string kind = null) { Name = name ?? ""; Type = type ?? ""; Kind = kind ?? ""; }

        public string Name { get; }
        /// <summary>Blender type: MESH, CURVE, ...</summary>
        public string Type { get; }
        /// <summary>What Nodus created it as: Beam, Column, Plate, Box, ... (empty for other objects).</summary>
        public string Kind { get; }

        public static BlObject FromJson(JsonNode n)
        {
            if (!(n is JsonObject o)) return null;
            if (o["$obj"] is JsonObject inner) o = inner;
            var name = (string)o["name"];
            return name == null ? null : new BlObject(name, (string)o["type"], (string)o["kind"]);
        }

        public bool Equals(BlObject other) => other != null && other.Name == Name;
        public override bool Equals(object obj) => Equals(obj as BlObject);
        public override int GetHashCode() => Name.GetHashCode();
        public override string ToString() => (string.IsNullOrEmpty(Kind) ? (Type.Length > 0 ? char.ToUpper(Type[0]) + Type.Substring(1).ToLowerInvariant() : "Object") : Kind) + $" '{Name}'";
    }

    public sealed class BlenderLibrary : INodeLibrary
    {
        public string Name => "Blender";

        public void Initialize()
        {
            ValueConverter.Register((object value, Type target, out object result) =>
            {
                result = null;
                if (target == typeof(BlObject) && value is string s && !string.IsNullOrWhiteSpace(s)) { result = new BlObject(s.Trim()); return true; }
                if (target == typeof(string) && value is BlObject b) { result = b.Name; return true; }
                return false;
            });
            DisplayFormatter.Register(o => o is BlObject b ? b.ToString() : null);
            ValueSerializer.Register("blobj", o => o is BlObject, o => ((BlObject)o).Name, s => new BlObject(s));
        }
    }

    public static class BlenderContext
    {
        public const int DefaultPort = 47801;

        public static readonly BridgeConnection Connection = new BridgeConnection("Blender",
            () => new BridgeClient(Environment.GetEnvironmentVariable("NODUS_BLENDER_HOST") ?? "127.0.0.1",
                                   BridgeClient.PortFromEnvironment("NODUS_BLENDER_PORT", DefaultPort), "Blender"),
            "Start Blender with the Nodus Bridge addon enabled (Solution > Blender: install bridge addon / start Blender).");
    }

    /// <summary>Blender side of the shared bridge nodes.</summary>
    public sealed class BlenderBinding : IBridgeBinding<BlObject>
    {
        public BridgeConnection Connection => BlenderContext.Connection;
        public BlObject Parse(JsonNode n) => BlObject.FromJson(n);
        public BlObject FromKey(string key) => new BlObject(key);
        public string KeyOf(BlObject obj) => obj.Name;
        public string LabelOf(BlObject obj) => obj.Name;
        public string PythonTemplate => "# x, y: inputs; bpy, scene, Vector, Matrix; SCALE = metres per mm\nresult = [o.name for o in scene.objects]";
        public string Describe(JsonNode p) => $"Blender {(string)p?["blender"]}, bridge {(string)p?["bridge"]}{((bool?)p?["gui"] == false ? " (background)" : "")}";
    }

    /// <summary>Host adapter of Nodus.</summary>
    public sealed class BlenderHost : HostAdapterBase
    {
        public override string Name => "Blender";
        public override string NodeIdPrefix => "blender.";
        protected override IEnumerable<string> RunExcluded => new[] { "blender.object.delete", "blender.scene.save" };

        public override bool CheckConnection(out string detail)
        {
            var c = BlenderContext.Connection;
            var ok = c.IsConnected;
            detail = ok ? c.VersionProblem ?? new BlenderBinding().Describe(c.LastPing) : c.LastError;
            return ok && c.VersionProblem == null;
        }

        public override string Diagnostics()
        {
            var c = BlenderContext.Connection;
            var sb = new StringBuilder();
            sb.AppendLine($"Bridge address: {c.Client.HostName}:{c.Client.Port} (env NODUS_BLENDER_HOST / NODUS_BLENDER_PORT)");
            sb.AppendLine(c.IsConnected ? "Bridge answers: " + c.LastPing?.ToJsonString() : "Bridge not reachable: " + c.LastError);
            sb.AppendLine();
            sb.AppendLine("Blender addon folders (bridge installed?):");
            foreach (var d in BlenderInstaller.AddonFolders()) sb.AppendLine($"  {d}  {(File.Exists(Path.Combine(d, "nodus_bridge", "bridge.py")) ? "installed" : "-")}");
            sb.AppendLine("Blender program: " + (BlenderInstaller.FindBlender() ?? "not found (env NODUS_BLENDER_EXE)"));
            return sb.ToString();
        }

        public override IEnumerable<HostCommand> Commands => new[]
        {
            new HostCommand("Blender: _install bridge addon", BlenderInstaller.Install, "Copies the Nodus Bridge addon into Blender's addon folder."),
            new HostCommand("Blender: _start Blender with bridge", BlenderInstaller.StartBlender, "Starts Blender with the Nodus Bridge addon enabled.", briefMessage: true),
            new HostCommand("Blender: identical members share _mesh on/off", () => Nodus.Bridge.BridgeSettings.ToggleShare("Blender", "linked mesh data"),
                "On (default): beams/columns with the same section, length and material use one mesh – faster and smaller files."),
        };
    }

    public static class BlenderInstaller
    {
        /// <summary>&lt;AppData&gt;/Blender Foundation/Blender/&lt;version&gt;/scripts/addons (Windows) or ~/.config/blender/&lt;version&gt;/scripts/addons.</summary>
        public static IEnumerable<string> AddonFolders()
        {
            var env = Environment.GetEnvironmentVariable("NODUS_BLENDER_ADDONS");
            if (!string.IsNullOrEmpty(env)) { yield return env; yield break; }
            var roots = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Blender Foundation", "Blender"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "blender"),
            };
            foreach (var r in roots.Distinct())
            {
                if (!Directory.Exists(r)) continue;
                foreach (var v in Directory.GetDirectories(r).Where(d => char.IsDigit(Path.GetFileName(d)[0])))
                    yield return Path.Combine(v, "scripts", "addons");
            }
        }

        public static string InstallTo(string addonFolder)
        {
            var dir = Path.Combine(addonFolder, "nodus_bridge");
            Directory.CreateDirectory(dir);
            var asm = typeof(BlenderInstaller).Assembly;
            int n = 0;
            foreach (var res in asm.GetManifestResourceNames().Where(r => r.StartsWith("nodus_bridge/", StringComparison.Ordinal)))
            {
                using (var s = asm.GetManifestResourceStream(res))
                using (var f = File.Create(Path.Combine(dir, res.Substring("nodus_bridge/".Length)))) s.CopyTo(f);
                n++;
            }
            return dir + $" ({n} files)";
        }

        public static string Install()
        {
            try
            {
                var targets = AddonFolders().ToList();
                if (targets.Count == 0) return "No Blender settings folder found. Start Blender once, then install again (or set NODUS_BLENDER_ADDONS).";
                var done = targets.Select(InstallTo).ToList();
                return "Nodus Bridge installed to:\n" + string.Join("\n", done) +
                       "\n\nIn Blender: Edit > Preferences > Add-ons, search 'Nodus', enable it (once). Or use 'Blender: start Blender with bridge'.";
            }
            catch (Exception ex) { return "Install failed: " + ex.Message; }
        }

        public static string FindBlender()
        {
            var cands = new List<string>();
            var bf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) ?? "", "Blender Foundation");
            if (Directory.Exists(bf))
                foreach (var d in Directory.GetDirectories(bf, "Blender*").OrderByDescending(x => x)) cands.Add(Path.Combine(d, "blender.exe"));
            cands.AddRange(new[] { "/usr/bin/blender", "/usr/local/bin/blender", "/snap/bin/blender", "/var/lib/flatpak/exports/bin/org.blender.Blender" });
            return HostProgram.Find("NODUS_BLENDER_EXE", cands, "blender");
        }

        /// <summary>Updates installed copies of the addon (start of Nodus).</summary>
        public static List<string> UpdateInstalled() =>
            HostProgram.UpdateInstalled(typeof(BlenderInstaller).Assembly, "nodus_bridge/",
                AddonFolders().Select(f => Path.Combine(f, "nodus_bridge")).Where(d => File.Exists(Path.Combine(d, "bridge.py"))));

        /// <summary>Starts Blender with the bridge and an empty scene (no default cube, camera or light).</summary>
        public static string StartBlender()
        {
            var exe = FindBlender();
            if (BlenderContext.Connection.IsConnected) return "Blender with the Nodus bridge is already running; no second Blender started.";   // it would find the bridge port taken
            if (exe == null) return "Blender not found. Set NODUS_BLENDER_EXE to the Blender program (blender.exe or /usr/bin/blender).";
            return HostProgram.Start(exe, "--addons nodus_bridge --python-expr \"import nodus_bridge.bridge as b; b.empty_scene()\"");
        }
    }
}
