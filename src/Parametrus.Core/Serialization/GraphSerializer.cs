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
using System.Text.Json;
using System.Text.Json.Nodes;
using Parametrus.Core.Data;
using Parametrus.Core.Geometry;
using Parametrus.Core.Graph;

namespace Parametrus.Core.Serialization
{
    /// <summary>Serializes values stored in persistent data. Libraries may register additional handlers.</summary>
    public static class ValueSerializer
    {
        public sealed class Handler
        {
            public string Tag;
            public Func<object, bool> CanWrite;
            public Func<object, string> Write;
            public Func<string, object> Read;
        }

        private static readonly List<Handler> _handlers = new List<Handler>();
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        static ValueSerializer()
        {
            Register("num", o => o is double || o is float || o is decimal, o => Convert.ToDouble(o, Inv).ToString("R", Inv), s => double.Parse(s, Inv));
            Register("int", o => o is int || o is long || o is short, o => Convert.ToInt64(o, Inv).ToString(Inv), s => { var l = long.Parse(s, Inv); return l >= int.MinValue && l <= int.MaxValue ? (object)(int)l : l; });
            Register("bool", o => o is bool, o => (bool)o ? "1" : "0", s => s == "1");
            Register("str", o => o is string, o => (string)o, s => s);
            Register("pt", o => o is Point3, o => { var p = (Point3)o; return Fmt(p.X, p.Y, p.Z); }, s => { var v = Nums(s); return new Point3(v[0], v[1], v[2]); });
            Register("vec", o => o is Vector3, o => { var p = (Vector3)o; return Fmt(p.X, p.Y, p.Z); }, s => { var v = Nums(s); return new Vector3(v[0], v[1], v[2]); });
            Register("iv", o => o is Interval, o => { var i = (Interval)o; return Fmt(i.Min, i.Max); }, s => { var v = Nums(s); return new Interval(v[0], v[1]); });
            Register("line", o => o is Line3, o => { var l = (Line3)o; return Fmt(l.Start.X, l.Start.Y, l.Start.Z, l.End.X, l.End.Y, l.End.Z); },
                s => { var v = Nums(s); return new Line3(new Point3(v[0], v[1], v[2]), new Point3(v[3], v[4], v[5])); });
            Register("pln", o => o is Plane3, o => { var p = (Plane3)o; return Fmt(p.Origin.X, p.Origin.Y, p.Origin.Z, p.XAxis.X, p.XAxis.Y, p.XAxis.Z, p.YAxis.X, p.YAxis.Y, p.YAxis.Z); },
                s => { var v = Nums(s); return new Plane3(new Point3(v[0], v[1], v[2]), new Vector3(v[3], v[4], v[5]), new Vector3(v[6], v[7], v[8])); });
        }

        private static string Fmt(params double[] v) => string.Join(";", v.Select(d => d.ToString("R", Inv)));
        private static double[] Nums(string s) => s.Split(';').Select(x => double.Parse(x, Inv)).ToArray();

        public static void Register(string tag, Func<object, bool> canWrite, Func<object, string> write, Func<string, object> read)
        {
            lock (_handlers) _handlers.Add(new Handler { Tag = tag, CanWrite = canWrite, Write = write, Read = read });
        }

        public static JsonNode Write(object value)
        {
            if (value == null) return null;
            Handler h;
            lock (_handlers) h = _handlers.FirstOrDefault(x => x.CanWrite(value));
            if (h == null) return new JsonObject { ["t"] = "str", ["v"] = DisplayFormatter.Format(value) };
            return new JsonObject { ["t"] = h.Tag, ["v"] = h.Write(value) };
        }

        public static object Read(JsonNode node)
        {
            if (node == null) return null;
            // bare values (older .gh imports wrote e.g. "LEFT" instead of {"t":"str","v":"LEFT"})
            if (node is JsonValue jv)
            {
                if (jv.TryGetValue<string>(out var str)) return str;
                if (jv.TryGetValue<bool>(out var bo)) return bo;
                if (jv.TryGetValue<int>(out var iv)) return iv;
                if (jv.TryGetValue<double>(out var dv)) return dv;
                return jv.ToJsonString();
            }
            var tag = (string)node["t"];
            var v = (string)node["v"];
            Handler h;
            lock (_handlers) h = _handlers.FirstOrDefault(x => x.Tag == tag);
            return h == null ? v : h.Read(v);
        }

