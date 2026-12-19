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
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using J = System.Collections.Generic.Dictionary<string, object>;

namespace Parametrus.GhImport
{
    /// <summary>Result of a conversion: graph text and report.</summary>
    public sealed class ConvertResult
    {
        public string Json;
        public string Report;
        public int Objects, Nodes, Wires, Groups, ClusterDefinitions, ClusterInstances, Placeholders, Problems;
    }

    /// <summary>
    /// Converts a .gh definition into a .prmtrs graph (port of tools/ghimport/gh2parametrus.py).
    /// Clusters become embedded custom components; functions without counterpart become placeholder nodes.
    /// </summary>
    public sealed class Converter
    {
        private static readonly Dictionary<string, (string Id, string Sym)> ChainOps = new Dictionary<string, (string, string)>
        {
            ["Subtraction"] = ("std.math.subtract", "-"), ["Multiplication"] = ("std.math.multiply", "×"), ["Division"] = ("std.math.divide", "÷"),
        };

        private const double SX = 2.2, SY = 1.8;
        private static readonly Guid NS = new Guid("5f1e7c53-0b7e-4a39-9a43-6a0c4e1d2b11");

        private readonly Counter _stats = new Counter(), _placeholders = new Counter(), _approx = new Counter();
        private readonly List<string> _problems = new List<string>();
        private readonly Dictionary<string, string> _canon = new Dictionary<string, string>();

        public static ConvertResult ConvertFile(string input) =>
            new Converter().Convert(File.ReadAllBytes(input), Path.GetFileName(input));

        public ConvertResult Convert(byte[] file, string fileName)
        {
            var objs = GModel.Load(file);
            BuildCanon(objs);
            var defs = new Defs();
            var top = new Ctx(this, "root", defs);
            foreach (var o in objs) ConvertObj(top, o);
            top.Resolve();
            AddGroups(top, objs);
            var g = top.GraphJson(new J { ["description"] = $"Imported from {fileName} with gh2parametrus. Tekla parts are created when \"Run\" is on (default)." });
            g["components"] = defs.List.Select(d => d.Json).ToList();
            var lines = new List<string>
            {
                $"# Import report: {fileName}", "",
                $"- objects read: {_stats["objects"]}", $"- top-level nodes: {top.Nodes.Count}, wires: {top.Wires.Count}, groups: {top.Groups.Count}",
                $"- cluster definitions: {_stats["cluster definitions"]}, cluster instances: {_stats["cluster instances"]}",
                $"- remote nodes: {_stats["remote"]}, output modifiers: {_stats["output modifiers"]}", "",
                "## Placeholders (no Parametrus counterpart)",
            };
            lines.AddRange(_placeholders.MostCommon().Select(kv => $"- {kv.Key}: {kv.Value}"));
            lines.Add("");
            lines.Add("## Approximations (check results)");
            lines.AddRange(_approx.MostCommon().Select(kv => $"- {kv.Key}: {kv.Value}"));
            lines.Add("");
            lines.Add($"## Problems ({_problems.Count})");
            lines.AddRange(_problems.Take(200).Select(p => "- " + p));
            return new ConvertResult
            {
                Json = MiniJson.Write(g),
                Report = string.Join("\n", lines) + "\n",
                Objects = _stats["objects"], Nodes = top.Nodes.Count, Wires = top.Wires.Count, Groups = top.Groups.Count,
                ClusterDefinitions = _stats["cluster definitions"], ClusterInstances = _stats["cluster instances"],
                Placeholders = _placeholders.Total, Problems = _problems.Count,
            };
        }

        // ------------------------------------------------------------ helpers
        private sealed class Counter
        {
            private readonly Dictionary<string, int> _d = new Dictionary<string, int>();
            private readonly List<string> _order = new List<string>();
            public int this[string k] => _d.TryGetValue(k, out var v) ? v : 0;
            public void Add(string k, int n = 1)
            {
                if (!_d.ContainsKey(k)) { _d[k] = 0; _order.Add(k); }
                _d[k] += n;
            }
            public int Total => _d.Values.Sum();
            public IEnumerable<KeyValuePair<string, int>> MostCommon() =>
                _order.Select(k => new KeyValuePair<string, int>(k, _d[k])).OrderByDescending(kv => kv.Value);
        }

        private sealed class ClusterDef
        {
            public J Json;
            public Dictionary<string, int> InOrder, OutOrder;
        }

        private sealed class Defs
        {
            public readonly Dictionary<string, ClusterDef> ByHash = new Dictionary<string, ClusterDef>();
            public readonly Dictionary<string, ClusterDef> ByContent = new Dictionary<string, ClusterDef>();
            public readonly List<ClusterDef> List = new List<ClusterDef>();
        }

        /// <summary>Python-like str() of a value.</summary>
        private static string Str(object v)
        {
            switch (v)
            {
                case null: return "None";
                case bool b: return b ? "True" : "False";
                case double d: return MiniJson.Repr(d);
                case IFormattable f: return f.ToString(null, CultureInfo.InvariantCulture);
            }
            return v.ToString();
        }

        public static string Nid(params object[] parts)
        {
            var name = Encoding.UTF8.GetBytes(string.Join("/", parts.Select(Str)));
            var ns = NS.ToByteArray();
            // to big-endian (RFC 4122 byte order)
            Array.Reverse(ns, 0, 4); Array.Reverse(ns, 4, 2); Array.Reverse(ns, 6, 2);
            byte[] h;
            using (var sha = SHA1.Create()) h = sha.ComputeHash(ns.Concat(name).ToArray());
            h[6] = (byte)((h[6] & 0x0f) | 0x50);
            h[8] = (byte)((h[8] & 0x3f) | 0x80);
            var hex = string.Concat(h.Take(16).Select(b => b.ToString("x2")));
            return $"{hex.Substring(0, 8)}-{hex.Substring(8, 4)}-{hex.Substring(12, 4)}-{hex.Substring(16, 4)}-{hex.Substring(20, 12)}";
        }

