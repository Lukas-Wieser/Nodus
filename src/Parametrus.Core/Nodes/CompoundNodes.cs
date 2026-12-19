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
using System.Text.Json;
using System.Text.Json.Nodes;
using Parametrus.Core.Data;
using Parametrus.Core.Graph;
using Parametrus.Core.Serialization;

namespace Parametrus.Core.Nodes
{
    /// <summary>
    /// A user component: a graph saved as reusable node. Inputs/outputs are the
    /// <see cref="ComponentInputNode"/>/<see cref="ComponentOutputNode"/> nodes inside, ordered top to bottom.
    /// </summary>
    public sealed class ComponentDefinition
    {
        public const string Format = "parametrus-component";
        public const string FileExtension = ".prmtrsc";

        public string Id { get; set; }
        public string Name { get; set; }
        public string Category { get; set; } = "Custom";
        public string Subcategory { get; set; } = "";
        public string Description { get; set; } = "";
        public string Keywords { get; set; } = "";
        /// <summary>Short symbol (1–3 characters) shown as icon.</summary>
        public string Symbol { get; set; } = "";
        public int Revision { get; set; } = 1;
        /// <summary>
        /// Preset = one node with all its settings (inputs, state, label). Placing it creates that node itself
        /// (marked with a star), not a nested custom node.
        /// </summary>
        public bool IsPreset { get; set; }
        /// <summary>Inner graph in the normal .prmtrs format.</summary>
        public string Graph { get; set; }
        /// <summary>File the definition was loaded from (null = embedded in a graph file).</summary>
        public string SourceFile { get; set; }

        public static string MakeId(string name)
        {
            var slug = new string((name ?? "component").ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
            while (slug.Contains("--")) slug = slug.Replace("--", "-");
            return "custom." + (slug.Length == 0 ? "component" : slug) + "." + Guid.NewGuid().ToString("N").Substring(0, 6);
        }

        public JsonObject ToJsonObject() => new JsonObject
        {
            ["format"] = Format,
            ["id"] = Id,
            ["name"] = Name,
            ["category"] = Category,
            ["subcategory"] = Subcategory,
            ["description"] = Description,
            ["keywords"] = Keywords,
            ["symbol"] = Symbol,
            ["revision"] = Revision,
            ["kind"] = IsPreset ? "preset" : "component",
            ["graph"] = JsonNode.Parse(Graph),
        };

        public string ToJson() => ToJsonObject().ToJsonString(new JsonSerializerOptions { WriteIndented = true });

        public static ComponentDefinition FromJson(JsonObject o) => new ComponentDefinition
        {
            Id = (string)o["id"] ?? throw new FormatException("Component without id."),
            Name = (string)o["name"] ?? "Component",
            Category = (string)o["category"] ?? "Custom",
            Subcategory = (string)o["subcategory"] ?? "",
            Description = (string)o["description"] ?? "",
            Keywords = (string)o["keywords"] ?? "",
            Symbol = (string)o["symbol"] ?? "",
            Revision = (int?)o["revision"] ?? 1,
            IsPreset = (string)o["kind"] == "preset",
            Graph = o["graph"]?.ToJsonString() ?? throw new FormatException("Component without graph."),
        };

        public static ComponentDefinition FromJson(string json)
        {
            var o = JsonNode.Parse(json) as JsonObject ?? throw new FormatException("Invalid component file.");
            var fmt = (string)o["format"];
            if (fmt != Format && fmt != Parametrus.Core.Compat.LegacyNames.ComponentFormat) throw new FormatException("Not a Parametrus component file.");
            return FromJson(o);
        }

        public NodeInfo ToInfo() => new NodeInfo
        {
            Id = Id, Name = Name, Category = Category, Subcategory = Subcategory,
            Description = Description, Keywords = Keywords + (IsPreset ? " custom preset" : " custom component"),
            Type = IsPreset ? (PresetType() ?? typeof(ComponentNode)) : typeof(ComponentNode), Library = "Components",
        };

        /// <summary>Type of the node stored in a preset.</summary>
        public Type PresetType()
        {
            try
            {
                var id = (string)((JsonNode.Parse(Graph)?["nodes"] as JsonArray)?.FirstOrDefault()?["type"]);
                return id == null ? null : NodeRegistry.Find(id)?.Type;
            }
            catch { return null; }
        }

        /// <summary>Creates the node of a preset with all stored settings (new id, not in a graph).</summary>
        public Node CreatePresetNode()
        {
            var tmp = new NodeGraph();
            GraphSerializer.Deserialize(Graph, tmp, newIds: true);
            var n = tmp.Nodes.FirstOrDefault() ?? throw new InvalidOperationException($"Preset '{Name}' contains no node.");
            tmp.Remove(n, false);
            n.PresetName = Name;
            return n;
        }

        /// <summary>Preset from one node of a graph (Tekla objects of the node are not taken over).</summary>
        public static ComponentDefinition PresetFrom(NodeGraph graph, Node node, string name) => new ComponentDefinition
        {
            Id = MakeId(name), Name = name, Symbol = "★", IsPreset = true,
            Description = $"{node.Info?.Name} with stored settings",
            Graph = ComponentLibrary.StripOwnedObjects(GraphSerializer.Serialize(graph, new[] { node })),
        };
    }

