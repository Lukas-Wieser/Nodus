// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Parametrus.Core.Data;
using Parametrus.Core.Graph;

namespace Parametrus.Cli
{
    /// <summary>parametrus-cli: node catalogue and validation of .prmtrs files, without a CAD program (see AGENTS.md).</summary>
    public static class Program
    {
        private const string Usage = @"parametrus-cli - check and explore Parametrus graph files without a CAD program

  validate <file.prmtrs>... [options]   check files (exit code 0 = no errors, 1 = errors)
      --host tekla|freecad|blender     also report nodes that do not exist in that host program
      --solve                          solve without host program (host nodes off; runs script code!)
      --print                          with --solve: print the outputs of every node
      --strict                         warnings count as errors
      --no-scripts                     do not compile C#/Python script nodes
      --json                           machine readable result
  list [text] [--host h]               nodes whose name/id/keywords contain the text
  describe <node-id>                   ports, types, defaults and state of one node (JSON)
  catalog [-o file]                    catalogue of all nodes as JSON (docs/node-catalog.json)

Run from the repository:  dotnet run --project src/Parametrus.Cli -- validate my.prmtrs";

        public static int Main(string[] args)
        {
            Parametrus.Core.Compat.LegacyNames.MigrateAppData();
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Console.OutputEncoding = Encoding.UTF8;
            if (args.Length == 0 || args[0] == "-h" || args[0] == "--help" || args[0] == "help") { Console.WriteLine(Usage); return args.Length == 0 ? 2 : 0; }
            try
            {
                var rest = args.Skip(1).ToList();
                switch (args[0])
                {
                    case "validate": return Validate(rest);
                    case "catalog": return Catalog(rest);
                    case "list": return List(rest);
                    case "describe": return Describe(rest);
                    default:
                        Console.Error.WriteLine($"Unknown command '{args[0]}'.\n\n{Usage}");
                        return 2;
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("error: " + ex.Message);
                return 2;
            }
        }

        private static bool Flag(List<string> a, string name) => a.Remove(name);

        private static string Option(List<string> a, params string[] names)
        {
            for (int i = 0; i < a.Count - 1; i++)
                if (names.Contains(a[i]))
                {
                    var v = a[i + 1];
                    a.RemoveRange(i, 2);
                    return v;
                }
            return null;
        }

        private static string HostOption(List<string> a)
        {
            var h = Option(a, "--host")?.ToLowerInvariant();
            if (h != null && !NodeLibraries.Hosts.Contains(h)) throw new ArgumentException($"--host must be one of {string.Join(", ", NodeLibraries.Hosts)}.");
            return h;
        }

        private static int Validate(List<string> a)
        {
            var opt = new ValidationOptions { Host = HostOption(a), Solve = Flag(a, "--solve") };
            bool print = Flag(a, "--print"), json = Flag(a, "--json"), strict = Flag(a, "--strict");
            if (Flag(a, "--no-scripts")) opt.CheckScripts = false;
            if (a.Count == 0) throw new ArgumentException("validate: no file given.");
            if (a.FirstOrDefault(x => x.StartsWith("--")) is string unknown) throw new ArgumentException($"Unknown option '{unknown}'.");

            NodeLibraries.RegisterAll();
            bool failed = false;
            var results = new JsonArray();
            foreach (var file in a)
            {
                var res = GraphValidator.Validate(File.ReadAllText(file), opt);
                if (opt.Solve && res.Ok) GraphValidator.SolveWithoutHost(res);
                bool bad = res.Errors > 0 || strict && res.Warnings > 0;
                failed |= bad;
                if (json)
                {
                    var o = new JsonObject
                    {
                        ["file"] = file, ["ok"] = !bad, ["errors"] = res.Errors, ["warnings"] = res.Warnings,
                        ["issues"] = new JsonArray(res.Issues.Select(i => (JsonNode)i.ToJson()).ToArray()),
                    };
                    if (print && opt.Solve && res.Graph != null) o["outputs"] = OutputsJson(res);
                    results.Add(o);
                    continue;
                }
                foreach (var p in NodeLibraries.Problems) Console.WriteLine("note    " + p);
                foreach (var i in res.Issues) Console.WriteLine(i);
                if (print && opt.Solve && res.Graph != null) PrintOutputs(res);
                int nodes = res.Graph?.Nodes.Count ?? 0, wires = res.Graph?.Wires.Count() ?? 0;
                Console.WriteLine($"{file}: {(bad ? "FAILED" : "ok")} - {res.Errors} error(s), {res.Warnings} warning(s); {nodes} nodes, {wires} wires{(opt.Solve && res.Ok ? ", solved" : "")}.");
            }
            if (json) Console.WriteLine((a.Count == 1 ? results[0] : results).ToJsonString(Json.Pretty));
            return failed ? 1 : 0;
        }

        private static IEnumerable<Node> Ordered(ValidationResult res) =>
            res.NodesById.Values.Distinct().OrderBy(n => n.X).ThenBy(n => n.Y);

        private static void PrintOutputs(ValidationResult res)
        {
            foreach (var n in Ordered(res))
            {
                if (n.Outputs.Count == 0 || !n.Enabled) continue;
                Console.WriteLine($"output  '{n.DisplayName}' ({n.Info.Id})");
                foreach (var o in n.Outputs)
                    Console.WriteLine($"          {o.Name}: {Summary(o.Data)}");
            }
        }

        private static JsonArray OutputsJson(ValidationResult res)
        {
            var arr = new JsonArray();
            var ids = res.NodesById.ToDictionary(kv => kv.Value, kv => kv.Key);
            foreach (var n in Ordered(res))
            {
                if (n.Outputs.Count == 0 || !n.Enabled) continue;
                var jo = new JsonObject();
                foreach (var o in n.Outputs) jo[o.Name] = Summary(o.Data);
                arr.Add(new JsonObject { ["node"] = ids[n], ["name"] = n.DisplayName, ["type"] = n.Info.Id, ["outputs"] = jo });
            }
            return arr;
        }

        private static string Summary(DataTree t)
        {
            if (t == null || t.IsEmpty) return "(empty)";
            var items = t.AllData().ToList();
            var first = string.Join(", ", items.Take(6).Select(x => x == null ? "null" : DisplayFormatter.Format(x)));
            return $"{items.Count} item(s) in {t.BranchCount} branch(es) {string.Join(" ", t.Paths.Take(4).Select(p => p.ToString()))}{(t.BranchCount > 4 ? " ..." : "")}: {first}{(items.Count > 6 ? ", ..." : "")}";
        }

        private static int Catalog(List<string> a)
        {
            var file = Option(a, "-o", "--out");
            var json = NodeCatalog.BuildJson();
            foreach (var p in NodeLibraries.Problems) Console.Error.WriteLine("note: " + p);
            if (file == null) Console.Write(json);
            else
            {
                File.WriteAllText(file, json);
                Console.WriteLine($"{NodeCatalog.Nodes().Count()} nodes written to {file}");
            }
            return 0;
        }

        private static int List(List<string> a)
        {
            var host = HostOption(a);
            NodeLibraries.RegisterAll();
            var text = string.Join(" ", a);
            foreach (var i in NodeCatalog.Nodes().Where(i => !i.Hidden && i.Matches(text)))
            {
                var h = NodeLibraries.HostOf(i);
                if (host != null && h != null && h != host) continue;
                Node n;
                try { n = NodeRegistry.Create(i.Id); } catch { continue; }
                var ins = string.Join(", ", n.Inputs.Select(p => p.Name + (p.IsRequired ? "*" : "")));
                var outs = string.Join(", ", n.Outputs.Select(p => p.Name));
                Console.WriteLine($"{i.Id,-34} {i.Name}  ({ins}) -> ({outs})");
            }
            return 0;
        }

        private static int Describe(List<string> a)
        {
            if (a.Count != 1) throw new ArgumentException("describe: give one node id, e.g. 'describe std.math.add'.");
            NodeLibraries.RegisterAll();
            var info = NodeRegistry.Find(a[0]) ?? NodeRegistry.Find(Parametrus.Core.Hosting.HostNodes.Resolve(a[0]));
            if (info == null && Parametrus.Core.Serialization.GraphSerializer.RenamedIds.TryGetValue(a[0], out var renamed)) info = NodeRegistry.Find(renamed);
            if (info == null) { Console.Error.WriteLine($"Unknown node id '{a[0]}'. Try: parametrus-cli list <text>"); return 1; }
            Console.WriteLine(NodeCatalog.Describe(info).ToJsonString(Json.Pretty));
            return 0;
        }
    }
}