        // rounds the binary value (17 digits), not its short text, like the reference script
        private static double PyRound1(double x) =>
            (double)Math.Round(decimal.Parse(x.ToString("G17", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture), 1, MidpointRounding.ToEven);

        private static object Get(Dictionary<string, object> d, string k) => d != null && d.TryGetValue(k, out var v) ? v : null;
        private static bool Truthy(object v) => GModel.Truthy(v);
        private static J D(string t, string v) => new J { ["t"] = t, ["v"] = v };
        private static J One(object item) => new J { ["{0}"] = new List<object> { item } };

        private static double ToDouble(object v)
        {
            switch (v)
            {
                case null: return 0;
                case bool b: return b ? 1 : 0;
                case string s: return double.Parse(s, CultureInfo.InvariantCulture);
            }
            return System.Convert.ToDouble(v, CultureInfo.InvariantCulture);
        }

        private static int? AsInt(object v)
        {
            switch (v)
            {
                case int i: return i;
                case long l: return (int)l;
                case bool b: return b ? 1 : 0;
            }
            return null;
        }

        // ------------------------------------------------------------ values
        private static readonly object Skip = new object();

        private static object ValueJson(Dictionary<string, object> it)
        {
            string Join(object a) => a is double[] d ? string.Join(";", d.Select(MiniJson.Repr))
                : a is int[] i ? string.Join(";", i.Select(x => MiniJson.Repr(x))) : Str(a);
            if (it.ContainsKey("Coordinate")) return D("pt", Join(it["Coordinate"]));
            if (it.ContainsKey("vector")) return D("vec", Join(it["vector"]));
            if (it.ContainsKey("Interval")) return D("iv", Join(it["Interval"]));
            if (it.ContainsKey("boolean")) return D("bool", Truthy(it["boolean"]) ? "1" : "0");
            if (it.ContainsKey("number"))
            {
                var v = it["number"];
                if (v is int || v is long) return D("int", Str(v));
                return D("num", MiniJson.Repr(ToDouble(v)));
            }
            if (it.ContainsKey("string")) return Truthy(Get(it, "null_string")) ? null : D("str", it["string"] as string);
            if (it.ContainsKey("path")) return D("str", Str(it["path"]));
            return Skip;
        }

        private static J PDataJson(List<PBranch> pd)
        {
            if (pd == null || pd.Count == 0) return null;
            var o = new J();
            foreach (var br in pd)
            {
                var path = string.IsNullOrEmpty(br.Path) ? "{0}" : br.Path;
                var vals = new List<object>();
                foreach (var it in br.Items)
                {
                    var v = ValueJson(it);
                    if (v == Skip) continue;
                    vals.Add(v);
                }
                o[path] = vals;
            }
            return o.Values.Any(v => ((List<object>)v).Count > 0) ? o : null;
        }

        private static string Modifier(GParam p)
        {
            var m = new List<string>();
            var map = AsInt(p.Mapping);
            if (map == 1) m.Add("Collapse");
            if (map == 2) m.Add("Separate");
            if (p.Simplify) m.Add("Compact");
            if (p.Reverse) m.Add("Reverse");
            return m.Count > 0 ? string.Join(", ", m) : null;
        }

        // stored as Int32 ARGB, little endian: bytes "bbggrraa"
        private static string Colour(object c) => c is string s && s.Length == 8 ? ("#" + s.Substring(4, 2) + s.Substring(2, 2) + s.Substring(0, 2)).ToUpperInvariant() : "#5B8DEF";

        // ------------------------------------------------------------ graph context
        private sealed class Ctx
        {
            private readonly Converter _cv;
            public readonly string Key;
            public readonly Defs Defs;
            public readonly List<J> Nodes = new List<J>();
            public readonly Dictionary<string, J> ById = new Dictionary<string, J>();
            public readonly List<J> Wires = new List<J>();
            public readonly Dictionary<string, (string node, int idx)> Src = new Dictionary<string, (string, int)>();
            private readonly List<(string s, string n, int i)> _pending = new List<(string, string, int)>();
            public readonly Dictionary<string, List<string>> Members = new Dictionary<string, List<string>>();
            public readonly List<J> Groups = new List<J>();

            public Ctx(Converter cv, string key, Defs defs) { _cv = cv; Key = key; Defs = defs; }

            public string Node(GObj o, string type, string suffix = "", string label = null, double dx = 0, double dy = 0,
                               IEnumerable<KeyValuePair<string, object>> state = null, int? inputCount = null, int collapse = 0)
            {
                var p = o.Pivot != null && o.Pivot.Length >= 2 ? o.Pivot : new double[] { 0, 0 };
                var n = new J
                {
                    ["id"] = Nid(Key, o.Guid, suffix), ["type"] = type,
                    ["x"] = PyRound1(p[0] * SX + dx), ["y"] = PyRound1(p[1] * SY + dy),
                };
                var lab = label ?? o.Nick;
                if (!string.IsNullOrEmpty(lab) && (label != null || lab != o.Type)) n["label"] = lab;
                if (o.Locked) n["enabled"] = false;
                if (Truthy(Get(o.Items, "Hidden"))) n["preview"] = false;   // preview switched off in the original
                if (state != null)
                {
                    var st = new J();
                    foreach (var kv in state) st[kv.Key] = Str(kv.Value);
                    if (st.Count > 0) n["state"] = st;
                }
                if (inputCount != null) n["inputCount"] = inputCount.Value;
                if (collapse > 0) n["collapse"] = collapse;   // editor display size: 1 = compact (symbol and name)
                n["inputs"] = new List<J>();
                var id = (string)n["id"];
                Nodes.Add(n);
                ById[id] = n;
                var mk = o.Guid ?? "";
                if (!Members.TryGetValue(mk, out var l)) Members[mk] = l = new List<string>();
                l.Add(id);
                return id;
            }

            public J Inp(string nodeId, int idx)
            {
                var ins = (List<J>)ById[nodeId]["inputs"];
                while (ins.Count <= idx) ins.Add(new J());
                return ins[idx];
            }

            public void SetData(string nodeId, int idx, J data) { if (data != null) Inp(nodeId, idx)["data"] = data; }
            public void SetMod(string nodeId, int idx, string mod) { if (mod != null) Inp(nodeId, idx)["modifier"] = mod; }
            public void Wire(string a, int ao, string b, int bi) =>
                Wires.Add(new J { ["from"] = a, ["output"] = ao, ["to"] = b, ["input"] = bi });

            private List<(string n, int i)> ValueChain(GParam p, string tag)
            {
                var chain = new List<(string, int)>();
                var anchor = new GObj { Guid = p.Guid, Pivot = p.Pivot };
                if (p.Invert)
                {
                    var m = Node(anchor, "std.logic.not", tag + "inv", "Invert", tag == "in" ? -90 : 90);
                    chain.Add((m, 0));
                    _cv._stats.Add("inverted boolean params");
                }
                return chain;
            }

            public void ConnectParam(GParam p, List<(string n, int i)> targets)
            {
                var chain = ValueChain(p, "in");
                if (chain.Count > 0)
                {
                    for (int k = 0; k + 1 < chain.Count; k++) Wire(chain[k].n, 0, chain[k + 1].n, chain[k + 1].i);
                    foreach (var (n, i) in targets) Wire(chain[chain.Count - 1].n, 0, n, i);
                    targets = new List<(string, int)> { chain[0] };
                }
                foreach (var (n, i) in targets)
                {
                    SetMod(n, i, Modifier(p));
                    if (!string.IsNullOrEmpty(p.Expr)) { Inp(n, i)["expression"] = p.Expr; _cv._stats.Add("param expressions"); }
                    if (p.Sources.Count > 0 && (p.WireDisplay == 1 || p.WireDisplay == 2)) Inp(n, i)["wires"] = p.WireDisplay == 2 ? "hidden" : "faint";
                    if (p.Sources.Count > 0)
                        foreach (var s in p.Sources) _pending.Add((s, n, i));
                    else SetData(n, i, PDataJson(p.PData));
                }
            }

            public void ConnectParam(GParam p, string n, int i) => ConnectParam(p, new List<(string, int)> { (n, i) });

            public void Output(GObj o, GParam p, string n, int idx)
            {
                // output flags become the modifier of the node output (same order: mapping, simplify, reverse)
                var cur = (n, idx);
                foreach (var (m, mi) in ValueChain(p, "out"))
                {
                    Wire(cur.Item1, cur.Item2, m, mi);
                    cur = (m, 0);
                }
                var mod = Modifier(p);
                if (mod != null || !string.IsNullOrEmpty(p.Expr))
                {
                    var nd = ById[cur.Item1];
                    if (!(nd.TryGetValue("outputs", out var ol) && ol is List<J> outs)) nd["outputs"] = outs = new List<J>();
                    while (outs.Count <= cur.Item2) outs.Add(new J());
                    if (mod != null) { outs[cur.Item2]["modifier"] = mod; _cv._stats.Add("output modifiers"); }
                    if (!string.IsNullOrEmpty(p.Expr)) { outs[cur.Item2]["expression"] = p.Expr; _cv._stats.Add("param expressions"); }
                }
                Src[p.Guid ?? ""] = cur;
            }

            public void Resolve()
            {
                foreach (var (s, n, i) in _pending)
                {
                    if (s != null && Src.TryGetValue(s, out var a)) Wire(a.node, a.idx, n, i);
                    else _cv._problems.Add($"{Key}: source {Str(s)} not found (wire dropped)");
                }
            }

            public J GraphJson(J meta = null)
            {
                var g = new J { ["format"] = "parametrus-graph", ["version"] = 1, ["meta"] = meta ?? new J(), ["nodes"] = Nodes, ["wires"] = Wires };
                if (Groups.Count > 0) g["groups"] = Groups;
                return g;
            }
        }

        // ------------------------------------------------------------ mapping table
        private static int?[] I(int n) => Enumerable.Range(0, n).Select(x => (int?)x).ToArray();
        private static int?[] L(params int?[] a) => a;

        internal static readonly Dictionary<string, (string type, int?[] ins, int?[] outs)> Spec = new Dictionary<string, (string, int?[], int?[])>
        {
            // math
            ["Subtraction"] = ("std.math.subtract", I(2), I(1)),
            ["Multiplication"] = ("std.math.multiply", I(2), I(1)),
            ["Division"] = ("std.math.divide", I(2), I(1)),
            ["Negative"] = ("std.math.negate", I(1), I(1)),
            ["Absolute"] = ("std.math.abs", I(1), I(1)),
            ["Modulus"] = ("std.math.modulo", I(2), I(1)),
            ["Radians"] = ("std.math.toradians", I(1), I(1)),
            ["Tangent"] = ("std.math.tan", I(1), I(1)),
            ["Mass Addition"] = ("std.math.total", I(1), I(2)),
            ["Round To Decimal Place"] = ("std.math.rounddecimals", I(3), I(2)),
            ["Series"] = ("std.math.sequence", I(3), I(1)),
            ["Range"] = ("std.math.dividedomain", I(2), I(1)),
            ["Construct Domain"] = ("std.math.domain", I(2), I(1)),
            ["Deconstruct Domain"] = ("std.math.domainbounds", I(1), I(2)),
            ["Bounds"] = ("std.math.statistics", I(1), L(6)),
            // logic
            ["Equality"] = ("std.logic.compare", I(2), L(0, 1)),
            ["Larger Than"] = ("std.logic.compare", I(2), L(2, 4)),
            ["Smaller Than"] = ("std.logic.compare", I(2), L(3, 5)),
            ["Gate And"] = ("std.logic.and", I(2), I(1)),
            ["Gate Or"] = ("std.logic.or", I(2), I(1)),
            ["Gate Not"] = ("std.logic.not", I(1), I(1)),
            ["Null Item"] = ("std.logic.nullcheck", I(1), I(3)),
            ["Dispatch"] = ("std.list.filter", I(2), I(2)),
            ["Tree Branch"] = ("std.tree.getbranch", I(2), I(1)),
            ["Data Dam"] = ("core.param.data", I(1), I(1)),
            ["Cull Pattern"] = ("std.list.filter", I(2), L(0)),
            // lists
            ["List Length"] = ("std.list.count", I(1), I(1)),
            ["Split List"] = ("std.list.splitat", I(2), I(2)),
            ["Sort List"] = ("std.list.sortitems", I(2), I(2)),
            ["Cull Index"] = ("std.list.removeat", I(3), L(0)),
            ["Item Index"] = ("std.list.indexof", I(2), L(1)),
            ["Member Index"] = ("std.list.indexof", I(2), L(0, null)),
            ["Replace Items"] = ("std.list.replaceat", I(4), I(1)),
            ["Insert Items"] = ("std.list.insertat", L(0, 1, 2, null), I(1)),
            ["Partition List"] = ("std.list.chunk", I(2), I(1)),
            ["Repeat Data"] = ("std.list.repeatto", I(2), I(1)),
            ["Duplicate Data"] = ("std.list.repeateach", I(3), I(1)),
            ["Remove List Ends"] = ("std.list.firstlast", I(1), L(2)),
            ["First/Last"] = ("std.list.firstlast", I(1), I(2)),
            ["Replace Nulls"] = ("std.list.replacenulls", I(2), I(2)),
            ["Replace Members"] = ("std.list.replacevalues", I(3), I(1)),
            ["Delete Consecutive"] = ("std.list.removeconsecutive", I(2), I(2)),
            ["Create Set"] = ("std.set.distinct", I(1), I(2)),
            ["Set Union"] = ("std.set.union", I(2), I(1)),
            ["Cull Duplicates"] = ("std.geo.uniquepoints", I(2), L(0, 1, null)),
            ["Sort Duplicate Points"] = ("std.geo.uniquepoints", L(0), I(2)),
            // trees
            ["Trim Tree"] = ("std.tree.droplast", I(2), I(1)),
            ["Flatten Tree"] = ("std.tree.collapse", I(2), I(1)),
            ["Graft Tree"] = ("std.tree.separate", I(1), I(1)),
            ["Simplify Tree"] = ("std.tree.stripprefix", L(0, 1), I(1)),
            ["Unflatten Tree"] = ("std.tree.reshape", I(2), I(1)),
            ["Flip Matrix"] = ("std.tree.transpose", I(1), I(1)),
            ["Flip Last"] = ("std.tree.swaplast", I(1), I(1)),
            ["Split Tree"] = ("std.tree.filterpaths", I(2), I(2)),
            ["Tree Statistics"] = ("std.tree.structure", I(1), I(3)),
            ["Shift Paths"] = ("std.tree.droplevels", I(2), I(1)),
            ["Renumber Paths"] = ("std.tree.renumber", I(1), I(1)),
            ["Replace Paths"] = ("std.tree.replacepaths", I(3), I(1)),
            ["Construct Path"] = ("std.tree.makepath", I(1), I(1)),
            ["Deconstruct Path"] = ("std.tree.pathindices", I(1), I(1)),
            // text
            ["Text Split"] = ("std.text.split", I(2), I(1)),
            ["Text Length"] = ("std.text.info", I(1), L(0)),
            ["Text Join"] = ("std.text.join", I(2), I(1)),
            ["Replace Text"] = ("std.text.replace", I(3), I(1)),
            ["Match Text"] = ("std.text.matches", I(4), I(1)),
            // geometry
            ["Move"] = ("std.geo.move", I(2), L(0, null)),
            ["Dot Product"] = ("std.geo.vectorops", L(0, 1, null), L(2)),
            ["Curve Middle"] = ("std.geo.lineprops", I(1), L(4)),
            ["End Points"] = ("std.geo.lineprops", I(1), I(2)),
            ["Length"] = ("std.geo.lineprops", I(1), L(3)),
            ["Unit Vector"] = ("std.geo.vectorops", I(1), L(0)),
            ["Vector Length"] = ("std.geo.vectorops", I(1), L(1)),
            ["Vector 2Pt"] = ("std.geo.vectorbetween", I(3), I(2)),
            ["Vector XYZ"] = ("std.geo.vectorxyz", I(3), I(2)),
            ["Deconstruct Vector"] = ("std.geo.pointcoords", I(1), I(3)),
            ["PolyLine"] = ("std.geo.polyline", I(2), L(0)),
            ["Explode"] = ("std.geo.polylineparts", L(0, null), L(1, 0)),
            ["Curve | Curve"] = ("std.geo.curveintersect", I(2), I(3)),
            // clusters without embedded document (only known by name)
            ["Divide Distance Sequence"] = ("std.geo.dividedistances", I(3), I(1)),
            ["Sort Duplicate Curves"] = ("std.geo.uniquecurves", I(1), I(2)),
            ["removeDuplicateLines"] = ("std.geo.uniquecurves", I(2), I(1)),
            ["Shatter"] = ("std.geo.splitatparams", I(2), I(1)),
            ["Flip Curve"] = ("std.geo.flipline", I(2), I(2)),
            ["Extend Curve"] = ("std.geo.extendline", L(0, null, 1, 2), I(1)),
            // tekla
            ["Part Attributes"] = ("tekla.part.attributes", I(7), I(1)),
            ["Position"] = ("tekla.part.positionsettings", I(6), I(1)),
            // standard components (ids from Standard-Components.gh)
            ["Construct Point"] = ("std.geo.pointxyz", I(3), I(1)),
            ["Distance"] = ("std.geo.distance", I(2), I(1)),
            ["Curve Closest Point"] = ("std.geo.closestpoint", I(2), L(0, null, 2)),
            ["Divide Curve"] = ("std.geo.dividecount", L(0, 1, null), L(0, null, null)),
            ["Line SDL"] = ("std.geo.linedir", I(3), I(1)),
            ["Line | Line"] = ("std.geo.lineline", I(2), L(null, null, 0, 1)),
            ["Construct Plane"] = ("std.geo.planeaxes", I(3), I(1)),
            ["Deconstruct Plane"] = ("std.geo.planeprops", I(1), I(4)),
            ["Amplitude"] = ("std.geo.scalevector", I(2), I(1)),
            ["Reverse List"] = ("std.list.reverseorder", I(1), I(1)),
            ["Shift List"] = ("std.list.rotate", I(3), I(1)),
            ["Gate Xor"] = ("std.logic.xor", I(2), I(1)),
            ["Minimum"] = ("std.math.minimum", I(2), I(1)),
            ["Maximum"] = ("std.math.maximum", I(2), I(1)),
            ["Sine"] = ("std.math.sin", I(1), I(1)),
            ["Cosine"] = ("std.math.cos", I(1), I(1)),
            ["Square Root"] = ("std.math.sqrt", I(1), I(1)),
            ["Power"] = ("std.math.power", I(2), I(1)),
            ["Random"] = ("std.math.random", I(3), I(1)),
            ["Remap Numbers"] = ("std.math.mapvalue", I(3), L(0, null)),
            ["Integer Division"] = ("std.math.integerdivide", I(2), I(1)),
            ["Degrees"] = ("std.math.todegrees", I(1), I(1)),
            ["Pi"] = ("std.math.constant", I(1), L(0)),
            ["Set Intersection"] = ("std.set.intersection", I(2), I(1)),
            ["Set Difference"] = ("std.set.difference", I(2), I(1)),
            ["Set Difference (S)"] = ("std.set.symdifference", I(2), I(1)),
            ["Text Fragment"] = ("std.text.substring", I(3), I(1)),
            ["Tree Item"] = ("std.tree.itemat", I(4), I(1)),
        };

        private static readonly HashSet<string> Docless = new HashSet<string> { "Divide Distance Sequence" };
        private static readonly HashSet<string> Approx = new HashSet<string>
            { "Stack Trees", "Sort Duplicate Curves", "Sort Duplicate Points", "Cull Duplicates", "Divide Distance Sequence", "Insert Items", "Dot Product", "Flip Last" };

        internal static readonly Dictionary<string, string> VarIn = new Dictionary<string, string>
        {
            ["Merge"] = "std.tree.combine", ["Easy Merge"] = "std.tree.combine",
            ["Concatenate"] = "std.text.combine", ["Stream Filter"] = "std.flow.pickstream",
            ["Pick'n'Choose"] = "std.flow.pickpattern", ["Weave"] = "std.list.interleave",
            ["Entwine"] = "std.tree.branchesbyinput", ["Stack Trees"] = "std.tree.branchesbyinput",
        };
        internal static readonly Dictionary<string, string> VarOut = new Dictionary<string, string>
            { ["Stream Gate"] = "std.flow.routestream", ["Sift Pattern"] = "std.list.sift", ["Explode Tree"] = "std.tree.branchoutputs", ["Unweave"] = "std.list.deinterleave" };

        private static readonly Dictionary<string, string> Params = new Dictionary<string, string>
        {
            ["Number"] = "core.param.number", ["Integer"] = "core.param.integer", ["Text"] = "core.param.text",
            ["Boolean"] = "core.param.boolean", ["Point"] = "core.param.point", ["Vector"] = "core.param.vector",
            ["Data"] = "core.param.data", ["Relay"] = "core.param.data", ["Tree"] = "core.param.data",
            ["Geometry"] = "core.param.data", ["Line"] = "core.param.data", ["Domain"] = "core.param.interval",
        };

        private static IEnumerable<KeyValuePair<string, object>> S(params (string k, object v)[] kv) =>
            kv.Select(x => new KeyValuePair<string, object>(x.k, x.v));

        // ------------------------------------------------------------ converters
        // quick switch of the Tekla Position component ("Left, Top"): Plane and Depth when the input has no wire and no stored value
        internal static readonly Dictionary<string, string> SwitchPlane = new Dictionary<string, string> { ["Left"] = "LEFT", ["Center"] = "MIDDLE", ["Right"] = "RIGHT" };
        internal static readonly Dictionary<string, string> SwitchDepth = new Dictionary<string, string> { ["Top"] = "FRONT", ["Mid"] = "MIDDLE", ["Bottom"] = "BEHIND" };

        private static void TeklaPositionSwitch(Ctx ctx, GObj o, string n)
        {
            var sw = ((o.Items.TryGetValue("Position", out var v) ? v as string : null) ?? "").Split(',').Select(x => x.Trim()).ToArray();
            if (sw.Length != 2) return;
            foreach (var (k, table, val) in new[] { (0, SwitchPlane, sw[0]), (4, SwitchDepth, sw[1]) })
            {
                var p = k < o.Inputs.Count ? o.Inputs[k] : null;
                if (p != null && p.Sources.Count == 0 && PDataJson(p.PData) == null && table.TryGetValue(val, out var e))
                    ctx.SetData(n, k, new J { ["{0}"] = new List<object> { new J { ["t"] = "str", ["v"] = e } } });
            }
        }

        private string Generic(Ctx ctx, GObj o, string type, int?[] ins, int?[] outs,
                               IEnumerable<KeyValuePair<string, object>> state = null, int? inputCount = null)
        {
            var n = ctx.Node(o, type, state: state, inputCount: inputCount);
            for (int k = 0; k < o.Inputs.Count; k++)
            {
                var p = o.Inputs[k];
                if (k < ins.Length && ins[k] != null) ctx.ConnectParam(p, n, ins[k].Value);
                else if (p.Sources.Count > 0) _problems.Add($"{o.Type} \"{o.Nick}\": input {p.Name} has no Parametrus counterpart (wire dropped)");
            }
            for (int k = 0; k < o.Outputs.Count; k++)
                if (k < outs.Length && outs[k] != null) ctx.Output(o, o.Outputs[k], n, outs[k].Value);
            return n;
        }

        private string Placeholder(Ctx ctx, GObj o)
        {
            _placeholders.Add(o.Type ?? "None");
            var ins = o.Self == null ? o.Inputs.Select(p => Str(p.Name)) : new[] { "In" };
            var outs = o.Self == null ? o.Outputs.Select(p => Str(p.Name)) : new[] { "Out" };
            var n = ctx.Node(o, "core.import.placeholder", label: !string.IsNullOrEmpty(o.Nick) ? o.Nick : o.Type,
                             state: S(("original", o.Type), ("inputs", string.Join("|", ins)), ("outputs", string.Join("|", outs)))
                                    .Concat(o.CGuid != null ? S(("id", o.CGuid)) : S()));
            if (o.Self != null)
            {
                ctx.ConnectParam(o.Self, n, 0);
                ctx.Src[o.Self.Guid ?? ""] = (n, 0);
            }
            else
            {
                for (int k = 0; k < o.Inputs.Count; k++) ctx.ConnectParam(o.Inputs[k], n, k);
                for (int k = 0; k < o.Outputs.Count; k++) ctx.Output(o, o.Outputs[k], n, k);
            }
            return n;
        }

        /// <summary>Text box size fitted to its content (Consolas 11: ~6.1 px per character, 13 px per line); viewers keep their size.</summary>
        private static (string, string) PanelSize(string text, bool connected, double[] bounds)
        {
            double w, h;
            if (!string.IsNullOrEmpty(text) && !connected)
            {
                var lines = text.Split('\n');
                w = lines.Max(l => l.Length) * 6.1 + 18;
                h = lines.Length * 13 + 8;
            }
            else if (bounds != null && bounds.Length >= 4) { w = bounds[2]; h = bounds[3]; }
            else { w = 140; h = 80; }
            string R(double v, double lo, double hi) => ((int)Math.Round(Math.Min(hi, Math.Max(lo, v)), MidpointRounding.ToEven)).ToString(CultureInfo.InvariantCulture);
            return (R(w, 80, 400), R(h, 22, 300));
        }

        private void ConvFloating(Ctx ctx, GObj o)
        {
            var t = o.Type;
            var sp = o.Self;
            if (t == "Panel")
            {
                o.Chunks.TryGetValue("PanelProperties", out var pp);
                var text = ((Get(o.Items, "UserText") as string) ?? "").Replace("\r\n", "\n");
                var (bw, bh) = PanelSize(text, sp.Sources.Count > 0, o.Bounds);
                var n = ctx.Node(o, "core.input.textbox", state: S(("text", text), ("multiline", Truthy(Get(pp, "Multiline")) ? "1" : "0"), ("w", bw), ("h", bh)));
                ctx.ConnectParam(sp, n, 0);
                ctx.Src[sp.Guid ?? ""] = (n, 0);
                return;
            }
            if (t == "Number Slider")
            {
                o.Chunks.TryGetValue("Slider", out var s);
                var n = ctx.Node(o, "core.input.slider", state: S(("min", MiniJson.Repr(ToDouble(Get(s, "Min") ?? 0))), ("max", MiniJson.Repr(ToDouble(Get(s, "Max") ?? 1))),
                                                                ("decimals", Get(s, "Digits") ?? 0), ("value", MiniJson.Repr(ToDouble(Get(s, "Value") ?? 0)))));
                ctx.Output(o, sp, n, 0);
                return;
            }
            if (t == "Boolean Toggle")
            {
                var n = ctx.Node(o, "core.input.toggle", state: S(("value", Truthy(Get(o.Items, "ToggleValue")) ? "1" : "0")));
                ctx.Output(o, sp, n, 0);
                return;
            }
            if (t == "Value List" || t == "Direction-List" || t == "Auto Value List")
            {
                var lines = new List<string>();
                int sel = 0, k = 0;
                foreach (var c in o.Cont.Sub("ListItem"))
                {
                    var li = c.Map();
                    var e = Str(Get(li, "Expression") ?? "");
                    if (e.Length >= 2 && e[0] == '"' && e[e.Length - 1] == '"') e = e.Substring(1, e.Length - 2);
                    lines.Add($"{(li.ContainsKey("Name") ? Str(li["Name"]) : e)}={e}");
                    if (Truthy(Get(li, "Selected"))) sel = k;
                    k++;
                }
                var n = ctx.Node(o, "core.input.valuepicker", state: S(("items", string.Join("\n", lines)), ("selected", sel)));
                ctx.Output(o, sp, n, 0);
                return;
            }
            if (t == "Remote Sender")
            {
                var n = ctx.Node(o, "core.remote.sender", state: S(("key", string.IsNullOrEmpty(o.Nick) ? "A" : o.Nick), ("auto", "0")), collapse: 1);
                ctx.ConnectParam(sp, n, 0);
                ctx.Src[sp.Guid ?? ""] = (n, 0);
                _stats.Add("remote");
                return;
            }
            if (t == "Remote Receiver")
            {
                var n = ctx.Node(o, "core.remote.receiver", state: S(("key", string.IsNullOrEmpty(o.Nick) ? "A" : o.Nick), ("auto", "0")), collapse: 1);
                ctx.Output(o, sp, n, 0);
                _stats.Add("remote");
                return;
            }
            if (t == "Tekla Point")
            {
                var n = ctx.Node(o, "core.param.point", collapse: 1);
                var pts = o.Items.Keys.Where(k => k.StartsWith("TeklaPoints[", StringComparison.Ordinal)).OrderBy(k => k, StringComparer.Ordinal)
                    .Select(k => (object)new J { ["t"] = "pt", ["v"] = o.Items[k] }).ToList();
                ctx.SetData(n, 0, pts.Count > 0 ? new J { ["{0}"] = pts } : null);
                if (sp.Sources.Count > 0) ctx.ConnectParam(sp.WithoutData(), n, 0);
                ctx.Src[sp.Guid ?? ""] = (n, 0);
                return;
            }
            if (t == "Path Mapper")
            {
                var lx = o.Cont.First("lexers");
                var it = lx != null ? lx.Map() : new Dictionary<string, object>();
                int cnt = AsInt(Get(it, "lexer_count")) ?? 1;
                var srcs = Enumerable.Range(0, cnt).Select(k => (it.TryGetValue($"source[{k}]", out var v) ? v : Get(it, "source")) as string).ToList();
                var tgts = Enumerable.Range(0, cnt).Select(k => (it.TryGetValue($"target[{k}]", out var v) ? v : Get(it, "target")) as string).ToList();
                var n = ctx.Node(o, "std.tree.mappaths");
                ctx.ById[n]["preview"] = false;   // no geometry of its own (like the original)
                ctx.ConnectParam(sp, n, 0);
                ctx.SetData(n, 1, new J { ["{0}"] = srcs.Select(s => (object)D("str", string.IsNullOrEmpty(s) ? "{A}" : s)).ToList() });
                ctx.SetData(n, 2, new J { ["{0}"] = tgts.Select(s => (object)D("str", string.IsNullOrEmpty(s) ? "{A}" : s)).ToList() });
                ctx.Src[sp.Guid ?? ""] = (n, 0);
                _stats.Add("mapped");
                return;
            }
            if (t == "Relative Differences")
            {
                // the result starts with a zero (same count as the input)
                var n = Generic(ctx, o, "std.math.differences", I(1), I(1));
                ctx.SetData(n, 1, One(D("bool", "1")));
                return;
            }
            if (t != null && Params.TryGetValue(t, out var pt))
            {
                var n = ctx.Node(o, pt, collapse: 1);   // primitive params: compact
                ctx.ConnectParam(sp, n, 0);
                ctx.Src[sp.Guid ?? ""] = (n, 0);
                _stats.Add("params");
                return;
            }
            Placeholder(ctx, o);
        }

        private static string ScriptText(GObj o)
        {
            foreach (var ch in o.Chunks.Values)
            {
                if (Get(ch, "Text") is string v)
                {
                    try { return Encoding.UTF8.GetString(System.Convert.FromBase64String(v)); }
                    catch (FormatException) { return v; }
                }
            }
            return "";
        }

        private void ConvComponent(Ctx ctx, GObj o)
        {
            var t = o.Type ?? "";
            var ins = o.Inputs;
            var outs = o.Outputs;
            _stats.Add("mapped");
            if (Spec.TryGetValue(t, out var spec) && !(ChainOps.ContainsKey(t) && ins.Count > 2))
            {
                if (Approx.Contains(t)) _approx.Add(t);
                var gn = Generic(ctx, o, spec.type, spec.ins, spec.outs);
                if (t == "Position") TeklaPositionSwitch(ctx, o, gn);
                return;
            }
            if (VarIn.TryGetValue(t, out var vin))
            {
                if (Approx.Contains(t)) _approx.Add(t);
                Generic(ctx, o, vin, I(ins.Count), I(outs.Count), inputCount: ins.Count);
                return;
            }
            if (VarOut.TryGetValue(t, out var vout))
            {
                Generic(ctx, o, vout, I(ins.Count), I(outs.Count), state: S(("outputs", outs.Count)));
                return;
            }
            if (t == "C# Script" && ScriptText(o).Contains("sum + value > MaxLen"))
            {
                // known script: groups values by a maximum running sum
                _approx.Add("C# Script (Group By Max Sum)");
                Generic(ctx, o, "std.list.groupbysum",
                        ins.Select(p => p.Name == "L" ? 0 : p.Name == "MaxLen" ? (int?)1 : null).ToArray(),
                        outs.Select(p => p.Name == "out" ? null : (int?)0).ToArray());
                return;
            }
            if (t == "Relative Differences")
            {
                var n = Generic(ctx, o, "std.math.differences", I(1), I(1));
                ctx.SetData(n, 1, One(D("bool", "1")));
                return;
            }
            if (t == "Null Placeholder")
            {
                var n = ctx.Node(o, "core.param.data", collapse: 1);
                ctx.SetData(n, 0, new J { ["{0}"] = new List<object> { null } });
                ctx.Output(o, outs[0], n, 0);
                return;
            }
            if (t == "Addition" || (ChainOps.ContainsKey(t) && ins.Count > 2))
            {
                // GH's operators take any number of inputs: chain binary nodes left to right ((A op B) op C) ...
                var (id, sym) = t == "Addition" ? ("std.math.add", "+") : ChainOps[t];
                var sfx = id.Substring(id.LastIndexOf('.') + 1, 3);
                string prev = null;
                for (int k = 1; k < ins.Count; k++)
                {
                    var n = ctx.Node(o, id, sfx + k, k == ins.Count - 1 ? o.Nick : sym, (k - 1) * 170);
                    if (prev == null) ctx.ConnectParam(ins[0], n, 0);
                    else ctx.Wire(prev, 0, n, 0);
                    ctx.ConnectParam(ins[k], n, 1);
                    prev = n;
                }
                ctx.Output(o, outs[0], prev, 0);
                return;
            }
            if (t == "Expression")
            {
                var e = Get(o.Items, "Expression") as string ?? "x";
                var m = Regex.Match(e, "^\\s*Contains\\(\\s*x\\s*,\\s*\"(.*)\"\\s*\\)\\s*\\z");
                if (m.Success)
                {
                    var n1 = ctx.Node(o, "std.text.info");
                    ctx.ConnectParam(ins[0], n1, 0);
                    ctx.SetData(n1, 1, One(D("str", m.Groups[1].Value)));
                    ctx.Output(o, outs[0], n1, 1);
                    return;
                }
                var n = ctx.Node(o, "std.math.formula", label: o.Nick != "Expression" ? o.Nick : e, inputCount: Math.Max(3, 1 + ins.Count));
                ctx.SetData(n, 0, One(D("str", e)));
                for (int k = 0; k < ins.Count; k++) ctx.ConnectParam(ins[k], n, k + 1);
                ctx.Output(o, outs[0], n, 0);
                return;
            }
            if (t == "List Item")
            {
                // extra outputs are named by their offset: 'Item -1', 'Item +1', 'Item +2' ...
                int Offset(GParam q)
                {
                    var mm = Regex.Match(q.Name ?? "", "([+-]\\s*\\d+)\\s*$");
                    return mm.Success ? int.Parse(mm.Groups[1].Value.Replace(" ", ""), CultureInfo.InvariantCulture) : 0;
                }
                var n = ctx.Node(o, "std.list.getitem");
                var targets = new Dictionary<int, List<(string, int)>>
                {
                    [0] = new List<(string, int)> { (n, 0) }, [1] = new List<(string, int)> { (n, 1) }, [2] = new List<(string, int)> { (n, 2) },
                };
                GParam main = null;
                for (int k = 0; k < outs.Count; k++)
                {
                    var q = outs[k];
                    int d = Offset(q);
                    if (d == 0 && main == null) { main = q; continue; }
                    var sign = d > 0 ? "+" : "-";
                    var a = ctx.Node(o, "std.math.add", "idx" + k, $"Index {sign}{Math.Abs(d)}", -200, 140 * k);
                    ctx.SetData(a, 1, One(D("int", d.ToString(CultureInfo.InvariantCulture))));
                    var g = ctx.Node(o, "std.list.getitem", "get" + k, $"Item {sign}{Math.Abs(d)}", 0, 140 * k);
                    ctx.Wire(a, 0, g, 1);
                    targets[0].Add((g, 0)); targets[1].Add((a, 0)); targets[2].Add((g, 2));
                    ctx.Output(o, q, g, 0);
                }
                for (int k = 0; k < ins.Count; k++) ctx.ConnectParam(ins[k], targets[k]);
                ctx.Output(o, main ?? outs[0], n, 0);
                return;
            }
            if (t == "Clean Tree")
            {
                var names = new Dictionary<string, int> { ["Tree"] = 0, ["Remove Nulls"] = 1, ["Remove Empty"] = 2 };
                var n = ctx.Node(o, "std.tree.removeempty");
                foreach (var p in ins)
                {
                    if (p.Name != null && names.TryGetValue(p.Name, out var pi)) ctx.ConnectParam(p, n, pi);
                    else if (p.Sources.Count > 0) _approx.Add("Clean Tree (Remove Invalid)");
                }
                ctx.Output(o, outs[0], n, 0);
                return;
            }
            if (t == "Round")
            {
                var modes = new[] { "Nearest", "Down", "Up" };
                var labels = new[] { "Nearest", "Floor", "Ceiling" };
                for (int k = 0; k < 3; k++)
                {
                    var n = ctx.Node(o, "std.math.round", modes[k], labels[k], 0, 120 * k);
                    ctx.SetData(n, 2, One(D("str", modes[k])));
                    ctx.ConnectParam(ins[0], n, 0);
                    ctx.Output(o, outs[k], n, 0);
                }
                return;
            }
            if (t == "Unit Z")
            {
                var n = ctx.Node(o, "std.geo.vectorxyz");
                ctx.SetData(n, 0, One(D("num", "0.0")));
                ctx.SetData(n, 1, One(D("num", "0.0")));
                ctx.ConnectParam(ins[0], n, 2);
                if (ins[0].Sources.Count == 0 && (ins[0].PData == null || ins[0].PData.Count == 0))
                    ctx.SetData(n, 2, One(D("num", "1.0")));
                ctx.Output(o, outs[0], n, 0);
                return;
            }
            if (t == "Reverse")
            {
                var n = ctx.Node(o, "std.math.multiply");
                ctx.ConnectParam(ins[0], n, 0);
                ctx.SetData(n, 1, One(D("num", "-1.0")));
                ctx.Output(o, outs[0], n, 0);
                return;
            }
            if (t == "Rotate" && o.CGuid == "b6d7ba20-cf74-4191-a756-2216a36e30a7")   // the vector one (geometry rotation has another id)
            {
                var n = ctx.Node(o, "std.geo.rotate");
                var d = ctx.Node(o, "std.math.todegrees", "deg", "rad → °", -200, 80);
                ctx.Wire(d, 0, n, 1);
                ctx.ConnectParam(ins[0], n, 0);
                ctx.ConnectParam(ins[1], n, 2);
                ctx.ConnectParam(ins[2], d, 0);
                ctx.Output(o, outs[0], n, 0);
                return;
            }
            if (t == "Line" && ins.Count == 2)
            {
                Generic(ctx, o, "std.geo.line", I(2), I(1));
                return;
            }
            if ((t == "Beam" || t == "Column") && ins.Count >= 4 && ins[0].Name == "Curve")   // steel or concrete; a column becomes a beam along the curve
            {
                var n = ctx.Node(o, "tekla.model.beamfromline");
                for (int k = 0; k < 4; k++) ctx.ConnectParam(ins[k], n, k);
                foreach (var k in new[] { 4, 5 })
                    if (k < ins.Count && ins[k].Sources.Count > 0) _approx.Add(t + " (Numbering/Deforming)");
                if (t == "Column") _approx.Add("Column (created as beam)");
                ctx.Output(o, outs[0], n, 0);
                return;
            }
            if (t == "Beam 2Pt" && ins.Count >= 5)
            {
                var n = ctx.Node(o, "tekla.model.beamfromline");
                var l = ctx.Node(o, "std.geo.line", "axis", "Axis", -200, 0);
                ctx.Wire(l, 0, n, 0);
                ctx.ConnectParam(ins[0], l, 0);
                ctx.ConnectParam(ins[1], l, 1);
                for (int k = 2; k < 5; k++) ctx.ConnectParam(ins[k], n, k - 1);
                foreach (var k in new[] { 5, 6 })
                    if (k < ins.Count && ins[k].Sources.Count > 0) _approx.Add(t + " (Numbering/Deforming)");
                ctx.Output(o, outs[0], n, 0);
                return;
            }
            if (t == "Cluster" && o.Cluster != null)
            {
                if (RestoreNode(ctx, o)) return;
                ConvCluster(ctx, o);
                return;
            }
            _stats.Add("mapped", -1);
            Placeholder(ctx, o);
        }

        /// <summary>Marker JSON of a node that an export wrote as placeholder cluster (panel text "parametrus-node:{...}"), else null.</summary>
        internal static string PlaceholderJson(GObj o)
        {
            const string marker = "parametrus-node:";
            foreach (var io in o.Cluster ?? new List<GObj>())
            {
                if (io.Type != "Panel" || !(Get(io.Items, "UserText") is string text)) continue;
                text = text.Replace("\r\n", "\n");
                if (!text.StartsWith(marker, StringComparison.Ordinal)) continue;
                var end = text.IndexOf('\n');
                return end < 0 ? text.Substring(marker.Length) : text.Substring(marker.Length, end - marker.Length);
            }
            return null;
        }

        /// <summary>Placeholder cluster of an export: the original node again, its ports in the order of the cluster's params.</summary>
        private bool RestoreNode(Ctx ctx, GObj o)
        {
            var json = PlaceholderJson(o);
            if (json == null) return false;
            J info;
            try { info = MiniJson.Parse(json) as J; }
            catch (FormatException) { return false; }
            if (info == null || !(Get(info, "type") is string type)) return false;
            var st = Get(info, "state") as J;
            var key = type == "core.import.placeholder" && st != null && Get(st, "original") is string orig ? orig : type;
            var n = ctx.Node(o, type, state: st?.Select(kv => new KeyValuePair<string, object>(kv.Key, kv.Value is string v ? v : Str(kv.Value))),
                             inputCount: Get(info, "inputCount") is double ic ? (int?)ic : null, collapse: Get(info, "collapse") is double cl ? (int)cl : 0);
            var nd = ctx.ById[n];
            // import placeholders always carry the name (see Placeholder); other nodes only a name of their own
            if (string.IsNullOrEmpty(o.Nick) || (o.Nick == key && type != "core.import.placeholder")) nd.Remove("label"); else nd["label"] = o.Nick;
            if (Get(info, "lacing") is string lac) nd["lacing"] = lac;
            if (Get(info, "outputs") is List<object> outl) nd["outputs"] = outl.Select(x => x as J ?? new J()).ToList();
            for (int k = 0; k < o.Cin.Count; k++) ctx.ConnectParam(o.Cin[k], n, k);
            for (int k = 0; k < o.Cout.Count; k++) ctx.Output(o, o.Cout[k], n, k);
            _stats.Add("restored nodes");
            return true;
        }

        private void ConvCluster(Ctx ctx, GObj o)
        {
            var d = ClusterDefinition(o, ctx.Defs);
            var n = ctx.Node(o, (string)d.Json["id"], label: o.Nick != "Cluster" ? o.Nick : (string)d.Json["name"]);
            foreach (var p in o.Cin)
            {
                var key = p.Guid != null && o.ParamMap.TryGetValue(p.Guid, out var h) ? h : null;
                if (key == null || !d.InOrder.TryGetValue(key, out var port))
                {
                    if (p.Sources.Count > 0) _problems.Add($"cluster \"{o.Nick}\": input {p.Name} without hook");
                    continue;
                }
                ctx.ConnectParam(p, n, port);
            }
            foreach (var p in o.Cout)
            {
                var key = p.Guid != null && o.ParamMap.TryGetValue(p.Guid, out var h) ? h : null;
                if (key == null || !d.OutOrder.TryGetValue(key, out var port))
                {
                    _problems.Add($"cluster \"{o.Nick}\": output {p.Name} without hook");
                    continue;
                }
                ctx.Output(o, p, n, port);
            }
            _stats.Add("cluster instances");
        }

        private ClusterDef ClusterDefinition(GObj o, Defs defs)
        {
            string h;
            using (var sha = SHA1.Create()) h = string.Concat(sha.ComputeHash(o.ClusterBytes).Take(4).Select(b => b.ToString("x2")));
            // input/output hooks are identified per instance via the param map; the definition is shared by content
            if (defs.ByHash.TryGetValue(h, out var known)) return known;
            var name = !string.IsNullOrEmpty(o.Nick) && o.Nick != "Cluster" ? o.Nick : (!string.IsNullOrEmpty(o.Name) ? o.Name : "Cluster");
            var inner = new Ctx(this, "c" + h, defs);
            var inHooks = new Dictionary<string, GParam>();
            foreach (var p in o.Cin) if (p.Guid != null && o.ParamMap.TryGetValue(p.Guid, out var g) && g != null) inHooks[g] = p;
            var outHooks = new Dictionary<string, GParam>();
            foreach (var p in o.Cout) if (p.Guid != null && o.ParamMap.TryGetValue(p.Guid, out var g) && g != null) outHooks[g] = p;
            var hooks = new List<(string kind, string guid, string node)>();
            foreach (var io in o.Cluster)
            {
                if (io.Self != null && io.Cluster == null)
                {
                    var sp = io.Self;
                    if (sp.Guid != null && inHooks.TryGetValue(sp.Guid, out var outer))
                    {
                        var nn = inner.Node(io, "core.component.input", label: FirstNonEmpty(sp.Nick, outer.Nick, outer.Name, "In"), state: S(("optional", "1")));
                        inner.SetData(nn, 0, PDataJson(sp.PData));
                        inner.Src[sp.Guid] = (nn, 0);
                        hooks.Add(("in", sp.Guid, nn));
                        continue;
                    }
                    if (sp.Guid != null && outHooks.TryGetValue(sp.Guid, out outer))
                    {
                        var nn = inner.Node(io, "core.component.output", label: FirstNonEmpty(sp.Nick, outer.Nick, outer.Name, "Out"));
                        inner.ConnectParam(sp, nn, 0);
                        hooks.Add(("out", sp.Guid, nn));
                        continue;
                    }
                }
                ConvertObj(inner, io);
            }
            inner.Resolve();
            AddGroups(inner, o.Cluster);
            PlaceHooks(inner, hooks, o.Cluster);
            // port order = order of the cluster's own parameter list; the component node sorts its ports by (y, x),
            // so the hook positions are made strictly increasing in that order
            var order = new Dictionary<string, Dictionary<string, int>>();
            foreach (var (kind, prms) in new[] { ("in", o.Cin), ("out", o.Cout) })
            {
                var hk = new Dictionary<string, string>();
                foreach (var h0 in hooks) if (h0.kind == kind) hk[h0.guid] = h0.node;
                var seq = new List<string>();
                foreach (var p in prms)
                    if (p.Guid != null && o.ParamMap.TryGetValue(p.Guid, out var g) && g != null && hk.ContainsKey(g) && !seq.Contains(g)) seq.Add(g);
                seq.AddRange(hk.Keys.Where(g => !seq.Contains(g)).OrderBy(g => (double)inner.ById[hk[g]]["y"]).ThenBy(g => (double)inner.ById[hk[g]]["x"]).ToList());
                (double y, double x)? prev = null;
                foreach (var g in seq)
                {
                    var nd = inner.ById[hk[g]];
                    double y = (double)nd["y"], x = (double)nd["x"];
                    if (prev != null && (y < prev.Value.y || (y == prev.Value.y && x <= prev.Value.x)))
                    {
                        y = PyRound1(prev.Value.y + 1.0);
                        nd["y"] = y;
                    }
                    prev = (y, x);
                }
                var ord = new Dictionary<string, int>();
                for (int k = 0; k < seq.Count; k++) ord[seq[k]] = k;
                order[kind] = ord;
            }
            var slug = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
            if (slug.Length == 0) slug = "cluster";
            // identical content (ids and hook labels aside) = one shared definition, also for copies of a cluster with other inner GUIDs
            // hook labels are left out: GH names them per copy (e.g. "S(0)"/"S(1)"), the first copy's labels win
            var hl = inner.Nodes.Where(n => n.ContainsKey("label")).Where(n => (string)n["type"] == "core.component.input" || (string)n["type"] == "core.component.output")
                .Select(n => (n, n["label"])).ToList();
            foreach (var (n, _) in hl) n["label"] = "";
            var text = MiniJson.Write(inner.GraphJson());
            foreach (var (n, l) in hl) n["label"] = l;
            int ki = 0;
            foreach (var id in inner.Nodes.Select(n => (string)n["id"]).Concat(inner.Groups.Select(g => (string)g["id"])).ToList())
                text = text.Replace(id, "#" + (ki++).ToString(CultureInfo.InvariantCulture));
            string ch;
            using (var sha = SHA1.Create()) ch = string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(text)).Take(4).Select(b => b.ToString("x2")));
            if (defs.ByContent.TryGetValue(ch, out var same))
            {
                var shared = new ClusterDef { Json = same.Json, InOrder = order["in"], OutOrder = order["out"] };
                defs.ByHash[h] = shared;
                _stats.Add("shared cluster copies");
                return shared;
            }
            var d = new ClusterDef
            {
                Json = new J
                {
                    ["format"] = "parametrus-component", ["id"] = $"custom.{slug}.{ch}", ["name"] = name, ["category"] = "Imported",
                    ["subcategory"] = "Clusters", ["description"] = $"Imported cluster \"{name}\".", ["keywords"] = "imported cluster",
                    ["symbol"] = "", ["revision"] = 1, ["kind"] = "component", ["graph"] = inner.GraphJson(),
                },
                InOrder = order["in"], OutOrder = order["out"],
            };
            defs.ByHash[h] = d;
            defs.ByContent[ch] = d;
            defs.List.Add(d);
            _stats.Add("cluster definitions");
            return d;
        }

