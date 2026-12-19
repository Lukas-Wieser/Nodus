// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Linq;

namespace Parametrus.GhImport
{
    public sealed class PBranch
    {
        public string Path;
        public List<Dictionary<string, object>> Items = new List<Dictionary<string, object>>();
    }

    /// <summary>A parameter (input/output or floating) of a definition object.</summary>
    public sealed class GParam
    {
        public string Name, Nick, Guid, Expr;
        public List<string> Sources = new List<string>();
        public object Mapping;
        /// <summary>Display of the incoming wires: 0 normal, 1 faint, 2 hidden.</summary>
        public int WireDisplay;
        public bool Reverse, Simplify, Invert;
        public List<PBranch> PData;
        public double[] Pivot;

        public GParam WithoutData()
        {
            var p = (GParam)MemberwiseClone();
            p.PData = null;
            return p;
        }
    }

    /// <summary>A definition object (component, floating parameter, group, cluster).</summary>
    public sealed class GObj
    {
        public string Type, CGuid, Lib, Nick, Name, Guid;
        public double[] Pivot, Bounds;
        public bool Locked;
        public List<GParam> Inputs = new List<GParam>(), Outputs = new List<GParam>();
        public Dictionary<string, object> Items = new Dictionary<string, object>();
        public Dictionary<string, Dictionary<string, object>> Chunks = new Dictionary<string, Dictionary<string, object>>();
        public GParam Self;
        public List<GObj> Cluster;
        public List<GParam> Cin = new List<GParam>(), Cout = new List<GParam>();
        public Dictionary<string, string> ParamMap = new Dictionary<string, string>();
        public byte[] ClusterBytes;
        public ArchiveChunk Cont;
    }

    /// <summary>Turns the archive chunks into definition objects.</summary>
    public static class GModel
    {
        public static List<GObj> Load(byte[] file)
        {
            var root = ArchiveReader.Read(file);
            return Objects(root.First("Definition"));
        }

        internal static bool Truthy(object v)
        {
            switch (v)
            {
                case null: return false;
                case bool b: return b;
                case int i: return i != 0;
                case long l: return l != 0;
                case double d: return d != 0;
                case string s: return s.Length > 0;
                case System.Array a: return a.Length > 0;
            }
            return true;
        }

        private static object Get(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) ? v : null;

        /// <summary>Position of an object: pivot, else the corner of its bounds.</summary>
        private static double[] Position(Dictionary<string, object> attributes)
        {
            var p = ToDoubles(Get(attributes, "Pivot"));
            if (p != null && p.Length > 0) return p;
            var b = ToDoubles(Get(attributes, "Bounds"));
            return b != null && b.Length >= 2 ? new[] { b[0], b[1] } : null;
        }

        private static double[] ToDoubles(object v)
        {
            if (v is double[] d) return d;
            if (v is int[] i) return i.Select(x => (double)x).ToArray();
            return null;
        }

        private static List<PBranch> PData(ArchiveChunk c)
        {
            var pd = c.First("PersistentData");
            if (pd == null) return null;
            var res = new List<PBranch>();
            foreach (var br in pd.Chunks)
            {
                var bi = br.Map();
                var b = new PBranch();
                var path = Get(bi, "Path");
                if (!Truthy(path)) path = Get(bi, "Name");
                b.Path = path as string;
                foreach (var it in br.Chunks)
                {
                    var ii = it.Map();
                    var v = new Dictionary<string, object>();
                    foreach (var kv in ii)
                        if (kv.Key != "TypeName") v[kv.Key] = kv.Value is byte[] ? "<bytes>" : kv.Value;
                    v["_type"] = Get(ii, "TypeName");
                    foreach (var sc in it.Chunks) v["_" + sc.Name] = sc.Map();
                    b.Items.Add(v);
                }
                res.Add(b);
            }
            return res;
        }