        public static JsonObject WriteTree(DataTree tree)
        {
            var o = new JsonObject();
            foreach (var kv in tree)
            {
                var arr = new JsonArray();
                foreach (var item in kv.Value) arr.Add(Write(item));
                o[kv.Key.ToString()] = arr;
            }
            return o;
        }

        public static DataTree ReadTree(JsonObject o)
        {
            var t = new DataTree();
            if (o == null) return t;
            foreach (var kv in o)
            {
                var path = DataPath.Parse(kv.Key);
                t.EnsureBranch(path);
                if (kv.Value is JsonArray arr)
                    foreach (var item in arr) t.Add(Read(item), path);
            }
            return t;
        }
    }

    public sealed class LoadResult
    {
        public NodeGraph Graph { get; internal set; }
        public List<string> Warnings { get; } = new List<string>();
    }

    /// <summary>JSON file format (*.prmtrs) for graphs.</summary>
    public static class GraphSerializer
    {
        /// <summary>Renamed node ids, so older files still load.</summary>
        private static readonly System.Collections.Generic.Dictionary<string, string> LegacyIds = new System.Collections.Generic.Dictionary<string, string>
        {
            ["std.tree.flatten"] = "std.tree.collapse",
            ["std.tree.graft"] = "std.tree.separate",
            ["std.tree.entwine"] = "std.tree.inputbranches",
            ["core.input.panel"] = "core.input.textbox",
            ["core.input.valuelist"] = "core.input.valuepicker",
            ["std.geo.amplitude"] = "std.geo.scalevector",
            ["std.geo.cullduplicates"] = "std.geo.uniquepoints",
            ["std.geo.deconstructline"] = "std.geo.lineprops",
            ["std.geo.deconstructplane"] = "std.geo.planeprops",
            ["std.geo.deconstructpoint"] = "std.geo.pointcoords",
            ["std.geo.divideline"] = "std.geo.dividecount",
            ["std.geo.evaluateline"] = "std.geo.pointonline",
            ["std.geo.explodepolyline"] = "std.geo.polylineparts",
            ["std.geo.linesdl"] = "std.geo.linedir",
            ["std.geo.plane"] = "std.geo.planeaxes",
            ["std.geo.point"] = "std.geo.pointxyz",
            ["std.geo.vector"] = "std.geo.vectorxyz",
            ["std.geo.vector2pt"] = "std.geo.vectorbetween",
            ["std.list.clean"] = "std.list.removenulls",
            ["std.list.crossref"] = "std.list.combinations",
            ["std.list.dispatch"] = "std.list.splitmask",
            ["std.list.duplicate"] = "std.list.repeateach",
            ["std.list.insert"] = "std.list.insertat",
            ["std.list.item"] = "std.list.getitem",
            ["std.list.length"] = "std.list.count",
            ["std.list.partition"] = "std.list.chunk",
            ["std.list.repeat"] = "std.list.repeatto",
            ["std.list.replace"] = "std.list.replaceat",
            ["std.list.reverse"] = "std.list.reverseorder",
            ["std.list.shift"] = "std.list.rotate",
            ["std.list.sort"] = "std.list.sortitems",
            ["std.list.split"] = "std.list.splitat",
            ["std.list.sublist"] = "std.list.slice",
            ["std.list.weave"] = "std.list.interleave",
            ["std.logic.isnull"] = "std.logic.isvalid",
            ["std.math.constructdomain"] = "std.math.domain",
            ["std.math.deconstructdomain"] = "std.math.domainbounds",
            ["std.math.expression"] = "std.math.formula",
            ["std.math.range"] = "std.math.dividedomain",
            ["std.math.remap"] = "std.math.mapvalue",
            ["std.math.series"] = "std.math.sequence",
            ["std.text.concat"] = "std.text.combine",
            ["std.tree.branch"] = "std.tree.getbranch",
            ["std.tree.clean"] = "std.tree.removeempty",
            ["std.tree.deconstructpath"] = "std.tree.pathindices",
            ["std.tree.flip"] = "std.tree.transpose",
            ["std.tree.info"] = "std.tree.structure",
            ["std.tree.item"] = "std.tree.itemat",
            ["std.tree.match"] = "std.tree.reshape",
            ["std.tree.merge"] = "std.tree.combine",
            ["std.tree.path"] = "std.tree.makepath",
            ["std.tree.prune"] = "std.tree.filtersize",
            ["std.tree.remap"] = "std.tree.mappaths",
            ["std.tree.shiftpaths"] = "std.tree.droplevels",
            ["std.tree.simplify"] = "std.tree.stripprefix",
            ["std.tree.split"] = "std.tree.filterpaths",
            ["std.tree.trim"] = "std.tree.droplast",
        };