    /// <summary>Keeps the known component definitions and registers them as nodes.</summary>
    public static class ComponentLibrary
    {
        private static readonly Dictionary<string, ComponentDefinition> _defs = new Dictionary<string, ComponentDefinition>(StringComparer.OrdinalIgnoreCase);

        public static IReadOnlyCollection<ComponentDefinition> All { get { lock (_defs) return _defs.Values.ToList(); } }

        public static ComponentDefinition Find(string id) { lock (_defs) return id != null && _defs.TryGetValue(id, out var d) ? d : null; }

        /// <summary>Registers (or replaces) a definition. Returns false if a newer revision is already known.</summary>
        public static bool Register(ComponentDefinition def, bool onlyIfNewer = false)
        {
            lock (_defs)
            {
                if (onlyIfNewer && _defs.TryGetValue(def.Id, out var known) && known.Revision >= def.Revision) return false;
                _defs[def.Id] = def;
            }
            if (def.IsPreset) NodeRegistry.RegisterFactory(def.ToInfo(), () => (Find(def.Id) ?? def).CreatePresetNode());
            else NodeRegistry.RegisterFactory(def.ToInfo(), () => new ComponentNode(Find(def.Id) ?? def));
            return true;
        }

        public static void Remove(string id)
        {
            lock (_defs) _defs.Remove(id);
            NodeRegistry.Unregister(id);
        }

        /// <summary>Loads all *.prmtrsc files of the folders. Returns problems as text.</summary>
        public static List<string> LoadFolders(IEnumerable<string> folders)
        {
            var errors = new List<string>();
            foreach (var dir in folders.Where(d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d)))
                foreach (var file in Directory.GetFiles(dir, "*" + ComponentDefinition.FileExtension).Concat(Directory.GetFiles(dir, "*" + Parametrus.Core.Compat.LegacyNames.ComponentExtension)))
                {
                    try
                    {
                        var def = ComponentDefinition.FromJson(File.ReadAllText(file));
                        def.SourceFile = file;
                        Register(def, onlyIfNewer: true);
                    }
                    catch (Exception ex) { errors.Add($"{Path.GetFileName(file)}: {ex.Message}"); }
                }
            return errors;
        }