        private static GParam Param(ArchiveChunk c)
        {
            var it = c.Map();
            var p = new GParam();
            int sc = Get(it, "SourceCount") is int n ? n : 0;
            for (int k = 0; k < sc; k++)
                if (it.TryGetValue($"Source[{k}]", out var s)) p.Sources.Add(s as string);
            var a = c.First("Attributes");
            var ai = a != null ? a.Map() : new Dictionary<string, object>();
            p.Name = Get(it, "Name") as string;
            p.Nick = Get(it, "NickName") as string;
            p.Guid = Get(it, "InstanceGuid") as string;
            p.Mapping = Get(it, "Mapping");
            p.WireDisplay = Get(it, "WireDisplay") is int wd ? wd : 0;
            p.Reverse = Truthy(Get(it, "ReverseData")) || Truthy(Get(it, "Reverse"));
            p.Simplify = Truthy(Get(it, "SimplifyData")) || Truthy(Get(it, "Simplify"));
            p.Expr = Get(it, "InternalExpression") as string;
            p.Invert = Truthy(Get(it, "InvertBooleans"));
            p.PData = PData(c);
            p.Pivot = Position(ai);
            return p;
        }

        public static List<GObj> Objects(ArchiveChunk defn)
        {
            var res = new List<GObj>();
            var objs = defn.First("DefinitionObjects");
            if (objs == null) return res;
            foreach (var o in objs.Chunks)
            {
                var oi = o.Map();
                var cont = o.First("Container");
                if (cont == null) continue;
                var ci = cont.Map();
                var a = cont.First("Attributes");
                var ai = a != null ? a.Map() : new Dictionary<string, object>();
                var obj = new GObj
                {
                    Type = Get(oi, "Name") as string, CGuid = Get(oi, "GUID") as string, Lib = Get(oi, "Lib") as string,
                    Nick = Get(ci, "NickName") as string, Name = Get(ci, "Name") as string, Guid = Get(ci, "InstanceGuid") as string,
                    Pivot = Position(ai), Bounds = ToDoubles(Get(ai, "Bounds")), Locked = Truthy(Get(ci, "Locked")),
                    Inputs = cont.Sub("param_input").Select(Param).ToList(),
                    Outputs = cont.Sub("param_output").Select(Param).ToList(),
                    Cont = cont,
                };
                foreach (var kv in ci)
                    if (!(kv.Value is byte[]) && kv.Key != "Description") obj.Items[kv.Key] = kv.Value;
                foreach (var x in cont.Chunks)
                    if (x.Name != "param_input" && x.Name != "param_output" && x.Name != "Attributes") obj.Chunks[x.Name] = x.Map();
                var pdc = cont.First("ParameterData");
                if (pdc != null && obj.Inputs.Count == 0 && obj.Outputs.Count == 0)
                {
                    obj.Inputs = pdc.Sub("InputParam").Select(Param).ToList();
                    obj.Outputs = pdc.Sub("OutputParam").Select(Param).ToList();
                }
                // floating parameter (Panel, Number, ...): the container itself is the param
                if (pdc == null && obj.Inputs.Count == 0 && obj.Outputs.Count == 0 && (ci.ContainsKey("SourceCount") || ci.ContainsKey("InstanceGuid")))
                    obj.Self = Param(cont);
                if (ci.TryGetValue("ClusterDocument", out var cd) && cd is byte[] bytes)
                {
                    var inner = ArchiveReader.Read(bytes);
                    var idef = inner.First("Definition") ?? inner;
                    obj.Cluster = Objects(idef);
                    obj.ClusterBytes = bytes;
                    obj.Cin = pdc != null ? pdc.Sub("InputParam").Select(Param).ToList() : new List<GParam>();
                    obj.Cout = pdc != null ? pdc.Sub("OutputParam").Select(Param).ToList() : new List<GParam>();
                    var pm = cont.First("ParamMap");
                    var pmi = pm != null ? pm.Map() : new Dictionary<string, object>();
                    int cnt = Get(pmi, "Count") is int c2 ? c2 : 0;
                    for (int k = 0; k < cnt; k++)
                        if (Get(pmi, $"Key[{k}]") is string key) obj.ParamMap[key] = Get(pmi, $"Value[{k}]") as string;
                }
                res.Add(obj);
            }
            return res;
        }
    }
}