        /// <summary>Hook params without a stored position: inputs left of the first connected node, outputs right of it.</summary>
        private static void PlaceHooks(Ctx inner, List<(string kind, string guid, string node)> hooks, List<GObj> objs)
        {
            var noPos = new HashSet<string>(objs.Where(io => io.Self != null && (io.Pivot == null || io.Pivot.Length == 0) && io.Self.Guid != null).Select(io => io.Self.Guid));
            foreach (var (kind, guid, nn) in hooks)
            {
                if (!noPos.Contains(guid)) continue;
                string other = kind == "in"
                    ? inner.Wires.Where(w => (string)w["from"] == nn).Select(w => (string)w["to"]).FirstOrDefault()
                    : inner.Wires.Where(w => (string)w["to"] == nn).Select(w => (string)w["from"]).FirstOrDefault();
                if (other == null || !inner.ById.TryGetValue(other, out var od)) continue;
                var nd = inner.ById[nn];
                nd["x"] = PyRound1((double)od["x"] + (kind == "in" ? -260 : 260));
                nd["y"] = od["y"];
            }
        }

        /// <summary>The id follows the converted content: a changed conversion never collides with an older known definition.</summary>
        private static string FirstNonEmpty(params string[] s) => s.First(x => !string.IsNullOrEmpty(x));

