// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Parametrus.GhImport
{
    /// <summary>Port names of a node type (from the node registry of the application).</summary>
    public sealed class PortNames
    {
        public string[] Inputs = new string[0], Outputs = new string[0];
        /// <summary>Default value of each input as stored value ({"t":..,"v":..}), null where the input has none.</summary>
        public JsonNode[] Defaults = new JsonNode[0];
    }

    /// <summary>Result of an export: file bytes and report.</summary>
    public sealed class ExportResult
    {
        public byte[] Data;
        public string Report;
        public int Objects, Components, Clusters, Placeholders, Emulated, Wires, DroppedWires, Groups;
        public List<string> Problems = new List<string>();
    }

    /// <summary>
    /// Writes a .prmtrs graph as .gh definition (counterpart of <see cref="Converter"/>).
    /// Nodes with a counterpart become that object, custom components become clusters with an embedded document,
    /// nodes without counterpart become placeholder clusters (same ports, a text panel inside names the node, and
    /// the import turns them back into the original node).
    /// </summary>
    public sealed class Exporter
    {
        /// <summary>Text that starts the panel inside a placeholder cluster; the rest of the line is the node as JSON.</summary>
        public const string PlaceholderMarker = "parametrus-node:";

        private const double SX = 2.2, SY = 1.8;
        private const string ExprParam = "ba80fd98-91a1-4958-b6a7-a94e40e52bdb";

        private readonly Func<string, PortNames> _ports;
        private readonly Dictionary<string, JsonObject> _defs = new Dictionary<string, JsonObject>();
        private readonly Dictionary<string, byte[]> _docCache = new Dictionary<string, byte[]>();
        private readonly HashSet<string> _libs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly ExportResult _res = new ExportResult();
        private readonly Dictionary<string, int> _placeholderTypes = new Dictionary<string, int>();
        private readonly HashSet<string> _defsInProgress = new HashSet<string>();

        /// <param name="ports">Port names per node type (inputs/outputs); used for placeholders. Null: names from the file.</param>
        public Exporter(Func<string, PortNames> ports = null) { _ports = ports; }

        public static ExportResult ExportFile(string json, string fileName, Func<string, PortNames> ports = null) =>
            new Exporter(ports).Export(json, fileName);

        public ExportResult Export(string json, string fileName)
        {
            var root = JsonNode.Parse(json) as JsonObject ?? throw new FormatException("Invalid graph file.");
            if ((string)root["format"] != "parametrus-graph") throw new FormatException("Not a Parametrus graph file.");
            foreach (var d in (root["components"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
                if (d["id"] != null) _defs[(string)d["id"]] = d;

            var top = new Ctx(this, "gh");
            top.Build(root);
            var file = new ArchiveChunk { Name = "Root", Index = -1 };
            file.Set("ArchiveVersion", new[] { 0, 2, 2 });
            var defn = file.Add("Definition");
            FillDocument(defn, top, fileName);
            _res.Data = ArchiveWriter.Write(file);
            _res.Objects = top.Objects.Count;
            _res.Report = Report(fileName);
            return _res;
        }

        // ------------------------------------------------------------ document
        /// <summary>Fixed date for embedded documents, so the same definition always gives the same bytes.</summary>
        private static readonly long FixedDate = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;

        private void FillDocument(ArchiveChunk d, Ctx ctx, string name, long? date = null)
        {
            d.Set("plugin_version", new[] { 1, 0, 8 });
            var h = d.Add("DocumentHeader");
            h.Set("DocumentID", Guid.Parse(Converter.Nid("doc", ctx.Scope, name)), ArchiveType.Guid);
            h.Set("Preview", "Shaded");
            h.Set("PreviewMeshType", 1);
            h.Set("PreviewNormal", "#64960000", ArchiveType.Colour);
            h.Set("PreviewSelected", "#64009600", ArchiveType.Colour);
            var p = d.Add("DefinitionProperties");
            p.Set("Date", date ?? DateTime.Now.Ticks, ArchiveType.Date);
            p.Set("Description", "Exported from Parametrus.");
            p.Set("KeepOpen", false);
            p.Set("Name", name ?? "");
            p.Add("Revisions").Set("RevisionCount", 0);
            // the reader expects a canvas position, an author block and a view list in every document
            var pr = p.Add("Projection");
            pr.Set("Target", new[] { 0, 0 }, ArchiveType.Point);
            pr.Set("Zoom", 1f, ArchiveType.Float);
            p.Add("Views").Set("ViewCount", 0);
            d.Add("RcpLayout").Set("GroupCount", 0);
            d.Add("Author").Set("Company", "").Set("Copyright", "").Set("EMail", "").Set("Name", "").Set("Website", "");
            var libs = ctx.Libs.Select(GhCatalog.Library).Where(l => l != null).ToList();
            var gl = d.Add("GHALibraries");
            gl.Set("Count", libs.Count);
            for (int i = 0; i < libs.Count; i++)
            {
                var l = gl.Add("Library", i);
                l.Set("AssemblyFullName", libs[i].AssemblyFullName);
                l.Set("AssemblyVersion", libs[i].AssemblyVersion);
                l.Set("Author", libs[i].Author);
                l.Set("Id", Guid.Parse(libs[i].Id), ArchiveType.Guid);
                l.Set("Name", libs[i].Name);
                l.Set("Version", libs[i].Version);
            }
            var objs = d.Add("DefinitionObjects");
            objs.Set("ObjectCount", ctx.Objects.Count);
            for (int i = 0; i < ctx.Objects.Count; i++)
            {
                ctx.Objects[i].Index = i;
                TypeDefaults(ctx.Objects[i]);
                Dedupe(ctx.Objects[i]);
                objs.Chunks.Add(ctx.Objects[i]);
            }
        }

        /// <summary>Settings some object types always carry (missing ones make the reader fail); only added where not set.</summary>
        private static void TypeDefaults(ArchiveChunk obj)
        {
            var name = obj.Items.FirstOrDefault(i => i.Name == "Name")?.Value as string;
            var c = obj.Chunks.FirstOrDefault(k => k.Name == "Container");
            var a = c?.Chunks.FirstOrDefault(k => k.Name == "Attributes");
            if (c == null || a == null) return;
            void Def(ArchiveChunk k, string n, object v, int? t = null) { if (!k.Items.Any(i => i.Name == n)) k.Set(n, v, t); }
            switch (name)
            {
                case "Panel":
                    Def(a, "MarginLeft", 0); Def(a, "MarginRight", 0); Def(a, "MarginTop", 0);
                    break;
                case "Colour Picker":
                    Def(c, "PickedColour", "#FFBE00BD", ArchiveType.Colour);
                    Def(a, "ColourSpace", 1);
                    break;
            }
        }

        /// <summary>Tekla position quick switch ("Left, Mid") from the plane / depth values the node holds.</summary>
        private static void PositionSwitch(ArchiveChunk c, JsonObject n)
        {
            string Val(int i) => (Data(n, i)?.Select(kv => kv.Value as JsonArray).FirstOrDefault(x => x != null && x.Count > 0)?[0] is JsonObject o) ? Str(o["v"]) : null;
            string Key(Dictionary<string, string> table, string v) => table.FirstOrDefault(kv => kv.Value == v).Key;
            var plane = Key(Converter.SwitchPlane, Val(0));
            var depth = Key(Converter.SwitchDepth, Val(4));
            if (plane != null && depth != null) c.Set("Position", plane + ", " + depth);
        }

        /// <summary>Removes repeated items (same name and index): the value written last wins.</summary>
        private static void Dedupe(ArchiveChunk c)
        {
            var seen = new HashSet<(string, int)>();
            for (int i = c.Items.Count - 1; i >= 0; i--)
                if (!seen.Add((c.Items[i].Name, c.Items[i].Index))) c.Items.RemoveAt(i);
            foreach (var k in c.Chunks) Dedupe(k);
        }

        private static void PortExtras(ArchiveChunk p, GhPort port)
        {
            foreach (var (name, type, value) in port.Extras)
                if (!p.Items.Any(i => i.Name == name && i.Index < 0)) p.Set(name, value, type);
        }

        private string Report(string fileName)
        {
            var l = new List<string>
            {
                $"# Export report: {fileName}", "",
                $"- objects written: {_res.Objects} (top level), components: {_res.Components}, cluster instances: {_res.Clusters}, groups: {_res.Groups}, built from several objects: {_res.Emulated}",
                $"- wires: {_res.Wires}, dropped: {_res.DroppedWires}", "",
                "## Placeholders (no counterpart in .gh, kept as cluster with the same ports)",
            };
            l.AddRange(_placeholderTypes.OrderByDescending(kv => kv.Value).Select(kv => $"- {kv.Key}: {kv.Value}"));
            l.Add("");
            l.Add($"## Problems ({_res.Problems.Count})");
            l.AddRange(_res.Problems.Take(300).Select(x => "- " + x));
            return string.Join("\n", l) + "\n";
        }

        // ------------------------------------------------------------ mapping
        /// <summary>One way to write a node type: object type and port maps (gh index -> node index).</summary>
        private sealed class Cand
        {
            public GhType Type;
            public int?[] Ins, Outs;
        }

        private static Dictionary<string, List<Cand>> _cands;

        private static GhType Component(string name) => GhCatalog.Find(name, GhStyle.Params) ?? GhCatalog.Find(name, GhStyle.ParameterData);

        private static Dictionary<string, List<Cand>> Candidates()
        {
            if (_cands != null) return _cands;
            var d = new Dictionary<string, List<Cand>>();
            foreach (var kv in Converter.Spec)
            {
                var t = Component(kv.Key);
                if (t == null) continue;
                if (!d.TryGetValue(kv.Value.type, out var l)) d[kv.Value.type] = l = new List<Cand>();
                l.Add(new Cand { Type = t, Ins = kv.Value.ins, Outs = kv.Value.outs });
            }
            return _cands = d;
        }

        private static readonly Dictionary<string, string> ParamTypes = new Dictionary<string, string>
        {
            ["core.param.number"] = "Number", ["core.param.integer"] = "Integer", ["core.param.text"] = "Text",
            ["core.param.boolean"] = "Boolean", ["core.param.point"] = "Point", ["core.param.vector"] = "Vector",
            ["core.param.data"] = "Data",
        };

        // ------------------------------------------------------------ graph context
        /// <summary>Exported node: the archive params behind its inputs and the instance ids behind its outputs.</summary>
        private sealed class NodeOut
        {
            public Guid Object;
            public readonly Dictionary<int, ArchiveChunk> Ins = new Dictionary<int, ArchiveChunk>();
            public readonly Dictionary<int, Guid> Outs = new Dictionary<int, Guid>();
        }

        private sealed class Ctx
        {
            private readonly Exporter _ex;
            public readonly string Scope;
            public readonly List<ArchiveChunk> Objects = new List<ArchiveChunk>();
            public readonly Dictionary<string, NodeOut> Nodes = new Dictionary<string, NodeOut>();
            public readonly HashSet<string> Libs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            private readonly List<ArchiveChunk> _inputs = new List<ArchiveChunk>();
            private readonly Dictionary<ArchiveChunk, List<Guid>> _sources = new Dictionary<ArchiveChunk, List<Guid>>();
            private Dictionary<string, HashSet<int>> _wiredIn, _wiredOut;
            private List<JsonObject> _wires;
            private readonly List<(string label, Guid guid)> _senders = new List<(string, Guid)>();
            private readonly List<(string key, ArchiveChunk param)> _receivers = new List<(string, ArchiveChunk)>();

            public Ctx(Exporter ex, string scope) { _ex = ex; Scope = scope; }

            public Guid Id(params object[] parts) => Guid.Parse(Converter.Nid(new object[] { Scope }.Concat(parts).ToArray()));

            /// <summary>Output flags (flatten, graft, simplify, reverse) per (node id, output).</summary>
            public readonly Dictionary<(string, int), List<(string name, object value)>> OutFlags = new Dictionary<(string, int), List<(string, object)>>();
            /// <summary>Round nodes of the same input written as one object (key: input sources).</summary>
            public readonly Dictionary<string, (NodeOut no, int?[] outs)> Rounds = new Dictionary<string, (NodeOut, int?[])>();

            public void Build(JsonObject graph)
            {
                var nodes = (graph["nodes"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().ToList();
                _wires = (graph["wires"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().ToList();
                foreach (var n in nodes) if (n["id"] != null) _json[(string)n["id"]] = n;
                var folded = FoldOutputModifiers(nodes, _wires);
                _wiredIn = new Dictionary<string, HashSet<int>>();
                _wiredOut = new Dictionary<string, HashSet<int>>();
                foreach (var w in _wires)
                {
                    Add(_wiredOut, (string)w["from"], (int)w["output"]);
                    Add(_wiredIn, (string)w["to"], (int)w["input"]);
                }
                foreach (var kv in folded) OutFlags[kv.Key] = kv.Value.Select(x => (x.Item1, x.Item2)).ToList();
                FindChains(nodes, _wires);
                FindRotations(nodes, _wires);
                foreach (var n in nodes) _ex.ExportNode(this, n);
                foreach (var w in _wires)
                {
                    string a = (string)w["from"], b = (string)w["to"];
                    int o = (int)w["output"], i = (int)w["input"];
                    if (Nodes.TryGetValue(a, out var na) && Nodes.TryGetValue(b, out var nb) && na.Outs.TryGetValue(o, out var src) && nb.Ins.TryGetValue(i, out var dst))
                    {
                        Source(dst, src);
                        _ex._res.Wires++;
                    }
                    else
                    {
                        _ex._res.DroppedWires++;
                        _ex._res.Problems.Add($"{Scope}: wire {Short(a)}[{o}] -> {Short(b)}[{i}] has no counterpart (dropped)");
                    }
                }
                // receivers listen to all senders with their key
                foreach (var (key, p) in _receivers)
                    foreach (var (k, g) in _senders)
                        if (k == key) Source(p, g);
                Groups(graph);
                Finish();
            }

            private static readonly Dictionary<string, (string label, string flag, object value, int rank)> Foldable = new Dictionary<string, (string, string, object, int)>
            {
                ["std.tree.collapse"] = ("Flatten", "Mapping", 1, 0), ["std.tree.separate"] = ("Graft", "Mapping", 2, 0),
                ["std.tree.stripprefix"] = ("Simplify", "SimplifyData", true, 1), ["std.list.reverseorder"] = ("Reverse", "ReverseData", true, 2),
            };

            private static readonly HashSet<string> NoFlagSources = new HashSet<string>
                { "core.input.textbox", "core.remote.sender", "core.component.input", "core.component.output", "std.math.round", "core.import.placeholder", "std.tree.mappaths" };

            /// <summary>
            /// Modifier nodes right behind an output (as the import writes the output flags of the file format) become
            /// flags of that output again; reverse has no other counterpart.
            /// </summary>
            private static Dictionary<(string, int), List<(string, object, int)>> FoldOutputModifiers(List<JsonObject> nodes, List<JsonObject> wires)
            {
                var byId = nodes.Where(n => n["id"] != null).GroupBy(n => (string)n["id"]).ToDictionary(g => g.Key, g => g.First());
                bool changed = true;
                var flags = new Dictionary<(string, int), List<(string, object, int)>>();
                while (changed)
                {
                    changed = false;
                    foreach (var n in nodes.ToList())
                    {
                        var type = (string)n["type"] ?? "";
                        if (!Foldable.TryGetValue(type, out var f)) continue;
                        if (type != "std.list.reverseorder" && (string)n["label"] != f.label) continue;
                        var id = (string)n["id"];
                        var inc = wires.Where(w => (string)w["to"] == id).ToList();
                        if (inc.Count != 1 || (int)inc[0]["input"] != 0) continue;
                        if (wires.Any(w => (string)w["from"] == id && (int)w["output"] != 0)) continue;
                        if (Enumerable.Range(1, Math.Max(0, InputCount(n) - 1)).Any(i => HasData(n, i) && SingleValue(n, i) != "0" && SingleValue(n, i) != "False")) continue;
                        string src = (string)inc[0]["from"];
                        int so = (int)inc[0]["output"];
                        if (!byId.TryGetValue(src, out var sn)) continue;
                        // the import puts these nodes 230 + 160 k to the right of their source: other nodes of that name stay objects of their own
                        if (type != "std.list.reverseorder")
                        {
                            double dx = ((double?)n["x"] ?? 0) - ((double?)sn["x"] ?? 0), dy = ((double?)n["y"] ?? 0) - ((double?)sn["y"] ?? 0);
                            if (Math.Abs(dy) > 0.11 || !Enumerable.Range(0, 4).Any(k => Math.Abs(dx - (230 + 160 * k)) <= 0.11)) continue;
                        }
                        var st = (string)sn["type"] ?? "";
                        if (st.StartsWith("core.param.", StringComparison.Ordinal) || NoFlagSources.Contains(st)) continue;
                        if (wires.Count(w => (string)w["from"] == src && (int)w["output"] == so) != 1) continue;
                        if (!flags.TryGetValue((src, so), out var fl)) flags[(src, so)] = fl = new List<(string, object, int)>();
                        if (fl.Any(x => x.Item3 >= f.rank)) continue;
                        fl.Add((f.flag, f.value, f.rank));
                        wires.Remove(inc[0]);
                        foreach (var w in wires.Where(w => (string)w["from"] == id)) { w["from"] = src; w["output"] = so; }
                        nodes.Remove(n);
                        changed = true;
                    }
                }
                return flags;
            }

            private readonly Dictionary<string, JsonObject> _json = new Dictionary<string, JsonObject>();

            /// <summary>Output flags: modifier of the node output plus folded modifier nodes.</summary>
            public List<(string name, object value)> FlagsOf(string id, int output)
            {
                var l = new List<(string, object)>();
                if (id != null && _json.TryGetValue(id, out var n) && (n["outputs"] as JsonArray)?.ElementAtOrDefault(output) is JsonObject jo && jo["modifier"] != null)
                {
                    var mods = ((string)jo["modifier"]).Split(',').Select(x => x.Trim()).ToList();
                    if (mods.Contains("Collapse")) l.Add(("Mapping", 1));
                    else if (mods.Contains("Separate")) l.Add(("Mapping", 2));
                    if (mods.Contains("Compact")) l.Add(("SimplifyData", true));
                    if (mods.Contains("Reverse")) l.Add(("ReverseData", true));
                }
                if (id != null && _json.TryGetValue(id, out var nx) && (nx["outputs"] as JsonArray)?.ElementAtOrDefault(output) is JsonObject je
                    && !string.IsNullOrEmpty((string)je["expression"]))
                    l.Add(("InternalExpression", (string)je["expression"]));
                if (OutFlags.TryGetValue((id, output), out var f))
                    foreach (var x in f) if (!l.Any(y => y.Item1 == x.name)) l.Add(x);
                return l.Count > 0 ? l : null;
            }

            private static readonly Dictionary<string, string> ChainSym = new Dictionary<string, string>
                { ["std.math.add"] = "+", ["std.math.subtract"] = "-", ["std.math.multiply"] = "×", ["std.math.divide"] = "÷" };

            /// <summary>Chain end -> the nodes before it, first first ((A op B) op C as the import writes operators with more inputs).</summary>
            public readonly Dictionary<string, List<JsonObject>> Chains = new Dictionary<string, List<JsonObject>>();
            public readonly HashSet<string> Absorbed = new HashSet<string>();

            private void FindChains(List<JsonObject> nodes, List<JsonObject> wires)
            {
                var byId = nodes.Where(n => n["id"] != null).GroupBy(n => (string)n["id"]).ToDictionary(g => g.Key, g => g.First());
                foreach (var y in nodes)
                {
                    var type = (string)y["type"] ?? "";
                    if (!ChainSym.TryGetValue(type, out var sym) || (string)y["label"] == sym) continue;
                    if (Component(OpName(type))?.Style != GhStyle.ParameterData) continue;   // only objects with variable inputs take more than two
                    var chain = new List<JsonObject>();
                    var cur = y;
                    while (true)
                    {
                        var cid = (string)cur["id"];
                        var inc = wires.Where(w => (string)w["to"] == cid && (int)w["input"] == 0).ToList();
                        if (inc.Count != 1 || (int)inc[0]["output"] != 0 || !byId.TryGetValue((string)inc[0]["from"], out var x)) break;
                        if ((string)x["type"] != type || (string)x["label"] != sym || Absorbed.Contains((string)x["id"])) break;
                        if (wires.Count(w => (string)w["from"] == (string)x["id"]) != 1) break;
                        chain.Insert(0, x);
                        cur = x;
                    }
                    if (chain.Count == 0) continue;
                    Chains[(string)y["id"]] = chain;
                    foreach (var x in chain) Absorbed.Add((string)x["id"]);
                    // the wires inside the chain disappear in the merged object
                    var inner = new HashSet<string>(chain.Select(x => (string)x["id"]));
                    wires.RemoveAll(w => inner.Contains((string)w["from"]));
                }
            }

            /// <summary>Rotate node -> its degree conversion (the import writes a rotation in radians as conversion + rotate).</summary>
            public readonly Dictionary<string, JsonObject> RotateDeg = new Dictionary<string, JsonObject>();

            private void FindRotations(List<JsonObject> nodes, List<JsonObject> wires)
            {
                if (Component("Rotate")?.Inputs.Length != 3) return;
                var byId = nodes.Where(n => n["id"] != null).GroupBy(n => (string)n["id"]).ToDictionary(g => g.Key, g => g.First());
                foreach (var r in nodes.Where(n => (string)n["type"] == "std.geo.rotate"))
                {
                    var rid = (string)r["id"];
                    var inc = wires.Where(w => (string)w["to"] == rid && (int)w["input"] == 1).ToList();
                    if (inc.Count != 1 || !byId.TryGetValue((string)inc[0]["from"], out var d) || (string)d["type"] != "std.math.todegrees") continue;
                    var did = (string)d["id"];
                    if (wires.Count(w => (string)w["from"] == did) != 1 || Absorbed.Contains(did)) continue;
                    RotateDeg[rid] = d;
                    Absorbed.Add(did);
                    wires.Remove(inc[0]);
                }
            }

            /// <summary>Text key of everything that feeds input <paramref name="i"/> (wires and stored value).</summary>
            public string InKey(JsonObject n, int i)
            {
                var id = (string)n["id"];
                var ws = _wires.Where(w => (string)w["to"] == id && (int)w["input"] == i).Select(w => (string)w["from"] + ":" + (int)w["output"]).OrderBy(x => x, StringComparer.Ordinal);
                var ji = InputJson(n, i);
                return string.Join(",", ws) + "|" + (ji?["data"]?.ToJsonString() ?? "") + "|" + ((string)ji?["modifier"] ?? "") + "|" + (n["enabled"]?.ToJsonString() ?? "");
            }

            private static string Short(string id) => id != null && id.Length > 8 ? id.Substring(0, 8) : id;
            private static void Add(Dictionary<string, HashSet<int>> d, string k, int v)
            {
                if (k == null) return;
                if (!d.TryGetValue(k, out var s)) d[k] = s = new HashSet<int>();
                s.Add(v);
            }

            public HashSet<int> WiredIn(string id) => id != null && _wiredIn != null && _wiredIn.TryGetValue(id, out var s) ? s : new HashSet<int>();
            public HashSet<int> WiredOut(string id) => id != null && _wiredOut != null && _wiredOut.TryGetValue(id, out var s) ? s : new HashSet<int>();
            public int MaxOut(string id) => WiredOut(id).DefaultIfEmpty(-1).Max();

            public void Sender(string key, Guid g) => _senders.Add((key, g));
            public void Receiver(string key, ArchiveChunk p) => _receivers.Add((key, p));

            public void Source(ArchiveChunk param, Guid src)
            {
                if (!_sources.TryGetValue(param, out var l)) _sources[param] = l = new List<Guid>();
                if (!l.Contains(src)) l.Add(src);
            }

            /// <summary>Registers an archive param that receives wires (its SourceCount is written at the end).</summary>
            public ArchiveChunk Input(ArchiveChunk p) { _inputs.Add(p); return p; }

            private void Finish()
            {
                foreach (var p in _inputs)
                {
                    var l = _sources.TryGetValue(p, out var s) ? s : new List<Guid>();
                    for (int k = 0; k < l.Count; k++) p.Set("Source", l[k], ArchiveType.Guid, k);
                    p.Set("SourceCount", l.Count);
                }
            }

            private void Groups(JsonObject graph)
            {
                foreach (var g in (graph["groups"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
                {
                    var ids = (g["members"] as JsonArray ?? new JsonArray()).Select(m => (string)m).Where(m => m != null && Nodes.ContainsKey(m)).Select(m => Nodes[m].Object).Distinct().ToList();
                    if (ids.Count == 0) continue;
                    var o = NewObject(GhCatalog.GroupGuid, null, "Group", out var c);
                    c.Set("Border", 1);
                    var col = ((string)g["color"] ?? "#5B8DEF").TrimStart('#');
                    c.Set("Colour", "#96" + (col.Length >= 6 ? col.Substring(col.Length - 6) : "5B8DEF"), ArchiveType.Colour);
                    c.Set("Description", "A group of objects");
                    for (int k = 0; k < ids.Count; k++) c.Set("ID", ids[k], ArchiveType.Guid, k);
                    c.Set("ID_Count", ids.Count);
                    c.Set("InstanceGuid", Id("group", (string)g["id"]), ArchiveType.Guid);
                    c.Set("Name", "Group");
                    c.Set("NickName", (string)g["name"] ?? "Group");
                    c.Add("Attributes");
                    _ex._res.Groups++;
                }
            }

            /// <summary>New "Object" chunk with its "Container".</summary>
            public ArchiveChunk NewObject(string typeGuid, string lib, string name, out ArchiveChunk container)
            {
                var o = new ArchiveChunk { Name = "Object", Index = Objects.Count };
                o.Set("GUID", Guid.Parse(typeGuid), ArchiveType.Guid);
                if (!string.IsNullOrEmpty(lib))
                {
                    o.Set("Lib", Guid.Parse(lib), ArchiveType.Guid);
                    Libs.Add(lib);
                }
                o.Set("Name", PlainName(name));
                container = o.Add("Container");
                Objects.Add(o);
                return o;
            }
        }

        // ------------------------------------------------------------ node helpers
        private static string Str(JsonNode n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : n?.ToJsonString();
        private static string Label(JsonObject n) => (string)n["label"];
        private static JsonObject InputJson(JsonObject n, int i) => (n["inputs"] as JsonArray)?.ElementAtOrDefault(i) as JsonObject;
        private static int InputCount(JsonObject n) => n["inputCount"] != null ? (int)n["inputCount"] : (n["inputs"] as JsonArray)?.Count ?? 0;
        private static string State(JsonObject n, string key) => n["state"] is JsonObject s && s[key] != null ? Str(s[key]) : null;

        private static JsonObject Data(JsonObject n, int i) => InputJson(n, i)?["data"] as JsonObject;
        private static bool HasData(JsonObject n, int i) => Data(n, i) is JsonObject d && d.Any(kv => kv.Value is JsonArray a && a.Count > 0);

        /// <summary>The single text/number value stored on an input (null: none or more than one).</summary>
        private static string SingleValue(JsonObject n, int i)
        {
            var d = Data(n, i);
            if (d == null || d.Count != 1 || !(d.First().Value is JsonArray a) || a.Count != 1) return null;
            return a[0] is JsonObject v ? Str(v["v"]) : Str(a[0]);
        }

        private (double x, double y) Pivot(JsonObject n) => (((double?)n["x"] ?? 0) / SX, ((double?)n["y"] ?? 0) / SY);

        private static void Attributes(ArchiveChunk c, double x, double y, double w, double h, bool centred)
        {
            var a = c.Add("Attributes");
            var bx = centred ? x - w / 2 : x;
            var by = centred ? y - h / 2 : y;
            a.Set("Bounds", new[] { (float)bx, (float)by, (float)w, (float)h });
            a.Set("Pivot", new[] { (float)x, (float)y });
        }

        /// <summary>Common container items; disabled = locked, preview off = hidden.</summary>
        /// <summary>Catalog name without the id the catalog appends when two object types share a name ("Rotate [b7798b74]").</summary>
        internal static string PlainName(string name) =>
            name != null && name.Length > 11 && name.EndsWith("]") && name[name.Length - 10] == '[' && name[name.Length - 11] == ' ' ? name.Substring(0, name.Length - 11) : name;

        private static void Head(ArchiveChunk c, Guid id, string name, string nick, JsonObject n, string description = null)
        {
            name = PlainName(name);
            nick = PlainName(nick);
            c.Set("Description", description ?? name);
            if (n != null && n["preview"] != null && !(bool)n["preview"]) c.Set("Hidden", true);
            c.Set("InstanceGuid", id, ArchiveType.Guid);
            if (n != null && n["enabled"] != null && !(bool)n["enabled"]) c.Set("Locked", true);
            c.Set("Name", name);
            c.Set("NickName", nick ?? name);
        }

        /// <summary>Wire display, input modifiers and stored values of a node input, written on the archive param.</summary>
        private void InputSettings(Ctx ctx, ArchiveChunk p, JsonObject n, int i)
        {
            var ji = InputJson(n, i);
            if (!(ji?["data"] is JsonObject) && !ctx.WiredIn((string)n["id"]).Contains(i) && DefaultOf(n, i) is JsonNode dv)
            {
                // the default of the node is not stored in the graph, the object needs it as value
                PersistentData(p, new JsonObject { ["{0}"] = new JsonArray(dv.DeepClone()) }, $"{(string)n["type"]} input {i}");
            }
            if (ji == null) return;
            var mods = ((string)ji["modifier"] ?? "").Split(',').Select(s => s.Trim()).ToList();
            if (mods.Contains("Collapse") || mods.Contains("Flatten")) p.Set("Mapping", 1);
            else if (mods.Contains("Separate") || mods.Contains("Graft")) p.Set("Mapping", 2);
            if (mods.Contains("Compact") || mods.Contains("Simplify")) p.Set("SimplifyData", true);
            if (mods.Contains("Reverse")) p.Set("ReverseData", true);
            if (!string.IsNullOrEmpty((string)ji["expression"])) p.Set("InternalExpression", (string)ji["expression"]);
            var wd = (string)ji["wires"];
            if (wd == "faint") p.Set("WireDisplay", 1);
            else if (wd == "hidden") p.Set("WireDisplay", 2);
            if (ji["data"] is JsonObject data) PersistentData(p, data, $"{(string)n["type"]} input {i}");
        }

        private JsonNode DefaultOf(JsonObject n, int i)
        {
            var type = (string)n["type"];
            if (type == null || type.StartsWith("custom.", StringComparison.Ordinal)) return null;
            if (!_defaults.TryGetValue(type, out var d)) _defaults[type] = d = _ports?.Invoke(type)?.Defaults ?? new JsonNode[0];
            return i < d.Length ? d[i] : null;
        }

        private readonly Dictionary<string, JsonNode[]> _defaults = new Dictionary<string, JsonNode[]>();

        private void PersistentData(ArchiveChunk p, JsonObject data, string where)
        {
            var branches = new List<(string path, List<ArchiveChunk> items)>();
            foreach (var kv in data)
            {
                var items = new List<ArchiveChunk>();
                foreach (var v in kv.Value as JsonArray ?? new JsonArray())
                {
                    var it = Item(v);
                    if (it != null) items.Add(it);
                    else if (v != null) _res.Problems.Add($"{where}: value {v.ToJsonString()} cannot be stored (left out)");
                }
                if (items.Count > 0) branches.Add((kv.Key, items));
            }
            if (branches.Count == 0) return;
            var pd = p.Add("PersistentData");
            pd.Set("Count", branches.Count);
            for (int b = 0; b < branches.Count; b++)
            {
                var br = pd.Add("Branch", b);
                br.Set("Count", branches[b].items.Count);
                br.Set("Path", branches[b].path);
                for (int k = 0; k < branches[b].items.Count; k++)
                {
                    branches[b].items[k].Index = k;
                    br.Chunks.Add(branches[b].items[k]);
                }
            }
        }

        private static double[] Nums(string s) => s.Split(';').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();

        /// <summary>A stored value as archive item (number, integer, text, boolean, point, vector, interval).</summary>
        private static ArchiveChunk Item(JsonNode v)
        {
            if (!(v is JsonObject o)) return null;
            var t = (string)o["t"];
            var s = Str(o["v"]) ?? "";
            var c = new ArchiveChunk { Name = "Item", Index = 0 };
            const string K = "Grasshopper.Kernel.Types.";   // type names as stored in the file format
            try
            {
                switch (t)
                {
                    case "num": c.Set("TypeName", K + "GH_Number").Set("number", double.Parse(s, CultureInfo.InvariantCulture)); return c;
                    case "int":
                        {
                            var l = long.Parse(s, CultureInfo.InvariantCulture);
                            if (l < int.MinValue || l > int.MaxValue) c.Set("TypeName", K + "GH_Number").Set("number", (double)l);
                            else c.Set("TypeName", K + "GH_Integer").Set("number", (int)l);
                            return c;
                        }
                    case "str": c.Set("TypeName", K + "GH_String").Set("null_string", false).Set("string", s); return c;
                    case "bool": c.Set("TypeName", K + "GH_Boolean").Set("boolean", s == "1" || s == "True" || s == "true"); return c;
                    case "pt": { var d = Nums(s); c.Set("TypeName", K + "GH_Point").Set("Coordinate", new[] { d[0], d[1], d[2] }); return c; }
                    case "vec": { var d = Nums(s); c.Set("TypeName", K + "GH_Vector").Set("vector", new[] { d[0], d[1], d[2] }); return c; }
                    case "iv": { var d = Nums(s); c.Set("TypeName", K + "GH_Interval").Set("Interval", new[] { d[0], d[1] }, ArchiveType.Interval); return c; }
                }
            }
            catch (FormatException) { }
            catch (IndexOutOfRangeException) { }
            return null;
        }

        private ArchiveChunk InParam(Ctx ctx, ArchiveChunk parent, string chunk, int k, Guid id, GhPort port, JsonObject n, int nodeInput, double x, double y)
        {
            var p = parent.Add(chunk, k);
            p.Set("Description", port.Name);
            p.Set("InstanceGuid", id, ArchiveType.Guid);
            p.Set("Name", port.Name);
            p.Set("NickName", string.IsNullOrEmpty(port.Nick) ? port.Name : port.Nick);
            p.Set("Optional", true);
            if (nodeInput >= 0 && n != null) InputSettings(ctx, p, n, nodeInput);
            PortExtras(p, port);
            Attributes(p, x, y, 40, 20, true);
            return ctx.Input(p);
        }

        private static void OutParam(ArchiveChunk parent, string chunk, int k, Guid id, GhPort port, double x, double y, List<(string name, object value)> flags = null)
        {
            var p = parent.Add(chunk, k);
            if (flags != null) foreach (var (fn, fv) in flags) p.Set(fn, fv);
            p.Set("Description", port.Name);
            p.Set("InstanceGuid", id, ArchiveType.Guid);
            p.Set("Name", port.Name);
            p.Set("NickName", string.IsNullOrEmpty(port.Nick) ? port.Name : port.Nick);
            p.Set("Optional", false);
            p.Set("SourceCount", 0);
            PortExtras(p, port);
            Attributes(p, x, y, 40, 20, true);
        }

        /// <summary>
        /// Writes a component object. <paramref name="ins"/>[k] / <paramref name="outs"/>[k] = node port behind object port k (null: none).
        /// </summary>
        private NodeOut WriteComponent(Ctx ctx, JsonObject n, GhType t, GhPort[] inPorts, GhPort[] outPorts, int?[] ins, int?[] outs,
                                       Action<ArchiveChunk> extra = null, params int[] consumed)
        {
            var id = (string)n["id"];
            var no = new NodeOut { Object = ctx.Id(id) };
            ctx.NewObject(t.Guid, t.Lib, t.Name, out var c);
            Head(c, no.Object, t.Name, Label(n) ?? t.Name, n);
            foreach (var (name, type, value) in t.Extras) c.Set(name, value, type);
            extra?.Invoke(c);
            var (px, py) = Pivot(n);
            double h = Math.Max(1, Math.Max(inPorts.Length, outPorts.Length)) * 20 + 4;
            Attributes(c, px, py, 120, h, true);
            ArchiveChunk holder = c;
            string inName = "param_input", outName = "param_output";
            if (t.Style == GhStyle.ParameterData)
            {
                holder = c.Add("ParameterData");
                holder.Set("InputCount", inPorts.Length);
                for (int k = 0; k < inPorts.Length; k++) holder.Set("InputId", Guid.Parse(string.IsNullOrEmpty(inPorts[k].TypeId) ? GhCatalog.DataParamGuid : inPorts[k].TypeId), ArchiveType.Guid, k);
                holder.Set("OutputCount", outPorts.Length);
                for (int k = 0; k < outPorts.Length; k++) holder.Set("OutputId", Guid.Parse(string.IsNullOrEmpty(outPorts[k].TypeId) ? GhCatalog.DataParamGuid : outPorts[k].TypeId), ArchiveType.Guid, k);
                inName = "InputParam"; outName = "OutputParam";
            }
            double top = py - h / 2 + 12;
            for (int k = 0; k < inPorts.Length; k++)
            {
                int ni = k < ins.Length && ins[k] != null ? ins[k].Value : -1;
                var p = InParam(ctx, holder, inName, k, ctx.Id(id, "in", k), inPorts[k], n, ni, px - 40, top + 20 * k);
                if (ni >= 0 && !no.Ins.ContainsKey(ni)) no.Ins[ni] = p;
            }
            for (int k = 0; k < outPorts.Length; k++)
            {
                var g = ctx.Id(id, "out", k);
                OutParam(holder, outName, k, g, outPorts[k], px + 40, top + 20 * k, k < outs.Length && outs[k] != null ? ctx.FlagsOf(id, outs[k].Value) : null);
                if (k < outs.Length && outs[k] != null && !no.Outs.ContainsKey(outs[k].Value)) no.Outs[outs[k].Value] = g;
            }
            // node inputs with a value but no counterpart
            foreach (int i in Enumerable.Range(0, InputCount(n)).Where(i => !no.Ins.ContainsKey(i) && !consumed.Contains(i) && HasData(n, i)))
                if (!IsDefaultOnly(n)) _res.Problems.Add($"{Label(n) ?? (string)n["type"]}: value of input {i} has no counterpart in {t.Name} (left out)");
            ctx.Nodes[id] = no;
            _res.Components++;
            return no;
        }

        // values written by the editor for every input (defaults) are not worth a warning
        private static bool IsDefaultOnly(JsonObject n) => (n["inputs"] as JsonArray)?.OfType<JsonObject>().Any(j => j["name"] != null) ?? false;

        /// <summary>Floating parameter object (number, text, panel, ...): one input (the object) and one output (the object).</summary>
        private NodeOut WriteFloating(Ctx ctx, JsonObject n, GhType t, string nick, Action<ArchiveChunk> extra = null, bool input = true, double w = 100, double h = 20)
        {
            var id = (string)n["id"];
            var no = new NodeOut { Object = ctx.Id(id) };
            ctx.NewObject(t.Guid, t.Lib, t.Name, out var c);
            Head(c, no.Object, t.Name, nick, n);
            c.Set("Optional", false);
            foreach (var (name, type, value) in t.Extras) c.Set(name, value, type);
            extra?.Invoke(c);
            if (input)
            {
                InputSettings(ctx, c, n, 0);
                no.Ins[0] = ctx.Input(c);
            }
            else
            {
                c.Set("SourceCount", 0);
                var fl = ctx.FlagsOf(id, 0);
                if (fl != null) foreach (var (fn, fv) in fl) c.Set(fn, fv);
            }
            var (px, py) = Pivot(n);
            Attributes(c, px, py, w, h, false);
            no.Outs[0] = no.Object;
            ctx.Nodes[id] = no;
            return no;
        }

        private static GhPort[] Extend(GhPort[] known, int count, Func<int, GhPort> make = null)
        {
            var r = new GhPort[count];
            for (int k = 0; k < count; k++)
            {
                if (k < known.Length) { r[k] = known[k]; continue; }
                if (make != null) { r[k] = make(k); continue; }
                var last = known.Length > 0 ? known[known.Length - 1] : new GhPort("Data 0", "D0", GhCatalog.DataParamGuid);
                int d = k - (known.Length - 1);
                r[k] = new GhPort(Bump(last.Name, d), Bump(last.Nick, d), last.TypeId, last.Extras);
            }
            return r;
        }

        /// <summary>"Stream 1" + 2 = "Stream 3", "Fragment B" + 1 = "Fragment C".</summary>
        private static string Bump(string s, int d)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var m = System.Text.RegularExpressions.Regex.Match(s, "(\\d+)(?!.*\\d)");
            if (m.Success) return s.Substring(0, m.Index) + (int.Parse(m.Value, CultureInfo.InvariantCulture) + d).ToString(CultureInfo.InvariantCulture) + s.Substring(m.Index + m.Length);
            var c = s[s.Length - 1];
            if (c >= 'A' && c <= 'Z' && c + d <= 'Z') return s.Substring(0, s.Length - 1) + (char)(c + d);
            return s + " " + d.ToString(CultureInfo.InvariantCulture);
        }

        private static string OpName(string type) =>
            type == "std.math.add" ? "Addition" : type == "std.math.subtract" ? "Subtraction" : type == "std.math.multiply" ? "Multiplication" : "Division";

        private static int?[] Seq(int n) => Enumerable.Range(0, n).Select(x => (int?)x).ToArray();

        // ------------------------------------------------------------ nodes
        private void ExportNode(Ctx ctx, JsonObject n)
        {
            var type = (string)n["type"] ?? "";
            var id = (string)n["id"];
            if (id == null) return;
            var label = Label(n);

            if (ctx.Absorbed.Contains(id)) return;   // written with the end of its chain
            if (ctx.RotateDeg.TryGetValue(id, out var deg) && Component("Rotate") is GhType rot)
            {
                // object inputs: vector, axis, angle (radians, fed by the input of the conversion)
                var no = WriteComponent(ctx, n, rot, rot.Inputs, rot.Outputs, new int?[] { 0, 2, -1 }, Seq(1), null, 1);
                var prm = ctx.Objects[ctx.Objects.Count - 1].Chunks[0].Chunks.Where(c => c.Name == "param_input").ToList();
                InputSettings(ctx, prm[2], deg, 0);
                ctx.Nodes[(string)deg["id"]] = new NodeOut { Object = no.Object, Ins = { [0] = prm[2] } };
                return;
            }
            if (type == "std.text.info" && !ctx.WiredIn(id).Contains(1) && SingleValue(n, 1) is string needle && !needle.Contains("\"") && !needle.Contains("\\")
                && ctx.WiredOut(id).All(o => o == 1) && Component("Expression") is GhType ext)
            {
                WriteComponent(ctx, n, ext, new[] { new GhPort("x", "x", ExprParam) }, new[] { new GhPort("Result", "R", GhCatalog.DataParamGuid) },
                               new int?[] { 0 }, new int?[] { 1 }, c => c.Set("Expression", $"Contains(x, \"{needle}\")"), 1);
                return;
            }
            if (ctx.Chains.TryGetValue(id, out var chainNodes))
            {
                var ot = Component(OpName(type));
                {
                    int cnt = chainNodes.Count + 2;
                    var no = WriteComponent(ctx, n, ot, Extend(ot.Inputs, cnt), ot.Outputs.Take(1).ToArray(), Enumerable.Repeat((int?)-1, cnt).ToArray(), Seq(1), null, 0, 1);
                    // object inputs: first node A, B; every further node B; the end node B
                    var all = chainNodes.Concat(new[] { n }).ToList();
                    var obj = ctx.Objects[ctx.Objects.Count - 1].Chunks[0].Chunks.First(c => c.Name == "ParameterData").Chunks.Where(c => c.Name == "InputParam").ToList();
                    no.Ins.Clear();
                    for (int k = 0; k < all.Count; k++)
                    {
                        var target = k == all.Count - 1 ? no : new NodeOut { Object = no.Object };
                        if (k == 0) { target.Ins[0] = obj[0]; InputSettings(ctx, obj[0], all[0], 0); }
                        target.Ins[1] = obj[k + 1];
                        InputSettings(ctx, obj[k + 1], all[k], 1);
                        if (k < all.Count - 1) ctx.Nodes[(string)all[k]["id"]] = target;
                    }
                    return;
                }
            }
            if (type == "core.param.data" && !ctx.WiredIn(id).Contains(0) && Data(n, 0) is JsonObject nd0 && nd0.Count == 1 && nd0.First().Value is JsonArray na0 && na0.Count == 1 && na0[0] == null
                && Component("Null Placeholder") is GhType nph)
            {
                WriteComponent(ctx, n, nph, nph.Inputs, nph.Outputs, new int?[0], Seq(1), null, 0);
                return;
            }
            if (type == "std.tree.mappaths" && GhCatalog.Find("Path Mapper", GhStyle.Floating) is GhType pmt && !ctx.WiredIn(id).Contains(1) && !ctx.WiredIn(id).Contains(2))
            {
                List<string> Texts(int i) => (Data(n, i)?.SelectMany(kv => kv.Value as JsonArray ?? new JsonArray()) ?? Enumerable.Empty<JsonNode>())
                    .Select(v => v is JsonObject o ? Str(o["v"]) : Str(v)).ToList();
                var srcs = Texts(1);
                var tgts = Texts(2);
                if (srcs.Count > 0 && srcs.Count == tgts.Count)
                {
                    WriteFloating(ctx, n, pmt, label ?? pmt.Name, c =>
                    {
                        c.Set("Access", 2);
                        var lx = c.Add("lexers");
                        lx.Set("lexer_count", srcs.Count);
                        for (int k = 0; k < srcs.Count; k++) { lx.Set("source", srcs[k], null, k); lx.Set("target", tgts[k], null, k); }
                    }, true, 180, 40);
                    return;
                }
            }
            if (ParamTypes.TryGetValue(type, out var pname) && GhCatalog.Find(pname, GhStyle.Floating) is GhType pt) { WriteFloating(ctx, n, pt, label ?? pt.Name); return; }
            if (type.StartsWith(ObjectPrefix, StringComparison.Ordinal) && GhCatalog.ById(type.Substring(ObjectPrefix.Length)) is GhType objType)
            {
                // only inside graphs built by Emulation: one object with its own ports
                WriteComponent(ctx, n, objType, objType.Inputs, objType.Outputs, Seq(objType.Inputs.Length), Seq(objType.Outputs.Length));
                return;
            }
            switch (type)
            {
                case "core.input.textbox":
                    {
                        var t = GhCatalog.Find("Panel", GhStyle.Floating);
                        if (t == null) break;
                        var text = (State(n, "text") ?? "").Replace("\n", "\r\n");
                        double.TryParse(State(n, "w"), NumberStyles.Float, CultureInfo.InvariantCulture, out var w);
                        double.TryParse(State(n, "h"), NumberStyles.Float, CultureInfo.InvariantCulture, out var h);
                        WriteFloating(ctx, n, t, label ?? "", c =>
                        {
                            c.Set("UserText", text);
                            var pp = c.Add("PanelProperties");
                            pp.Set("Colour", "#FFFFFA5A", ArchiveType.Colour);
                            pp.Set("DrawIndices", true);
                            pp.Set("DrawPaths", true);
                            pp.Set("Multiline", State(n, "multiline") != "0");
                            pp.Set("SpecialCodes", false);
                            pp.Set("Stream", false);
                            pp.Set("Wrap", true);
                        }, true, w > 0 ? w : 140, h > 0 ? h : 60);
                        return;
                    }
                case "core.input.slider":
                    {
                        var t = GhCatalog.Find("Number Slider", GhStyle.Floating);
                        if (t == null) break;
                        double D(string k, double def) => double.TryParse(State(n, k), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : def;
                        WriteFloating(ctx, n, t, label ?? "", c =>
                        {
                            var s = c.Add("Slider");
                            s.Set("Digits", (int)D("decimals", 0));
                            s.Set("GripDisplay", 1);
                            s.Set("Interval", 0);
                            s.Set("Max", D("max", 1));
                            s.Set("Min", D("min", 0));
                            s.Set("SnapCount", 0);
                            s.Set("Value", D("value", 0));
                        }, false, 200);
                        return;
                    }
                case "core.input.toggle":
                    {
                        var t = GhCatalog.Find("Boolean Toggle", GhStyle.Floating);
                        if (t == null) break;
                        WriteFloating(ctx, n, t, label ?? t.Name, c => c.Set("ToggleValue", State(n, "value") == "1"), false);
                        return;
                    }
                case "core.input.valuepicker":
                    {
                        var t = GhCatalog.Find("Value List", GhStyle.Floating);
                        if (t == null) break;
                        var lines = (State(n, "items") ?? "").Replace("\r", "").Split('\n').Where(l => l.Length > 0).ToList();
                        int.TryParse(State(n, "selected"), out var sel);
                        WriteFloating(ctx, n, t, label ?? t.Name, c =>
                        {
                            c.Set("ListCount", lines.Count);
                            for (int k = 0; k < lines.Count; k++)
                            {
                                var eq = lines[k].IndexOf('=');
                                var nm = eq >= 0 ? lines[k].Substring(0, eq) : lines[k];
                                var val = eq >= 0 ? lines[k].Substring(eq + 1) : lines[k];
                                var li = c.Add("ListItem", k);
                                li.Set("Expression", double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out _) || val == "true" || val == "false" ? val : "\"" + val + "\"");
                                li.Set("Name", nm);
                                li.Set("Selected", k == sel);
                            }
                        }, false, 120);
                        return;
                    }
                case "core.remote.sender":
                    {
                        var t = GhCatalog.Find("Remote Sender", GhStyle.Floating);
                        if (t == null) break;
                        var key = State(n, "key") ?? label ?? "A";
                        var no = WriteFloating(ctx, n, t, key);
                        ctx.Sender(key, no.Object);
                        return;
                    }
                case "core.remote.receiver":
                    {
                        var t = GhCatalog.Find("Remote Receiver", GhStyle.Floating);
                        if (t == null) break;
                        var key = State(n, "key") ?? label ?? "A";
                        WriteFloating(ctx, n, t, key, c => c.Set("WireDisplay", 2), false);
                        var obj = ctx.Objects[ctx.Objects.Count - 1].Chunks[0];
                        obj.Items.RemoveAll(i => i.Name == "SourceCount");
                        ctx.Receiver(key, ctx.Input(obj));
                        return;
                    }
                case "core.component.input":
                case "core.component.output":
                    if (ctx.Scope.StartsWith("def:", StringComparison.Ordinal) || ctx.Scope.StartsWith("ph:", StringComparison.Ordinal)) { WriteHook(ctx, n, type == "core.component.input"); return; }
                    break;
                case "core.import.placeholder":
                    if (WriteImported(ctx, n)) return;
                    break;
                case "std.math.add":
                    {
                        var t = Component("Addition");
                        if (t == null) break;
                        WriteComponent(ctx, n, t, Extend(t.Inputs, 2), t.Outputs.Take(1).ToArray(), Seq(2), Seq(1));
                        return;
                    }
                case "std.math.formula":
                    {
                        var t = Component("Expression");
                        var e = SingleValue(n, 0);
                        if (t == null || e == null || ctx.WiredIn(id).Contains(0)) break;
                        int vars = Math.Max(1, InputCount(n) - 1);
                        var names = new[] { "x", "y", "z", "u", "v", "w" };
                        var ports = Enumerable.Range(0, vars).Select(k => k < names.Length ? new GhPort(names[k], names[k], ExprParam) : new GhPort("x" + k, "x" + k, ExprParam)).ToArray();
                        ports = ports.Select(q => new GhPort(q.Name, q.Nick, q.TypeId, t.Inputs.FirstOrDefault()?.Extras)).ToArray();
                        WriteComponent(ctx, n, t, ports, new[] { new GhPort("Result", "R", GhCatalog.DataParamGuid) },
                                       Enumerable.Range(1, vars).Select(k => (int?)k).ToArray(), Seq(1), c => c.Set("Expression", e), 0);
                        return;
                    }
                case "std.list.getitem":
                    {
                        var t = Component("List Item");
                        if (t == null || t.Inputs.Length < 3) break;
                        WriteComponent(ctx, n, t, t.Inputs.Take(3).ToArray(), new[] { new GhPort("Item", "i", GhCatalog.DataParamGuid, t.Outputs.FirstOrDefault()?.Extras) }, Seq(3), Seq(1),
                                       c => { c.Items.RemoveAll(i => i.Name == "BaseOutputIndex"); c.Set("BaseOutputIndex", 0); });
                        return;
                    }
                case "std.tree.removeempty":
                    {
                        var t = Component("Clean Tree");
                        if (t == null || t.Inputs.Length != 4) break;
                        WriteComponent(ctx, n, t, t.Inputs, t.Outputs, new int?[] { 1, null, 2, 0 }, Seq(1));
                        return;
                    }
                case "std.math.round":
                    {
                        var t = Component("Round");
                        var step = SingleValue(n, 1);
                        var mode = SingleValue(n, 2) ?? "Nearest";
                        int m = Array.IndexOf(new[] { "Nearest", "Down", "Up" }, mode);
                        bool stepOk = (step == null && !HasData(n, 1)) || (step != null && double.TryParse(step, NumberStyles.Float, CultureInfo.InvariantCulture, out var sv) && sv == 1);
                        if (t == null || m < 0 || !stepOk || ctx.WiredIn(id).Contains(1) || ctx.WiredIn(id).Contains(2)) break;
                        // Nearest/Floor/Ceiling of the same value share one object (the import splits it into three nodes)
                        var rk = ctx.InKey(n, 0) + "|" + (Label(n) == "Nearest" || Label(n) == "Floor" || Label(n) == "Ceiling" ? "" : Label(n));
                        if (ctx.Rounds.TryGetValue(rk, out var shared) && shared.outs[m] == null)
                        {
                            shared.outs[m] = 0;
                            var g = shared.no.Outs[-1 - m];
                            var no2 = new NodeOut { Object = shared.no.Object };
                            no2.Ins[0] = shared.no.Ins[0];
                            no2.Outs[0] = g;
                            ctx.Nodes[id] = no2;
                            return;
                        }
                        var outs = new int?[3];
                        outs[m] = 0;
                        var rno = WriteComponent(ctx, n, t, t.Inputs, t.Outputs, Seq(1), outs, null, 1, 2);
                        for (int k = 0; k < 3; k++) rno.Outs[-1 - k] = ctx.Id(id, "out", k);
                        ctx.Rounds[rk] = (rno, outs);
                        return;
                    }
                case "std.math.differences":
                    {
                        var t = Component("Relative Differences");
                        if (t == null) break;
                        WriteComponent(ctx, n, t, t.Inputs, t.Outputs, Seq(1), Seq(1));
                        return;
                    }
                case "std.geo.line":
                    {
                        var t = GhCatalog.Find("Line", GhStyle.Params);
                        if (t == null) break;
                        WriteComponent(ctx, n, t, t.Inputs, t.Outputs, Seq(2), Seq(1));
                        return;
                    }
                case "tekla.model.beamfromline":
                    {
                        var t = GhCatalog.ById(TeklaBeamSteel) ?? Component("Beam");
                        if (t == null) break;
                        WriteComponent(ctx, n, t, t.Inputs, t.Outputs, Seq(4), Seq(1));
                        return;
                    }
            }

            if (type.StartsWith("custom.", StringComparison.Ordinal) && _defs.TryGetValue(type, out var def) && !_defsInProgress.Contains(type))
            {
                WriteCluster(ctx, n, def);
                return;
            }
            // variable inputs / outputs
            var vin = Converter.VarIn.FirstOrDefault(kv => kv.Value == type && Component(kv.Key) != null);
            if (vin.Key != null)
            {
                var t = Component(vin.Key);
                int cnt = InputCount(n);
                WriteComponent(ctx, n, t, Extend(t.Inputs, cnt), t.Outputs, Seq(cnt), Seq(t.Outputs.Length));
                return;
            }
            var vout = Converter.VarOut.FirstOrDefault(kv => kv.Value == type && Component(kv.Key) != null);
            if (vout.Key != null)
            {
                var t = Component(vout.Key);
                int cnt = int.TryParse(State(n, "outputs"), out var oc) ? oc : Math.Max(t.Outputs.Length, ctx.MaxOut(id) + 1);
                WriteComponent(ctx, n, t, t.Inputs, Extend(t.Outputs, cnt), Seq(t.Inputs.Length), Seq(cnt));
                return;
            }
            // table of simple counterparts: the variant that serves all connected ports
            if (Candidates().TryGetValue(type, out var cands))
            {
                var wi = ctx.WiredIn(id);
                var wo = ctx.WiredOut(id);
                var best = cands
                    .Where(c => wo.All(o => c.Outs.Contains(o)) && wi.All(i => c.Ins.Take(c.Type.Inputs.Length).Contains(i)))
                    .OrderByDescending(c => Enumerable.Range(0, InputCount(n)).Count(i => HasData(n, i) && c.Ins.Contains(i)))
                    .FirstOrDefault();
                if (best != null)
                {
                    WriteComponent(ctx, n, best.Type, best.Type.Inputs, best.Type.Outputs, best.Ins, best.Outs,
                                   best.Type.Name == "Position" && best.Type.Lib != null ? (Action<ArchiveChunk>)(c => PositionSwitch(c, n)) : null);
                    return;
                }
            }
            WritePlaceholder(ctx, n);
        }

        /// <summary>Import placeholder of an object type the catalog knows: written as that object again.</summary>
        private bool WriteImported(Ctx ctx, JsonObject n)
        {
            var original = State(n, "original");
            // several types can share the name: the one with the same port names
            var same = GhCatalog.Types.Where(x => PlainName(x.Name) == original).ToList();
            var pin = State(n, "inputs") ?? "";
            var pout = State(n, "outputs") ?? "";
            var t = (State(n, "id") is string gid ? GhCatalog.ById(gid) : null)
                    ?? same.FirstOrDefault(x => string.Join("|", x.Inputs.Select(p => p.Name)) == pin && string.Join("|", x.Outputs.Select(p => p.Name)) == pout)
                    ?? GhCatalog.Find(original);
            if (t == null) return false;
            if (t.Style == GhStyle.Floating)
            {
                WriteFloating(ctx, n, t, Label(n) ?? t.Name);
                return true;
            }
            WriteComponent(ctx, n, t, t.Inputs, t.Outputs, Seq(t.Inputs.Length), Seq(t.Outputs.Length));
            return true;
        }

        // ------------------------------------------------------------ nodes built from several objects
        private static readonly HashSet<string> BeamTypes = new HashSet<string> { "tekla.model.beam", "freecad.bim.beam", "blender.struct.beam" };
        private static readonly HashSet<string> ColumnTypes = new HashSet<string> { "tekla.model.column", "freecad.bim.column", "blender.struct.column" };

        // part objects of the current Tekla link (steel and concrete each have their own)
        public const string TeklaBeamSteel = "ee36625b-6e2a-459c-85bf-e4b37012021c", TeklaBeamConcrete = "0c482770-0eca-4100-85b1-7bc5e27f7be1",
            TeklaColumnSteel = "70e34977-d197-4775-9e12-65981146c7f5", TeklaColumnConcrete = "87167a97-411f-4342-a0c0-7572bb8d08e3";
        /// <summary>Node type "obj:{id}" in an emulation graph: the catalog object with that id, ports 1:1.</summary>
        private const string ObjectPrefix = "obj:";

        /// <summary>Material given as a value and named like a concrete grade (C30/37, CONCRETE_UNDEFINED, Beton ...).</summary>
        private static bool IsConcrete(JsonObject n, int i)
        {
            var v = (Data(n, i)?.Select(kv => kv.Value as JsonArray).FirstOrDefault(a => a != null && a.Count > 0)?[0] as JsonObject)?["v"];
            var m = (Str(v) ?? "").Trim().ToUpperInvariant();
            return m.Length > 1 && ((m[0] == 'C' || m[0] == 'B') && char.IsDigit(m[1]) || m.StartsWith("LC", StringComparison.Ordinal) && m.Length > 2 && char.IsDigit(m[2]))
                || m.Contains("CONCRETE") || m.Contains("BETON");
        }

        private static JsonObject Emu(params JsonObject[] nodes) => new JsonObject { ["nodes"] = new JsonArray(nodes), ["wires"] = new JsonArray() };
        private static JsonObject ENode(string id, string type, double x, double y, JsonObject input = null, int inputIdx = -1)
        {
            var n = new JsonObject { ["id"] = id, ["type"] = type, ["x"] = x, ["y"] = y };
            if (input != null)
            {
                var ins = new JsonArray();
                for (int k = 0; k < inputIdx; k++) ins.Add(new JsonObject());
                ins.Add(input);
                n["inputs"] = ins;
            }
            return n;
        }
        private static void EWire(JsonObject g, string a, int o, string b, int i) =>
            ((JsonArray)g["wires"]).Add(new JsonObject { ["from"] = a, ["output"] = o, ["to"] = b, ["input"] = i });
        private static JsonObject Val(string t, string v) => new JsonObject { ["data"] = new JsonObject { ["{0}"] = new JsonArray(new JsonObject { ["t"] = t, ["v"] = v }) } };

        /// <summary>
        /// Inner graph (made of nodes that have counterparts) for a node without one; hooks are "in{k}" / "out{k}".
        /// Null: no such graph, the cluster stays a placeholder.
        /// </summary>
        private JsonObject Emulation(Ctx ctx, JsonObject n, string type)
        {
            if (BeamTypes.Contains(type) || ColumnTypes.Contains(type))
            {
                // Start, End | Base, Height; then Profile, Material, Class, Name, Part Prefix, Assembly Prefix, Finish,
                // Position Plane, Plane Offset, Rotation, Rotation Offset, Position Depth, Depth Offset, Run -> axis + attributes + position + beam/column
                bool column = ColumnTypes.Contains(type);
                bool concrete = !ctx.WiredIn((string)n["id"]).Contains(3) && IsConcrete(n, 3);
                var part = column ? (concrete ? TeklaColumnConcrete : TeklaColumnSteel) : (concrete ? TeklaBeamConcrete : TeklaBeamSteel);
                if (GhCatalog.ById(part) == null || Component("Part Attributes") == null || Component("Position") == null) return null;
                var g = column
                    ? Emu(ENode("axis", "std.geo.linedir", 200, 0, Val("vec", "0;0;1"), 1))
                    : Emu(ENode("axis", "std.geo.line", 200, 0));
                ((JsonArray)g["nodes"]).Add(ENode("attr", "tekla.part.attributes", 200, 150));
                ((JsonArray)g["nodes"]).Add(ENode("pos", "tekla.part.positionsettings", 200, 450));
                ((JsonArray)g["nodes"]).Add(ENode("beam", ObjectPrefix + part, 500, 150));
                if (column) { EWire(g, "in0", 0, "axis", 0); EWire(g, "in1", 0, "axis", 2); }
                else { EWire(g, "in0", 0, "axis", 0); EWire(g, "in1", 0, "axis", 1); }
                EWire(g, "axis", 0, "beam", 0);
                EWire(g, "in2", 0, "beam", 1);                       // profile
                EWire(g, "in3", 0, "attr", 2);                       // material
                EWire(g, "in4", 0, "attr", 4);                       // class
                EWire(g, "in5", 0, "attr", 0);                       // name
                EWire(g, "in8", 0, "attr", 3);                       // finish
                for (int k = 0; k < 6; k++) EWire(g, "in" + (9 + k), 0, "pos", k);
                EWire(g, "attr", 0, "beam", 2);
                EWire(g, "pos", 0, "beam", 3);
                EWire(g, "beam", 0, "out0", 0);
                return g;
            }
            if (type == "std.list.pairs")
            {
                // A = items without the last, B = items without the first; closed: A = all, B = shifted around
                var closedIn = InputJson(n, 1);
                bool wired = ctx.WiredIn((string)n["id"]).Contains(1);
                if (wired) return null;
                var cv = (closedIn?["data"] as JsonObject)?.Select(kv => kv.Value as JsonArray).FirstOrDefault(a => a != null && a.Count > 0)?[0];
                bool closed = cv is JsonObject co && (Str(co["v"]) == "1" || Str(co["v"]) == "True" || Str(co["v"]) == "true");
                if (Component("Shift List") == null || Component("Reverse List") == null) return null;
                JsonObject Shift(string id, double x, double y, bool wrap) => new JsonObject
                {
                    ["id"] = id, ["type"] = "std.list.rotate", ["x"] = x, ["y"] = y,
                    ["inputs"] = new JsonArray(new JsonObject(), Val("int", "1"), Val("bool", wrap ? "1" : "0")),
                };
                var g = Emu(Shift("b", 300, 120, closed));
                EWire(g, "in0", 0, "b", 0);
                EWire(g, "b", 0, "out1", 0);
                if (closed)
                    EWire(g, "in0", 0, "out0", 0);
                else
                {
                    ((JsonArray)g["nodes"]).Add(ENode("r1", "std.list.reverseorder", 200, 0));
                    ((JsonArray)g["nodes"]).Add(Shift("a", 400, 0, false));
                    ((JsonArray)g["nodes"]).Add(ENode("r2", "std.list.reverseorder", 600, 0));
                    EWire(g, "in0", 0, "r1", 0);
                    EWire(g, "r1", 0, "a", 0);
                    EWire(g, "a", 0, "r2", 0);
                    EWire(g, "r2", 0, "out0", 0);
                }
                return g;
            }
            return null;
        }

        // ------------------------------------------------------------ clusters
        /// <summary>Hook object inside a cluster document (input: source of the inner wires, output: collects them).</summary>
        private void WriteHook(Ctx ctx, JsonObject n, bool input)
        {
            var id = (string)n["id"];
            var no = new NodeOut { Object = ctx.Id(id) };
            var name = Label(n);
            if (string.IsNullOrEmpty(name)) name = input ? "In" : "Out";
            ctx.NewObject(input ? GhCatalog.ClusterInputGuid : GhCatalog.ClusterOutputGuid, null, name, out var c);
            c.Set("CustomDescription", "");
            c.Set("CustomName", "");
            c.Set("CustomNickName", "");
            c.Set("Description", input ? "Cluster input" : "Cluster output");
            c.Set("InstanceGuid", no.Object, ArchiveType.Guid);
            c.Set("Name", name);
            c.Set("NickName", name);
            c.Set("Optional", false);
            if (input)
            {
                var d = Data(n, 0);
                if (d != null) PersistentData(c, d, $"component input {name}");
                c.Set("SourceCount", 0);
            }
            else no.Ins[0] = ctx.Input(c);
            var (px, py) = Pivot(n);
            Attributes(c, px, py, 60, 24, false);
            no.Outs[0] = no.Object;
            ctx.Nodes[id] = no;
        }

        private static List<JsonObject> Hooks(JsonObject graph, string type) =>
            (graph["nodes"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().Where(x => (string)x["type"] == type)
                .OrderBy(x => (double?)x["y"] ?? 0).ThenBy(x => (double?)x["x"] ?? 0).ToList();

        /// <summary>Embedded document of a definition: written once, the same bytes for every instance.</summary>
        private byte[] ClusterDocument(string defId, JsonObject graph, out List<string> libs)
        {
            var ctx = new Ctx(this, "def:" + defId);
            _defsInProgress.Add(defId);
            try { ctx.Build(graph); }
            finally { _defsInProgress.Remove(defId); }
            libs = ctx.Libs.ToList();
            var doc = new ArchiveChunk { Name = "Document", Index = -1 };
            FillDocument(doc, ctx, defId, FixedDate);
            return ArchiveWriter.Write(doc);
        }

        private readonly Dictionary<string, List<string>> _docLibs = new Dictionary<string, List<string>>();

        private void WriteCluster(Ctx ctx, JsonObject n, JsonObject def)
        {
            var defId = (string)def["id"];
            var graph = def["graph"] as JsonObject ?? new JsonObject();
            if (!_docCache.TryGetValue(defId, out var bytes))
            {
                bytes = ClusterDocument(defId, graph, out var libs);
                _docCache[defId] = bytes;
                _docLibs[defId] = libs;
            }
            foreach (var l in _docLibs[defId]) ctx.Libs.Add(l);
            var inner = "def:" + defId;
            var ins = Hooks(graph, "core.component.input").Select(h => (Guid.Parse(Converter.Nid(inner, (string)h["id"])), Label(h) ?? "In")).ToList();
            var outs = Hooks(graph, "core.component.output").Select(h => (Guid.Parse(Converter.Nid(inner, (string)h["id"])), Label(h) ?? "Out")).ToList();
            var defName = (string)def["name"] ?? "Cluster";
            WriteClusterObject(ctx, n, bytes, Label(n) ?? (defName == "Cluster" ? "" : defName), ins, outs);
            _res.Clusters++;
        }

        private void WriteClusterObject(Ctx ctx, JsonObject n, byte[] doc, string nick, List<(Guid hook, string name)> ins, List<(Guid hook, string name)> outs)
        {
            var id = (string)n["id"];
            var no = new NodeOut { Object = ctx.Id(id) };
            ctx.NewObject(GhCatalog.ClusterGuid, null, "Cluster", out var c);
            c.Set("ClusterDocument", doc, ArchiveType.Bytes);
            Head(c, no.Object, "Cluster", nick, n, "Contains a cluster of objects");
            c.Set("PreviewDocument", false);
            c.Add("Author").Set("Company", "").Set("Copyright", "").Set("EMail", "").Set("Name", "").Set("Website", "");
            var pm = c.Add("ParamMap");
            var (px, py) = Pivot(n);
            double h = Math.Max(1, Math.Max(ins.Count, outs.Count)) * 20 + 4;
            Attributes(c, px, py, 120, h, true);
            var pd = c.Add("ParameterData");
            pd.Set("InputCount", ins.Count);
            for (int k = 0; k < ins.Count; k++) pd.Set("InputId", Guid.Parse(GhCatalog.DataParamGuid), ArchiveType.Guid, k);
            pd.Set("OutputCount", outs.Count);
            for (int k = 0; k < outs.Count; k++) pd.Set("OutputId", Guid.Parse(GhCatalog.DataParamGuid), ArchiveType.Guid, k);
            var keys = new List<(Guid, Guid)>();
            double top = py - h / 2 + 12;
            for (int k = 0; k < ins.Count; k++)
            {
                var g = ctx.Id(id, "cin", k);
                no.Ins[k] = InParam(ctx, pd, "InputParam", k, g, new GhPort(ins[k].name, ins[k].name, GhCatalog.DataParamGuid), n, k, px - 40, top + 20 * k);
                keys.Add((g, ins[k].hook));
            }
            for (int k = 0; k < outs.Count; k++)
            {
                var g = ctx.Id(id, "cout", k);
                OutParam(pd, "OutputParam", k, g, new GhPort(outs[k].name, outs[k].name, GhCatalog.DataParamGuid), px + 40, top + 20 * k, ctx.FlagsOf(id, k));
                no.Outs[k] = g;
                keys.Add((g, outs[k].hook));
            }
            pm.Set("Count", keys.Count);
            for (int k = 0; k < keys.Count; k++)
            {
                pm.Set("Key", keys[k].Item1, ArchiveType.Guid, k);
                pm.Set("Value", keys[k].Item2, ArchiveType.Guid, k);
            }
            ctx.Nodes[id] = no;
        }

        /// <summary>Port names of a node: from the registry, else from the file (inputs) and the wires (outputs).</summary>
        private PortNames Ports(Ctx ctx, JsonObject n)
        {
            var type = (string)n["type"];
            var known = _ports?.Invoke(type);
            var ins = (n["inputs"] as JsonArray ?? new JsonArray()).Select((j, k) => (j as JsonObject)?["label"] != null ? (string)j["label"] : (j as JsonObject)?["name"] != null ? (string)j["name"] : null).ToList();
            int inCount = InputCount(n);
            if (type == "core.import.placeholder")
            {
                var si = (State(n, "inputs") ?? "").Split('|').Where(s => s.Length > 0).ToArray();
                var so = (State(n, "outputs") ?? "").Split('|').Where(s => s.Length > 0).ToArray();
                return new PortNames { Inputs = si, Outputs = so };
            }
            var r = new PortNames();
            int nin = Math.Max(Math.Max(inCount, known?.Inputs.Length ?? 0), ctx.WiredIn((string)n["id"]).DefaultIfEmpty(-1).Max() + 1);
            if (known != null && n["inputCount"] != null) nin = inCount;
            r.Inputs = Enumerable.Range(0, nin).Select(k => k < ins.Count && ins[k] != null ? ins[k] : known != null && k < known.Inputs.Length ? known.Inputs[k] : "In " + k).ToArray();
            var outLabels = (n["outputs"] as JsonArray ?? new JsonArray()).Select(j => (j as JsonObject)?["label"] != null ? (string)j["label"] : null).ToList();
            int nout = Math.Max(known?.Outputs.Length ?? 0, ctx.MaxOut((string)n["id"]) + 1);
            r.Outputs = Enumerable.Range(0, nout).Select(k => k < outLabels.Count && outLabels[k] != null ? outLabels[k] : known != null && k < known.Outputs.Length ? known.Outputs[k] : "Out " + k).ToArray();
            return r;
        }

        /// <summary>Node without counterpart: cluster with the same ports; the panel inside names the node (and lets the import restore it).</summary>
        private void WritePlaceholder(Ctx ctx, JsonObject n)
        {
            var type = (string)n["type"];
            var ports = Ports(ctx, n);
            var key = type == "core.import.placeholder" ? (State(n, "original") ?? type) : type;
            _placeholderTypes[key] = (_placeholderTypes.TryGetValue(key, out var c0) ? c0 : 0) + 1;
            _res.Placeholders++;

            var info = new JsonObject { ["type"] = type };
            if (n["state"] is JsonObject st) info["state"] = st.DeepClone();
            if (n["inputCount"] != null) info["inputCount"] = n["inputCount"].DeepClone();
            if (n["collapse"] != null) info["collapse"] = n["collapse"].DeepClone();
            if (n["lacing"] != null) info["lacing"] = n["lacing"].DeepClone();
            if (n["outputs"] is JsonArray ol) info["outputs"] = ol.DeepClone();
            info["ins"] = ports.Inputs.Length;
            info["outs"] = ports.Outputs.Length;
            var text = PlaceholderMarker + info.ToJsonString(new JsonSerializerOptions { WriteIndented = false });

            // inner document: one hook per port and the panel
            var scope = "ph:" + (string)n["id"];
            var inner = new Ctx(this, scope);
            var hooksIn = new List<(Guid, string)>();
            var hooksOut = new List<(Guid, string)>();
            var emuGraph = Emulation(ctx, n, type);
            for (int k = 0; k < ports.Inputs.Length; k++)
            {
                var h = new JsonObject { ["id"] = "in" + k, ["type"] = "core.component.input", ["label"] = ports.Inputs[k], ["x"] = 0.0, ["y"] = 60.0 * k };
                if (emuGraph != null) ((JsonArray)emuGraph["nodes"]).Add(h);
                else WriteHook(inner, h, true);
                hooksIn.Add((inner.Id("in" + k), ports.Inputs[k]));
            }
            for (int k = 0; k < ports.Outputs.Length; k++)
            {
                var h = new JsonObject { ["id"] = "out" + k, ["type"] = "core.component.output", ["label"] = ports.Outputs[k], ["x"] = 900.0, ["y"] = 60.0 * k };
                if (emuGraph != null) ((JsonArray)emuGraph["nodes"]).Add(h);
                else WriteHook(inner, h, false);
                hooksOut.Add((inner.Id("out" + k), ports.Outputs[k]));
            }
            var emu = emuGraph;
            var panelType = GhCatalog.Find("Panel", GhStyle.Floating);
            if (panelType != null)
            {
                var pn = new JsonObject { ["id"] = "panel", ["type"] = "core.input.textbox", ["x"] = 300.0, ["y"] = emu != null ? -200.0 : 0.0 };
                WriteFloating(inner, pn, panelType, "Parametrus", c =>
                {
                    c.Set("UserText", text + "\r\n" + (emu != null ? $"Parametrus node \"{Label(n) ?? type}\" ({type}), built from the objects below."
                                                                         : $"Parametrus node \"{Label(n) ?? type}\" ({type}) has no counterpart here."));
                    var pp = c.Add("PanelProperties");
                    pp.Set("Colour", "#FFFFC8C8", ArchiveType.Colour);
                    pp.Set("DrawIndices", false);
                    pp.Set("DrawPaths", false);
                    pp.Set("Multiline", true);
                    pp.Set("SpecialCodes", false);
                    pp.Set("Stream", false);
                    pp.Set("Wrap", true);
                }, true, 300, 120);
            }
            inner.Build(emu ?? new JsonObject());
            var doc = new ArchiveChunk { Name = "Document", Index = -1 };
            FillDocument(doc, inner, type, FixedDate);
            foreach (var l in inner.Libs) ctx.Libs.Add(l);
            string nick = Label(n) ?? key;
            if (emu != null && Label(n) == null)
            {
                var last = key.Substring(key.LastIndexOf('.') + 1);
                nick = last.Length > 0 ? char.ToUpperInvariant(last[0]) + last.Substring(1) : key;
            }
            WriteClusterObject(ctx, n, ArchiveWriter.Write(doc), nick, hooksIn, hooksOut);
            if (emu != null) { _res.Placeholders--; _placeholderTypes[key]--; if (_placeholderTypes[key] == 0) _placeholderTypes.Remove(key); _res.Emulated++; }
            else _res.Problems.Add($"{Label(n) ?? type}: no counterpart for {key}, written as placeholder cluster");
        }

    }
}