        /// <summary>Old node id -> current node id (files with old ids still load).</summary>
        public static IReadOnlyDictionary<string, string> RenamedIds => LegacyIds;

        private static string LegacyLacing(string v) => v == "Longest" ? "RepeatLast" : v == "Shortest" ? "Truncate" : v == "Cross" ? "AllCombinations" : v;

        // node fields that the editor changes (taken from the node, not from a placeholder's saved copy)
        private static readonly HashSet<string> EditorFields = new HashSet<string> { "id", "type", "x", "y", "label", "enabled", "collapse", "preview", "color", "previewColor" };

        public const string Format = "parametrus-graph";
        public const int Version = 1;
        public const string FileExtension = ".prmtrs";

        public static string Serialize(NodeGraph graph, IEnumerable<Node> subset = null)
        {
            var nodes = (subset ?? graph.Nodes).ToList();
            var set = new HashSet<Node>(nodes);
            var root = new JsonObject
            {
                ["format"] = Format,
                ["version"] = Version,
            };
            var meta = new JsonObject();
            foreach (var kv in graph.Metadata) meta[kv.Key] = kv.Value;
            root["meta"] = meta;

            var arr = new JsonArray();
            foreach (var n in nodes)
            {
                var jn = new JsonObject
                {
                    ["id"] = n.Id.ToString(),
                    ["type"] = n.Info.Id,
                    ["x"] = n.X,
                    ["y"] = n.Y,
                };
                if (!string.IsNullOrEmpty(n.Label)) jn["label"] = n.Label;
                if (!n.Enabled) jn["enabled"] = false;
                if (n.Collapse != n.DefaultCollapse) jn["collapse"] = n.Collapse;
                if (!n.Preview) jn["preview"] = false;
                if (!string.IsNullOrEmpty(n.Color)) jn["color"] = n.Color;
                if (!string.IsNullOrEmpty(n.PreviewColor)) jn["previewColor"] = n.PreviewColor;
                if (!string.IsNullOrEmpty(n.PresetName)) jn["preset"] = n.PresetName;
                if (n.Lacing != Lacing.RepeatLast) jn["lacing"] = n.Lacing.ToString();
                if (n is IVariableInputs) jn["inputCount"] = n.Inputs.Count;

                var ins = new JsonArray();
                foreach (var i in n.Inputs)
                {
                    var ji = new JsonObject { ["name"] = i.Name };
                    if (!string.IsNullOrEmpty(i.Label)) ji["label"] = i.Label;
                    if (i.Modifier != PortModifier.None) ji["modifier"] = i.Modifier.ToString();
                    if (!string.IsNullOrEmpty(i.Expression)) ji["expression"] = i.Expression;
                    if (i.WireDisplay != WireDisplay.Normal) ji["wires"] = i.WireDisplay.ToString().ToLowerInvariant();
                    ji["data"] = ValueSerializer.WriteTree(i.PersistentData ?? new DataTree());
                    ins.Add(ji);
                }
                jn["inputs"] = ins;
                if (n.Outputs.Any(o => !string.IsNullOrEmpty(o.Label) || o.Modifier != PortModifier.None || !string.IsNullOrEmpty(o.Expression)))
                    jn["outputs"] = new JsonArray(n.Outputs.Select(o =>
                    {
                        var jo = new JsonObject { ["name"] = o.Name };
                        if (!string.IsNullOrEmpty(o.Label)) jo["label"] = o.Label;
                        if (o.Modifier != PortModifier.None) jo["modifier"] = o.Modifier.ToString();
                        if (!string.IsNullOrEmpty(o.Expression)) jo["expression"] = o.Expression;
                        return (JsonNode)jo;
                    }).ToArray());

                if (n is Parametrus.Core.Nodes.MissingNode missingNode)
                {
                    // placeholder: write the node as it was saved (ports, data, state, settings); only layout fields come from the editor
                    foreach (var kv in missingNode.Saved)
                        if (!jn.ContainsKey(kv.Key) && !EditorFields.Contains(kv.Key)) jn[kv.Key] = kv.Value?.DeepClone();
                    jn["inputs"] = missingNode.Saved["inputs"]?.DeepClone() ?? new JsonArray();
                    if (missingNode.Saved["outputs"] != null) jn["outputs"] = missingNode.Saved["outputs"].DeepClone(); else jn.Remove("outputs");
                    if (missingNode.Saved["inputCount"] != null) jn["inputCount"] = missingNode.Saved["inputCount"].DeepClone();
                    arr.Add(jn);
                    continue;
                }

                var state = new Dictionary<string, string>();
                n.WriteState(state);
                if (state.Count > 0)
                {
                    var js = new JsonObject();
                    foreach (var kv in state) js[kv.Key] = kv.Value;
                    jn["state"] = js;
                }
                arr.Add(jn);
            }
            root["nodes"] = arr;

            var wires = new JsonArray();
            foreach (var w in graph.Wires.Where(w => set.Contains(w.Source.Owner) && set.Contains(w.Target.Owner)))
            {
                wires.Add(new JsonObject
                {
                    ["from"] = w.Source.Owner.Id.ToString(),
                    ["output"] = w.Source.Index,
                    ["to"] = w.Target.Owner.Id.ToString(),
                    ["input"] = w.Target.Index,
                });
            }
            root["wires"] = wires;

            var groups = new JsonArray();
            var ids = new HashSet<Guid>(nodes.Select(n => n.Id));
            foreach (var g in graph.Groups.Where(g => g.Members.Count > 0 && g.Members.All(ids.Contains)))
                groups.Add(new JsonObject
                {
                    ["id"] = g.Id.ToString(), ["name"] = g.Name, ["color"] = g.Color,
                    ["members"] = new JsonArray(g.Members.Select(m => (JsonNode)m.ToString()).ToArray()),
                });
            if (groups.Count > 0) root["groups"] = groups;

            // custom components used here travel with the file
            var defs = new Dictionary<string, Parametrus.Core.Nodes.ComponentDefinition>();
            void Collect(IEnumerable<Node> ns)
            {
                foreach (var c in ns.OfType<Parametrus.Core.Nodes.ComponentNode>())
                {
                    if (defs.ContainsKey(c.Definition.Id)) continue;
                    defs[c.Definition.Id] = c.Definition;
                    Collect(c.InnerGraph.Nodes);
                }
            }
            Collect(nodes);
            if (defs.Count > 0) root["components"] = new JsonArray(defs.Values.Select(d => (JsonNode)d.ToJsonObject()).ToArray());
            return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        }

