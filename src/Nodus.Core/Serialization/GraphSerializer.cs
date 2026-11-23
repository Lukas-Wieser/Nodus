using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Nodus.Core.Data;
using Nodus.Core.Geometry;
using Nodus.Core.Graph;

namespace Nodus.Core.Serialization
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

    /// <summary>JSON file format (*.nodus) for graphs.</summary>
    public static class GraphSerializer
    {
        /// <summary>Renamed node ids, so older files still load.</summary>
        private static readonly Dictionary<string, string> LegacyIds = new Dictionary<string, string>
        {
            ["std.tree.flatten"] = "std.tree.collapse",
            ["std.tree.graft"] = "std.tree.separate",
            ["std.tree.entwine"] = "std.tree.inputbranches",
        };

        /// <summary>Renamed input modifiers (older files store "Flatten"/"Graft").</summary>
        private static string LegacyModifier(string s) => s?.Replace("Flatten", "Collapse").Replace("Graft", "Separate");

        public const string Format = "nodus-graph";
        public const int Version = 1;
        public const string FileExtension = ".nodus";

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
                if (n.Lacing != Lacing.Longest) jn["lacing"] = n.Lacing.ToString();
                if (n is IVariableInputs) jn["inputCount"] = n.Inputs.Count;

                var ins = new JsonArray();
                foreach (var i in n.Inputs)
                {
                    var ji = new JsonObject { ["name"] = i.Name };
                    if (i.Modifier != PortModifier.None) ji["modifier"] = i.Modifier.ToString();
                    ji["data"] = ValueSerializer.WriteTree(i.PersistentData ?? new DataTree());
                    ins.Add(ji);
                }
                jn["inputs"] = ins;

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
            return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        }

        public static LoadResult Deserialize(string json, NodeGraph into = null, bool newIds = false, double offsetX = 0, double offsetY = 0)
        {
            var res = new LoadResult { Graph = into ?? new NodeGraph() };
            var root = JsonNode.Parse(json) as JsonObject ?? throw new FormatException("Invalid graph file.");
            if ((string)root["format"] != Format) throw new FormatException("Not a Nodus graph file.");

            if (root["meta"] is JsonObject meta)
                foreach (var kv in meta) res.Graph.Metadata[kv.Key] = (string)kv.Value;

            var map = new Dictionary<string, Node>();
            foreach (var jn in (root["nodes"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
            {
                var type = (string)jn["type"];
                Node node;
                if (type != null && LegacyIds.TryGetValue(type, out var renamed)) type = renamed;
                try { node = NodeRegistry.Create(type); }
                catch (Exception ex)
                {
                    res.Warnings.Add($"Node '{type}' could not be created: {ex.Message}");
                    continue;
                }
                var id = (string)jn["id"];
                node.Id = newIds ? Guid.NewGuid() : Guid.Parse(id);
                node.X = (double)jn["x"] + offsetX;
                node.Y = (double)jn["y"] + offsetY;
                node.Label = (string)jn["label"];
                if (jn["enabled"] != null) node.Enabled = (bool)jn["enabled"];
                if (jn["lacing"] != null && Enum.TryParse<Lacing>((string)jn["lacing"], out var lac)) node.Lacing = lac;

                if (node is IVariableInputs && jn["inputCount"] != null)
                {
                    int count = (int)jn["inputCount"];
                    while (node.Inputs.Count < count && node.AddVariableInput() != null) { }
                    while (node.Inputs.Count > count && node.RemoveVariableInput(node.Inputs.Count - 1)) { }
                }

                if (jn["inputs"] is JsonArray ins)
                {
                    for (int i = 0; i < ins.Count && i < node.Inputs.Count; i++)
                    {
                        var ji = ins[i] as JsonObject;
                        if (ji == null) continue;
                        var port = node.Inputs[i];
                        if (ji["modifier"] != null && Enum.TryParse<PortModifier>(LegacyModifier((string)ji["modifier"]), out var mod)) port.Modifier = mod;
                        if (ji["data"] is JsonObject data)
                        {
                            try { port.PersistentData = ValueSerializer.ReadTree(data); }
                            catch (Exception ex) { res.Warnings.Add($"{node.DisplayName}.{port.Name}: {ex.Message}"); }
                        }
                        // missing "data" = keep the node's default value
                    }
                }

                if (jn["state"] is JsonObject js)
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
                if (o >= src.Outputs.Count || i >= dst.Inputs.Count)
                {
                    res.Warnings.Add($"Wire {src.DisplayName}[{o}] -> {dst.DisplayName}[{i}] skipped (port missing).");
                    continue;
                }
                res.Graph.Connect(src.Outputs[o], dst.Inputs[i]);
            }
            return res;
        }

        public static void Save(NodeGraph graph, string file) => File.WriteAllText(file, Serialize(graph));
        public static LoadResult Load(string file) => Deserialize(File.ReadAllText(file));
    }
}