        private void BuildCanon(List<GObj> objs)
        {
            // component guid -> most frequent name in the file (params can carry custom names)
            var cnt = new Dictionary<string, Counter>();
            var order = new List<string>();
            void Walk(List<GObj> os)
            {
                foreach (var o in os)
                {
                    var key = o.CGuid ?? "";
                    if (!cnt.TryGetValue(key, out var c)) { cnt[key] = c = new Counter(); order.Add(key); }
                    c.Add(o.Type ?? "");
                    if (o.Cluster != null) Walk(o.Cluster);
                }
            }
            Walk(objs);
            foreach (var g in order) _canon[g] = cnt[g].MostCommon().First().Key;
        }

        private void ConvertObj(Ctx ctx, GObj o)
        {
            _stats.Add("objects");
            if (o.Cluster != null) o.Type = "Cluster";
            else if (_canon.TryGetValue(o.CGuid ?? "", out var canon) && !Docless.Contains(o.Type ?? "")) o.Type = canon;
            if (o.Type == "Group") return;
            if (o.Self != null && o.Type != "Cluster") ConvFloating(ctx, o);
            else ConvComponent(ctx, o);
        }

        private static void AddGroups(Ctx ctx, List<GObj> objs)
        {
            foreach (var o in objs)
            {
                if (o.Type != "Group") continue;
                var it = o.Items;
                int count = AsInt(Get(it, "ID_Count")) ?? 0;
                var members = new List<string>();
                for (int k = 0; k < count; k++)
                    if (Get(it, $"ID[{k}]") is string g && ctx.Members.TryGetValue(g, out var m)) members.AddRange(m);
                if (members.Count > 0)
                    ctx.Groups.Add(new J
                    {
                        ["id"] = Nid(ctx.Key, o.Guid), ["name"] = string.IsNullOrEmpty(o.Nick) ? "Group" : o.Nick,
                        ["color"] = Colour(Get(it, "Colour")), ["members"] = members,
                    });
            }
        }
    }
}