        public static void Save(ComponentDefinition def, string file)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, def.ToJson());
            def.SourceFile = file;
        }

        /// <summary>
        /// Builds a definition from a set of nodes of <paramref name="graph"/>: wires entering the set become
        /// component inputs, wires leaving it become outputs. Returns the definition and the boundary mapping
        /// (outer source → input index, outer target ← output index) so the caller can rewire.
        /// </summary>
        public static ComponentDefinition FromSelection(NodeGraph graph, IReadOnlyCollection<Node> selection, string name,
            out List<OutputPort> inputSources, out List<List<InputPort>> outputTargets)
        {
            var set = new HashSet<Node>(selection);
            var incoming = graph.Wires.Where(w => !set.Contains(w.Source.Owner) && set.Contains(w.Target.Owner)).ToList();
            var outgoing = graph.Wires.Where(w => set.Contains(w.Source.Owner) && !set.Contains(w.Target.Owner)).ToList();

            // copy selection into a fresh graph (same ids)
            var inner = GraphSerializer.Deserialize(GraphSerializer.Serialize(graph, selection)).Graph;
            double minX = selection.Min(n => n.X), maxX = selection.Max(n => n.X + 220);

            inputSources = new List<OutputPort>();
            var bySource = incoming.GroupBy(w => w.Source).OrderBy(g => g.Min(w => w.Target.Owner.Y + w.Target.Index * 20)).ToList();
            int k = 0;
            foreach (var g in bySource)
            {
                var first = g.First().Target;
                var bn = new ComponentInputNode { Label = UniqueName(g.Count() == 1 ? first.Name : g.Key.Name, inner) };
                inner.Add(bn, minX - 260, g.Min(w => w.Target.Owner.Y) + k * 10);
                foreach (var w in g) inner.Connect(bn.Outputs[0], inner.Find(w.Target.Owner.Id).Inputs[w.Target.Index]);
                inputSources.Add(g.Key);
                k++;
            }

            outputTargets = new List<List<InputPort>>();
            k = 0;
            foreach (var g in outgoing.GroupBy(w => w.Source).OrderBy(g => g.Key.Owner.Y + g.Key.Index * 20))
            {
                var bn = new ComponentOutputNode { Label = UniqueName(g.Key.Name, inner) };
                inner.Add(bn, maxX + 60, g.Key.Owner.Y + k * 10);
                inner.Connect(inner.Find(g.Key.Owner.Id).Outputs[g.Key.Index], bn.Inputs[0]);
                outputTargets.Add(g.Select(w => w.Target).ToList());
                k++;
            }

            return new ComponentDefinition { Id = ComponentDefinition.MakeId(name), Name = name, Graph = StripOwnedObjects(GraphSerializer.Serialize(inner)) };
        }

        /// <summary>Model objects belong to an instance, never to the definition (otherwise every instance would claim them).</summary>
        public static string StripOwnedObjects(string graphJson)
        {
            var root = JsonNode.Parse(graphJson) as JsonObject;
            foreach (var jn in (root?["nodes"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
                if (jn["state"] is JsonObject st) { st.Remove("objects"); if (st.Count == 0) jn.Remove("state"); }
            return root?.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) ?? graphJson;
        }

        /// <summary>
        /// Replaces <paramref name="selection"/> by an instance of <paramref name="def"/> (registered beforehand)
        /// and reconnects the outer wires. Returns the new instance.
        /// </summary>
        public static ComponentNode ReplaceSelection(NodeGraph graph, IReadOnlyCollection<Node> selection, ComponentDefinition def,
            IList<OutputPort> inputSources, IList<List<InputPort>> outputTargets)
        {
            double cx = selection.Average(n => n.X), cy = selection.Average(n => n.Y);
            var inst = (ComponentNode)NodeRegistry.Create(def.Id);
            // the selection is replaced: model objects of the old nodes are handed over to the inner nodes (same ids)
            var inner = new JsonObject();
            foreach (var n in selection)
            {
                var d = new Dictionary<string, string>();
                n.WriteState(d);
                if (d.Count == 0) continue;
                var jd = new JsonObject();
                foreach (var kv in d) jd[kv.Key] = kv.Value;
                inner[n.Id.ToString()] = jd;
            }
            if (inner.Count > 0) inst.ReadState(new Dictionary<string, string> { ["inner"] = inner.ToJsonString() });
            foreach (var n in selection.ToList()) graph.Remove(n, notify: false);
            graph.Add(inst, cx, cy);
            for (int i = 0; i < inputSources.Count && i < inst.Inputs.Count; i++)
                if (graph.Nodes.Contains(inputSources[i].Owner)) graph.Connect(inputSources[i], inst.Inputs[i]);
            for (int o = 0; o < outputTargets.Count && o < inst.Outputs.Count; o++)
                foreach (var t in outputTargets[o])
                    if (graph.Nodes.Contains(t.Owner)) graph.Connect(inst.Outputs[o], t);
            graph.Expire(inst);
            return inst;
        }

        /// <summary>Rebuilds all instances of a changed definition, keeping the wires by port name.</summary>
        public static int UpdateInstances(NodeGraph graph, ComponentDefinition def)
        {
            int count = 0;
            foreach (var old in graph.Nodes.OfType<ComponentNode>().Where(c => c.Definition.Id == def.Id).ToList())
            {
                var ins = graph.Wires.Where(w => w.Target.Owner == old).Select(w => (src: w.Source, name: w.Target.Name)).ToList();
                var outs = graph.Wires.Where(w => w.Source.Owner == old).Select(w => (name: w.Source.Name, dst: w.Target)).ToList();
                var state = new Dictionary<string, string>();
                old.WriteState(state);
                var inst = (ComponentNode)NodeRegistry.Create(def.Id);
                inst.Id = old.Id; inst.Label = old.Label; inst.Enabled = old.Enabled;
                graph.Remove(old, notify: false);
                graph.Add(inst, old.X, old.Y);
                inst.ReadState(state);
                foreach (var (src, name) in ins)
                {
                    var p = inst.Inputs.FirstOrDefault(i => i.Name == name);
                    if (p != null) graph.Connect(src, p);
                }
                foreach (var (name, dst) in outs)
                {
                    var p = inst.Outputs.FirstOrDefault(o => o.Name == name);
                    if (p != null) graph.Connect(p, dst);
                }
                graph.Expire(inst);
                count++;
            }
            return count;
        }

        private static string UniqueName(string name, NodeGraph g)
        {
            var used = new HashSet<string>(g.Nodes.Where(n => n is ComponentInputNode || n is ComponentOutputNode).Select(n => n.Label ?? ""), StringComparer.OrdinalIgnoreCase);
            var s = string.IsNullOrWhiteSpace(name) ? "Data" : name;
            var r = s; int i = 2;
            while (used.Contains(r)) r = s + " " + i++;
            return r;
        }
    }

    [Node("core.component.input", "Component Input", "Params", "Component",
        Description = "Input of a custom component. Its label is the input name; Default is used when nothing is connected (then the input is optional).",
        Keywords = "custom component cluster boundary parameter")]
    public sealed class ComponentInputNode : Node
    {
        /// <summary>Data passed in by the surrounding component (null = not inside a component / nothing connected).</summary>
        public DataTree Injected { get; set; }

        protected override void DefinePorts()
        {
            AddInput<object>("Default", "D", "Value used when the component input is not connected", Access.Tree, null, optional: true);
            AddOutput<object>("Data", "D", "Data of the component input", Access.Tree);
        }

        public bool HasDefault => !(Inputs[0].PersistentData?.IsEmpty ?? true) || Inputs[0].IsConnected;

        /// <summary>The component input may stay unconnected even without a default (the inner graph then gets no data).</summary>
        public bool Optional { get; set; }

        public override void WriteState(IDictionary<string, string> s) { if (Optional) s["optional"] = "1"; }
        public override void ReadState(IReadOnlyDictionary<string, string> s) => Optional = s.TryGetValue("optional", out var o) && o == "1";

        protected override void Solve(SolveAccess da)
        {
            var t = Injected != null && !Injected.IsEmpty ? Injected : da.GetTree(0);
            da.SetTree(0, t ?? new DataTree());
        }
    }

    [Node("core.component.output", "Component Output", "Params", "Component",
        Description = "Output of a custom component. Its label is the output name.",
        Keywords = "custom component cluster boundary result")]
    public sealed class ComponentOutputNode : Node
    {
        public DataTree Result { get; private set; } = new DataTree();

        protected override void DefinePorts()
        {
            AddInput<object>("Data", "D", "Data returned by the component", Access.Tree, null, optional: true);
        }

        protected override void Solve(SolveAccess da) => Result = da.GetTree(0) ?? new DataTree();
    }

    /// <summary>Instance of a <see cref="ComponentDefinition"/> inside a graph.</summary>
    public sealed class ComponentNode : Node, IPreviewSource
    {
        private NodeGraph _inner;
        private List<ComponentInputNode> _ins = new List<ComponentInputNode>();
        private List<ComponentOutputNode> _outs = new List<ComponentOutputNode>();

        public ComponentDefinition Definition { get; }
        public int BuiltRevision { get; }
        public NodeGraph InnerGraph => _inner;

        public ComponentNode(ComponentDefinition def)
        {
            Definition = def ?? throw new ArgumentNullException(nameof(def));
            BuiltRevision = def.Revision;
            Info = NodeRegistry.Find(def.Id) ?? def.ToInfo();
            Build();
        }

        protected override void DefinePorts() { /* ports come from the definition, see Build() */ }

        private void Build()
        {
            var res = GraphSerializer.Deserialize(Definition.Graph);
            _inner = res.Graph;
            _inner.Host = this;
            _inner.SolveRequested += (s, e) => { Expire(); Graph?.RequestSolve(); };
            _ins = _inner.Nodes.OfType<ComponentInputNode>().OrderBy(n => n.Y).ThenBy(n => n.X).ToList();
            _outs = _inner.Nodes.OfType<ComponentOutputNode>().OrderBy(n => n.Y).ThenBy(n => n.X).ToList();
            foreach (var i in _ins)
            {
                var desc = i.Inputs[0].Description;
                AddInput(typeof(object), i.DisplayName, Short(i.DisplayName), "Component input", Access.Tree, null, optional: i.HasDefault || i.Optional);
            }
            foreach (var o in _outs) AddOutput(typeof(object), o.DisplayName, Short(o.DisplayName), "Component output", Access.Tree);
        }

        private static string Short(string s) => string.IsNullOrEmpty(s) ? "?" : s.Length <= 3 ? s : s.Substring(0, 3);

        /// <summary>Names of remote receivers inside (also nested) that get their data from outside.</summary>
        public IReadOnlyList<string> OuterRemoteKeys() => _outerKeys ?? (_outerKeys = ComputeOuterKeys().Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        private List<string> _outerKeys;   // the inner graph is fixed per instance (a changed definition creates a new instance)

        private IEnumerable<string> ComputeOuterKeys()
        {
            var own = new HashSet<string>(_inner.Nodes.OfType<RemoteSenderNode>().Select(s => s.Key.Trim()), StringComparer.OrdinalIgnoreCase);
            foreach (var r in _inner.Nodes.OfType<RemoteReceiverNode>()) if (!own.Contains(r.Key.Trim())) yield return r.Key;
            foreach (var c in _inner.Nodes.OfType<ComponentNode>())
                foreach (var k in c.OuterRemoteKeys()) if (!own.Contains(k.Trim())) yield return k;
        }

        public override IEnumerable<Node> HiddenSources(NodeGraph graph)
        {
            var keys = OuterRemoteKeys();
            if (keys.Count == 0) return Enumerable.Empty<Node>();
            return graph.Nodes.OfType<RemoteSenderNode>().Where(s => keys.Any(k => RemoteNodeBase.Same(k, s.Key)));
        }

        protected override void Solve(SolveAccess da)
        {
            for (int i = 0; i < _ins.Count; i++)
            {
                _ins[i].Injected = da.GetTree(i) ?? new DataTree();
                _inner.Expire(_ins[i]);
            }
            // data of outside remote senders may have changed
            foreach (var n in _inner.Nodes)
                if (n is RemoteReceiverNode || n is ComponentNode c && c.OuterRemoteKeys().Count > 0) _inner.Expire(n);
            _inner.Solve();
            for (int o = 0; o < _outs.Count; o++) da.SetTree(o, _outs[o].Result);

            foreach (var n in _inner.Nodes)
                foreach (var m in n.Messages.Where(m => m.Level != MessageLevel.Remark))
                {
                    if (n is ComponentInputNode || n is ComponentOutputNode) continue;
                    var text = $"{n.DisplayName}: {m.Text}";
                    if (m.Level == MessageLevel.Error) da.Error(text); else da.Warn(text);
                }
        }

        /// <summary>3D preview of a custom node = preview of its content: geometry of the inner nodes that are enabled and have
        /// preview on (model objects of inner bake nodes as their preview geometry, nested custom nodes recursively).
        /// Component inputs/outputs are skipped (their data is shown by the nodes outside).</summary>
        public IEnumerable<object> PreviewGeometry
        {
            get
            {
                foreach (var n in _inner.Nodes.ToList())
                {
                    if (!n.Enabled || !n.Preview || n is ComponentInputNode || n is ComponentOutputNode) continue;
                    if (n is IPreviewSource ps)
                    {
                        foreach (var g in ps.PreviewGeometry ?? Enumerable.Empty<object>()) yield return g;
                        continue;
                    }
                    foreach (var o in n.Outputs)
                    {
                        int count = 0;
                        foreach (var d in o.Data.AllData())
                        {
                            if (++count > 20000) break;
                            yield return d;
                        }
                    }
                }
            }
        }

        /// <summary>States of the inner nodes (e.g. created Tekla objects) are stored with the instance.</summary>
        public override void WriteState(IDictionary<string, string> state)
        {
            var o = new JsonObject();
            foreach (var n in _inner.Nodes)
            {
                var d = new Dictionary<string, string>();
                n.WriteState(d);
                if (d.Count == 0) continue;
                var jd = new JsonObject();
                foreach (var kv in d) jd[kv.Key] = kv.Value;
                o[n.Id.ToString()] = jd;
            }
            if (o.Count > 0) state["inner"] = o.ToJsonString();
            state["revision"] = BuiltRevision.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        public override void ReadState(IReadOnlyDictionary<string, string> state)
        {
            if (!state.TryGetValue("inner", out var json)) return;
            if (!(JsonNode.Parse(json) is JsonObject o)) return;
            foreach (var kv in o)
            {
                if (!Guid.TryParse(kv.Key, out var id) || !(kv.Value is JsonObject jd)) continue;
                var n = _inner.Find(id);
                n?.ReadState(jd.ToDictionary(x => x.Key, x => (string)x.Value));
            }
        }

        public override void OnRemoved(NodeGraph graph)
        {
            foreach (var n in _inner.Nodes.ToList()) _inner.Remove(n, notify: true);
        }

        public override void OnDuplicated()
        {
            foreach (var n in _inner.Nodes) n.OnDuplicated();
        }
    }
}