        public static LoadResult Deserialize(string json, NodeGraph into = null, bool newIds = false, double offsetX = 0, double offsetY = 0)
        {
            var res = new LoadResult { Graph = into ?? new NodeGraph() };
            var root = JsonNode.Parse(json) as JsonObject ?? throw new FormatException("Invalid graph file.");
            var fmt = (string)root["format"];
            if (fmt != Format && fmt != Parametrus.Core.Compat.LegacyNames.GraphFormat) throw new FormatException("Not a Parametrus graph file.");

            if (root["meta"] is JsonObject meta)
                foreach (var kv in meta) res.Graph.Metadata[kv.Key] = (string)kv.Value;

            foreach (var jc in (root["components"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
            {
                try
                {
                    var def = Parametrus.Core.Nodes.ComponentDefinition.FromJson(jc);
                    if (!Parametrus.Core.Nodes.ComponentLibrary.Register(def, onlyIfNewer: true)
                        && Parametrus.Core.Nodes.ComponentLibrary.Find(def.Id) is Parametrus.Core.Nodes.ComponentDefinition known && known.Graph != def.Graph)
                        res.Warnings.Add($"Custom node '{def.Name}' ({def.Id}): the file has revision {def.Revision}, but other content with revision {known.Revision} "
                            + $"is already loaded{(known.SourceFile != null ? " from " + known.SourceFile : "")}. The loaded one is used; wires to ports it does not have are dropped.");
                }
                catch (Exception ex) { res.Warnings.Add("Embedded component could not be loaded: " + ex.Message); }
            }

            // number of outputs used by wires, per node id (for placeholders of missing nodes)
            var outputCount = new Dictionary<string, int>();
            foreach (var jw in (root["wires"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
            {
                var from = (string)jw["from"];
                if (from == null || jw["output"] == null) continue;
                int o = (int)jw["output"] + 1;
                outputCount[from] = Math.Max(o, outputCount.TryGetValue(from, out var c) ? c : 0);
            }

            var map = new Dictionary<string, Node>();
            var remap = new Dictionary<string, int[]>();     // saved input index -> input index, for nodes whose ports changed
            foreach (var jn in (root["nodes"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
            {
                var type = (string)jn["type"];
                Node node;
                if (type != null && LegacyIds.TryGetValue(type, out var renamed)) type = renamed;
                var savedType = type;
                type = Parametrus.Core.Hosting.HostNodes.Resolve(type);     // same node of another host program
                bool missing = false;
                try { node = NodeRegistry.Create(type); if (node is Parametrus.Core.Hosting.MultiHostNode mh) mh.LoadedAs = savedType; }
                catch (Exception ex)
                {
                    // never drop a node: keep it as a placeholder that saves the original again (wires stay connected)
                    var ph = new Parametrus.Core.Nodes.MissingNode();
                    var saved = (JsonObject)jn.DeepClone();
                    saved["type"] = (string)jn["type"];
                    ph.Setup(saved, outputCount.TryGetValue((string)jn["id"] ?? "", out var oc) ? oc : 0);
                    node = ph;
                    missing = true;
                    res.Warnings.Add(ex is KeyNotFoundException
                        ? $"Node '{type}' is not available in this host program: kept as a placeholder (saved unchanged, does nothing here)."
                        : $"Node '{type}' could not be created ({ex.Message}): kept as a placeholder.");
                }
                var id = (string)jn["id"];
                node.Id = newIds ? Guid.NewGuid() : Guid.Parse(id);
                node.X = (double)jn["x"] + offsetX;
                node.Y = (double)jn["y"] + offsetY;
                node.Label = (string)jn["label"];
                if (jn["enabled"] != null) node.Enabled = (bool)jn["enabled"];
                if (jn["preview"] != null) node.Preview = (bool)jn["preview"];
                if (jn["color"] != null) node.Color = (string)jn["color"];
                if (jn["previewColor"] != null) node.PreviewColor = (string)jn["previewColor"];
                if (jn["preset"] != null) node.PresetName = (string)jn["preset"];
                if (jn["collapse"] != null) node.Collapse = Math.Max(0, Math.Min(2, (int)jn["collapse"]));
                if (jn["lacing"] != null && Enum.TryParse<Lacing>(LegacyLacing((string)jn["lacing"]), out var lac)) node.Lacing = lac;

                if (!missing && node is IVariableInputs && jn["inputCount"] != null)
                {
                    int count = (int)jn["inputCount"];
                    while (node.Inputs.Count < count && node.AddVariableInput() != null) { }
                    while (node.Inputs.Count > count && node.RemoveVariableInput(node.Inputs.Count - 1)) { }
                }

                bool stateFirst = !missing && node is IDynamicPorts && jn["state"] is JsonObject;
                if (stateFirst)
                {
                    var dict0 = ((JsonObject)jn["state"]).ToDictionary(kv => kv.Key, kv => (string)kv.Value);
                    try { node.ReadState(dict0); }
                    catch (Exception ex) { res.Warnings.Add($"{node.DisplayName}: state could not be restored ({ex.Message})"); }
                }

                if (!missing && jn["inputs"] is JsonArray ins)
                {
                    var inputMap = MapInputs(ins, node);
                    if (inputMap != null) remap[id] = inputMap;
                    for (int k = 0; k < ins.Count; k++)
                    {
                        var ji = ins[k] as JsonObject;
                        int i = inputMap != null ? inputMap[k] : k;
                        if (ji == null || i < 0 || i >= node.Inputs.Count) continue;
                        var port = node.Inputs[i];
                        if (ji["label"] != null) port.Label = (string)ji["label"];
                        if (ji["modifier"] != null && Enum.TryParse<PortModifier>(((string)ji["modifier"]).Replace("Flatten", "Collapse").Replace("Graft", "Separate").Replace("Simplify", "Compact"), out var mod)) port.Modifier = mod;
                        if (ji["wires"] != null && Enum.TryParse<WireDisplay>((string)ji["wires"], true, out var wd)) port.WireDisplay = wd;
                        if (ji["expression"] != null) port.Expression = (string)ji["expression"];
                        if (ji["data"] is JsonObject data)
                        {
                            try { port.PersistentData = ValueSerializer.ReadTree(data); }
                            catch (Exception ex) { res.Warnings.Add($"{node.DisplayName}.{port.Name}: {ex.Message}"); }
                        }
                        // missing "data" = keep the node's default value
                    }
                }

                if (!missing && jn["outputs"] is JsonArray outs)
                    for (int i = 0; i < outs.Count && i < node.Outputs.Count; i++)
                    {
                        if (!(outs[i] is JsonObject jo)) continue;
                        if (jo["label"] != null) node.Outputs[i].Label = (string)jo["label"];
                        if (jo["modifier"] != null && Enum.TryParse<PortModifier>((string)jo["modifier"], out var om)) node.Outputs[i].Modifier = om;
                        if (jo["expression"] != null) node.Outputs[i].Expression = (string)jo["expression"];
                    }

                if (!missing && !stateFirst && jn["state"] is JsonObject js)
                {
                    var dict = js.ToDictionary(kv => kv.Key, kv => (string)kv.Value);
                    try { node.ReadState(dict); }
                    catch (Exception ex) { res.Warnings.Add($"{node.DisplayName}: state could not be restored ({ex.Message})"); }
                }

                if (newIds) node.OnDuplicated();
                if (res.Graph.Find(node.Id) != null) node.Id = Guid.NewGuid();
                res.Graph.Add(node);
                map[id] = node;
            }

            foreach (var jw in (root["wires"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
            {
                if (!map.TryGetValue((string)jw["from"], out var src) || !map.TryGetValue((string)jw["to"], out var dst)) continue;
                int o = (int)jw["output"], i = (int)jw["input"];
                if (remap.TryGetValue((string)jw["to"], out var im))
                {
                    if (i < im.Length && im[i] < 0)
                    {
                        res.Warnings.Add($"Wire {src.DisplayName}[{o}] -> {dst.DisplayName}[{i}] skipped (input no longer exists).");
                        continue;
                    }
                    if (i < im.Length) i = im[i];
                }
                if (o >= src.Outputs.Count || i >= dst.Inputs.Count)
                {
                    res.Warnings.Add($"Wire {src.DisplayName}[{o}] -> {dst.DisplayName}[{i}] skipped (port missing).");
                    continue;
                }
                if (!res.Graph.Connect(src.Outputs[o], dst.Inputs[i]))
                    res.Warnings.Add($"Wire {src.DisplayName}[{o}] -> {dst.DisplayName}[{i}] skipped (duplicate wire or it would create a cycle).");
            }
            foreach (var jg in (root["groups"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
            {
                var g = new NodeGroup { Name = (string)jg["name"] ?? "Group", Color = (string)jg["color"] ?? "#5B8DEF" };
                if (!newIds && Guid.TryParse((string)jg["id"], out var gid)) g.Id = gid;
                foreach (var m in (jg["members"] as JsonArray ?? new JsonArray()))
                    if (m != null && map.TryGetValue((string)m, out var mn)) g.Members.Add(mn.Id);
                if (g.Members.Count > 0) res.Graph.Groups.Add(g);
            }
            return res;
        }

        /// <summary>
        /// Saved input index -> input index of <paramref name="node"/>, or null when the saved inputs are the node's inputs.
        /// Inputs are matched by name, so a node whose inputs were removed or moved (or the same node of another host with
        /// another order) keeps its values and wires. A saved input whose name the node does not have keeps its index if the
        /// node's input there is not matched by name (renamed input), otherwise it is dropped (-1).
        /// </summary>
        public static int[] MapInputs(JsonArray saved, Node node)
        {
            var names = saved.Select(j => (string)(j as JsonObject)?["name"]).ToList();
            var mine = node.Inputs.Select(p => p.Name).ToList();
            if (names.Count == 0 || names.Any(n => n == null)) return null;
            if (names.SequenceEqual(mine)) return null;
            if (names.Distinct().Count() != names.Count || mine.Distinct().Count() != mine.Count) return null;   // ambiguous: by index
            var map = new int[names.Count];
            var taken = new HashSet<int>();
            for (int k = 0; k < names.Count; k++) { map[k] = mine.IndexOf(names[k]); if (map[k] >= 0) taken.Add(map[k]); }
            for (int k = 0; k < names.Count; k++)
                if (map[k] < 0 && k < mine.Count && !taken.Contains(k) && !names.Contains(mine[k])) { map[k] = k; taken.Add(k); }
            return map;
        }

        public static void Save(NodeGraph graph, string file) => File.WriteAllText(file, Serialize(graph));
        public static LoadResult Load(string file) => Deserialize(File.ReadAllText(file));
    }
}
