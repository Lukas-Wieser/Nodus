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
using System.Text;
using System.Text.RegularExpressions;
using Parametrus.Core.Data;
using Parametrus.Core.Geometry;
using Parametrus.Core.Graph;

namespace Parametrus.Nodes.Standard
{
    /// <summary>Base for nodes with a user-defined number of outputs (stored as state "outputs").</summary>
    public abstract class DynamicOutputsNode : Node, IDynamicPorts
    {
        private int _count = 2;
        protected abstract string OutputPrefix { get; }
        protected virtual int MinOutputs => 1;
        protected virtual int MaxOutputs => 50;

        public int OutputCount
        {
            get => _count;
            set
            {
                var v = Math.Max(MinOutputs, Math.Min(MaxOutputs, value));
                if (v == _count && Outputs.Count == v) return;
                _count = v;
                var g = Graph;
                while (Outputs.Count > v) { g?.DisconnectAll(Outputs[Outputs.Count - 1]); Outputs.RemoveAt(Outputs.Count - 1); }
                while (Outputs.Count < v) AddOutput<object>(OutputPrefix + " " + Outputs.Count, Outputs.Count.ToString(CultureInfo.InvariantCulture), OutputPrefix + " " + Outputs.Count, OutputAccess);
                Expire();
            }
        }

        protected virtual Access OutputAccess => Access.Tree;
        protected abstract void DefineInputs();

        protected override void DefinePorts()
        {
            DefineInputs();
            for (int i = 0; i < _count; i++) AddOutput<object>(OutputPrefix + " " + i, i.ToString(CultureInfo.InvariantCulture), OutputPrefix + " " + i, OutputAccess);
        }

        public override void WriteState(IDictionary<string, string> s) => s["outputs"] = _count.ToString(CultureInfo.InvariantCulture);
        public override void ReadState(IReadOnlyDictionary<string, string> s)
        {
            if (s.TryGetValue("outputs", out var c) && int.TryParse(c, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) OutputCount = n;
        }
    }

    internal static class FlowUtil
    {
        public static int FirstInt(DataTree t, int fallback = 0) => t.AllData().Where(o => o != null).Select(o => ValueConverter.TryConvert<int>(o, out var i) ? (int?)i : null).FirstOrDefault(i => i.HasValue) ?? fallback;

        /// <summary>Equality used for "find/replace" style nodes: numbers with tolerance, otherwise text.</summary>
        public static bool Same(object a, object b)
        {
            if (a == null || b == null) return a == null && b == null;
            if (IsNumber(a) && IsNumber(b)) return Math.Abs(Convert.ToDouble(a, CultureInfo.InvariantCulture) - Convert.ToDouble(b, CultureInfo.InvariantCulture)) < 1e-9;
            if (a.Equals(b)) return true;
            return string.Equals(DisplayFormatter.Format(a), DisplayFormatter.Format(b), StringComparison.Ordinal);
        }

        public static bool IsNumber(object o) => o is double || o is int || o is long || o is float || o is decimal;

        /// <summary>a + b for numbers, vectors/points; text is joined.</summary>
        public static object Add(object a, object b)
        {
            if (a == null) return b;
            if (b == null) return a;
            if (IsNumber(a) && IsNumber(b)) return Convert.ToDouble(a, CultureInfo.InvariantCulture) + Convert.ToDouble(b, CultureInfo.InvariantCulture);
            if (a is Vector3 va && b is Vector3 vb) return va + vb;
            if (a is Point3 pa && b is Vector3 vb2) return pa + vb2;
            if (a is Point3 pa2 && b is Point3 pb2) return new Point3(pa2.X + pb2.X, pa2.Y + pb2.Y, pa2.Z + pb2.Z);
            if (a is Vector3 va3 && b is Point3 pb3) return new Point3(va3.X + pb3.X, va3.Y + pb3.Y, va3.Z + pb3.Z);
            if (ValueConverter.TryConvert<double>(a, out var da) && ValueConverter.TryConvert<double>(b, out var db)) return da + db;
            return DisplayFormatter.Format(a) + DisplayFormatter.Format(b);
        }

        public static object Subtract(object a, object b)
        {
            if (a is Vector3 va && b is Vector3 vb) return va - vb;
            if (a is Point3 pa && b is Point3 pb) return new Vector3(pa.X - pb.X, pa.Y - pb.Y, pa.Z - pb.Z);
            if (ValueConverter.TryConvert<double>(a, out var da) && ValueConverter.TryConvert<double>(b, out var db)) return da - db;
            return null;
        }
    }

    [Node("std.flow.pickstream", "Pick Stream", "Logic & Sets", "Flow",
        Description = "Passes on one of several input trees: the one whose number is given by Gate (0 = first stream).",
        Keywords = "switch select stream gate choose input filter")]
    public sealed class PickStreamNode : Node, IVariableInputs
    {
        public int MinInputs => 2;
        public int MaxInputs => 51;

        protected override void DefinePorts()
        {
            AddInput<int>("Gate", "G", "Number of the stream to pass on", Access.Tree, 0);
            AddInput<object>("Stream 0", "0", "Stream 0", Access.Tree, null, optional: true);
            AddInput<object>("Stream 1", "1", "Stream 1", Access.Tree, null, optional: true);
            AddOutput<object>("Stream", "S", "Selected stream", Access.Tree);
        }

        public InputPort CreateVariableInput(int index) => CreateInput<object>("Stream", "S", "Stream", Access.Tree, null, true);

        protected override void RenameVariableInputs()
        {
            for (int i = 1; i < Inputs.Count; i++) { Inputs[i].Name = "Stream " + (i - 1); Inputs[i].NickName = (i - 1).ToString(CultureInfo.InvariantCulture); }
        }

        protected override void Solve(SolveAccess da)
        {
            var g = FlowUtil.FirstInt(da.GetTree(0));
            if (g < 0 || g >= Inputs.Count - 1) { da.Warn($"Gate {g} is outside 0..{Inputs.Count - 2}."); da.SetTree(0, new DataTree()); return; }
            da.SetTree(0, da.GetTree(g + 1));
        }
    }

    [Node("std.flow.routestream", "Route Stream", "Logic & Sets", "Flow",
        Description = "Sends the input tree to one of several outputs (Gate = output number); the other outputs stay empty. Number of outputs: right click.",
        Keywords = "switch route gate target stream")]
    public sealed class RouteStreamNode : DynamicOutputsNode
    {
        protected override string OutputPrefix => "Target";
        protected override void DefineInputs()
        {
            AddInput<object>("Stream", "S", "Data to send", Access.Tree);
            AddInput<int>("Gate", "G", "Output number", Access.Tree, 0);
        }
        protected override void Solve(SolveAccess da)
        {
            var g = FlowUtil.FirstInt(da.GetTree(1));
            for (int i = 0; i < Outputs.Count; i++) da.SetTree(i, i == g ? da.GetTree(0) : new DataTree());
            if (g < 0 || g >= Outputs.Count) da.Warn($"Gate {g} is outside 0..{Outputs.Count - 1}.");
        }
    }

    [Node("std.flow.pickpattern", "Pick By Pattern", "Logic & Sets", "Flow",
        Description = "For every item: takes the value from the stream whose number is given by Pattern.",
        Keywords = "pick choose pattern streams select")]
    public sealed class PickByPatternNode : Node, IVariableInputs
    {
        public int MinInputs => 2;
        public int MaxInputs => 51;

        protected override void DefinePorts()
        {
            AddInput<int>("Pattern", "P", "Stream number per item", Access.List, 0);
            AddInput<object>("Stream 0", "0", "Stream 0", Access.List, null, optional: true);
            AddInput<object>("Stream 1", "1", "Stream 1", Access.List, null, optional: true);
            AddOutput<object>("Result", "R", "Picked values", Access.List);
        }

        public InputPort CreateVariableInput(int index) => CreateInput<object>("Stream", "S", "Stream", Access.List, null, true);

        protected override void RenameVariableInputs()
        {
            for (int i = 1; i < Inputs.Count; i++) { Inputs[i].Name = "Stream " + (i - 1); Inputs[i].NickName = (i - 1).ToString(CultureInfo.InvariantCulture); }
        }

        // like the reference: the pattern decides how many items come out; a stream that is too short repeats its last item
        protected override void Solve(SolveAccess da)
        {
            var pattern = da.GetList<int>(0);
            var streams = Enumerable.Range(1, Inputs.Count - 1).Select(i => da.GetRawList(i)).ToList();
            int n = pattern.Count;
            var res = new List<object>(n);
            for (int i = 0; i < n; i++)
            {
                int p = pattern[i];
                if (p < 0 || p >= streams.Count) { da.Remark($"Pattern value {p} has no stream."); res.Add(null); continue; }
                var st = streams[p];
                res.Add(st.Count == 0 ? null : st[Math.Min(i, st.Count - 1)]);
            }
            da.SetList(0, res);
        }
    }

    [Node("std.list.sift", "Sift By Pattern", "Lists", "Filter",
        Description = "Sends every item to the output given by a repeating index pattern. The other outputs get null at that position, so the lists stay aligned.",
        Keywords = "sift pattern split distribute")]
    public sealed class SiftNode : DynamicOutputsNode
    {
        protected override string OutputPrefix => "Output";
        protected override Access OutputAccess => Access.List;
        protected override void DefineInputs()
        {
            AddInput<object>("List", "L", "Items", Access.List);
            AddInput<int>("Pattern", "P", "Output number per item (repeats)", Access.List, 0);
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.GetRawList(0);
            var p = da.GetList<int>(1);
            if (p.Count == 0) p.Add(0);
            var outs = Enumerable.Range(0, Outputs.Count).Select(_ => new List<object>()).ToList();
            for (int i = 0; i < l.Count; i++)
            {
                var t = p[i % p.Count];
                for (int k = 0; k < outs.Count; k++) outs[k].Add(k == t ? l[i] : null);
            }
            for (int k = 0; k < outs.Count; k++) da.SetList(k, outs[k]);
        }
    }

    [Node("std.list.deinterleave", "Deinterleave", "Lists", "Modify",
        Description = "Splits a list into streams following a repeating index pattern (default 0,1): item i goes to output pattern[i]. Counterpart of Interleave.",
        Keywords = "split streams pattern alternate separate")]
    public sealed class DeinterleaveNode : DynamicOutputsNode
    {
        protected override string OutputPrefix => "Stream";
        protected override Access OutputAccess => Access.List;
        protected override void DefineInputs()
        {
            AddInput<object>("List", "L", "Items", Access.List);
            AddInput<int>("Pattern", "P", "Stream number per item (repeats), default 0,1", Access.List, null, optional: true);
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.GetRawList(0);
            var p = da.GetList<int>(1);
            if (p.Count == 0) p = Enumerable.Range(0, Outputs.Count).ToList();
            var outs = Enumerable.Range(0, Outputs.Count).Select(_ => new List<object>()).ToList();
            for (int i = 0; i < l.Count; i++)
            {
                var t = p[i % p.Count];
                if (t >= 0 && t < outs.Count) outs[t].Add(l[i]);
            }
            for (int k = 0; k < outs.Count; k++) da.SetList(k, outs[k]);
        }
    }

    [Node("std.logic.nullcheck", "Null Check", "Logic & Sets", "Flow",
        Description = "Tells whether an item is null (missing) or invalid, with a short description. An empty input counts as one null item.",
        Keywords = "null empty invalid valid check item")]
    public sealed class NullCheckNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("Item", "I", "Item to test", Access.Tree, null, optional: true);
            AddOutput<bool>("Is Null", "N", "True for null items", Access.Tree);
            AddOutput<bool>("Is Invalid", "X", "True for null or invalid items (NaN, empty text)", Access.Tree);
            AddOutput<string>("Description", "D", "Description", Access.Tree);
        }
        protected override void Solve(SolveAccess da)
        {
            var t = da.GetTree(0);
            var n = new DataTree(); var x = new DataTree(); var d = new DataTree();
            if (t.DataCount == 0)
            {
                // nothing at all counts as one missing item
                var p0 = t.BranchCount > 0 ? t.Path(0) : DataPath.Root;
                n.Add(true, p0); x.Add(true, p0); d.Add("Null", p0);
                da.SetTree(0, n); da.SetTree(1, x); da.SetTree(2, d);
                return;
            }
            foreach (var kv in t)
            {
                n.EnsureBranch(kv.Key); x.EnsureBranch(kv.Key); d.EnsureBranch(kv.Key);
                foreach (var o in kv.Value)
                {
                    bool isNull = o == null;
                    bool invalid = !isNull && (o is double dd && (double.IsNaN(dd) || double.IsInfinity(dd)) || o is string s && s.Length == 0);
                    n.Add(isNull, kv.Key); x.Add(isNull || invalid, kv.Key);
                    d.Add(isNull ? "Null" : invalid ? "Invalid " + o.GetType().Name : o.GetType().Name, kv.Key);
                }
            }
            da.SetTree(0, n); da.SetTree(1, x); da.SetTree(2, d);
        }
    }

    [Node("std.list.replacenulls", "Replace Nulls", "Lists", "Modify",
        Description = "Replaces null items with values from Replacements (the last replacement repeats).",
        Keywords = "null replace fill default")]
    public sealed class ReplaceNullsNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("Items", "I", "Items", Access.List, null, optional: true);
            AddInput<object>("Replacements", "R", "Values for the nulls", Access.List);
            AddOutput<object>("Items", "I", "Items without nulls", Access.List);
            AddOutput<int>("Count", "N", "Number of replaced items");
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.GetRawList(0);
            var r = da.GetRawList(1);
            int k = 0, count = 0;
            var res = new List<object>();
            foreach (var o in l)
            {
                if (o == null && r.Count > 0) { res.Add(r[Math.Min(k, r.Count - 1)]); k++; count++; }
                else res.Add(o);
            }
            da.SetList(0, res); da.Set(1, count);
        }
    }

    [Node("std.math.total", "Total", "Math", "Util",
        Description = "Adds all values of a list (numbers, vectors or points; text is joined) and gives the running totals.",
        Keywords = "sum total add all mass partial running")]
    public sealed class TotalNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("Values", "V", "Values", Access.List);
            AddOutput<object>("Sum", "S", "Total");
            AddOutput<object>("Partial Results", "P", "Running totals", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            object acc = null;
            var partial = new List<object>();
            foreach (var o in da.GetRawList(0).Where(o => o != null).Select(o => o is bool b ? (b ? 1.0 : 0.0) : o)) { acc = FlowUtil.Add(acc, o); partial.Add(acc); }
            da.Set(0, acc); da.SetList(1, partial);
        }
    }

    [Node("std.math.differences", "Differences", "Math", "Util",
        Description = "Differences between consecutive values (b - a), one less than the input; with 'Leading Zero' a zero comes first so the count stays the same.",
        Keywords = "delta difference consecutive relative step")]
    public sealed class DifferencesNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("Values", "V", "Numbers, vectors or points", Access.List);
            AddInput<bool>("Leading Zero", "Z", "Start the result with a zero (same count as the input)", Access.Item, false, optional: true);
            AddOutput<object>("Differences", "D", "Differences", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.GetRawList(0);
            var res = new List<object>();
            if (l.Count > 0 && da.GetRaw(1) is bool z && z) res.Add(FlowUtil.Subtract(l[0], l[0]));
            for (int i = 1; i < l.Count; i++) res.Add(FlowUtil.Subtract(l[i], l[i - 1]));
            da.SetList(0, res);
        }
    }

    [Node("std.text.matches", "Text Matches", "Text", "Info",
        Description = "Tests text against a pattern: * = any text, ? = one character, # = one digit – or a regular expression.",
        Keywords = "match wildcard pattern like regex")]
    public sealed class TextMatchesNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<string>("Text", "T", "Text", Access.Item);
            AddInput<string>("Pattern", "P", "Pattern (wildcards)", Access.Item, "*", optional: true);
            AddInput<string>("Regex", "R", "Regular expression (used instead of Pattern when set)", Access.Item, null, optional: true);
            AddInput<bool>("Case Sensitive", "C", "Case sensitive", Access.Item, true);
            AddOutput<bool>("Match", "M", "True if the text matches");
        }

        public static string WildcardToRegex(string p)
        {
            var sb = new StringBuilder("^");
            foreach (var ch in p ?? "")
            {
                if (ch == '*') sb.Append(".*");
                else if (ch == '?') sb.Append('.');
                else if (ch == '#') sb.Append("\\d");
                else sb.Append(Regex.Escape(ch.ToString()));
            }
            return sb.Append('$').ToString();
        }

        protected override void Solve(SolveAccess da)
        {
            var t = da.GetOrDefault<string>(0, "") ?? "";
            var cs = da.GetOrDefault(3, true);
            var opt = cs ? RegexOptions.None : RegexOptions.IgnoreCase;
            if (da.TryGet<string>(2, out var rx) && !string.IsNullOrEmpty(rx)) { da.Set(0, Regex.IsMatch(t, rx, opt)); return; }
            var p = da.GetOrDefault<string>(1, "*");
            da.Set(0, Regex.IsMatch(t, WildcardToRegex(p), opt | RegexOptions.Singleline));
        }
    }

    [Node("std.list.replacevalues", "Replace Values", "Lists", "Modify",
        Description = "Replaces every item that equals an entry of Find by the entry of Replace at the same position (the last one repeats). Without replacements the found items are removed. Empty text in Find also finds nulls.",
        Keywords = "replace members map lookup translate find cull")]
    public sealed class ReplaceValuesNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("List", "L", "Items to translate", Access.List, null, optional: true);
            AddInput<object>("Find", "F", "Values to look for", Access.List, null, optional: true);
            AddInput<object>("Replace", "R", "Replacement per Find value; empty = remove found items", Access.List, null, optional: true);
            AddOutput<object>("List", "L", "Result", Access.List);
        }

        private static bool Match(object item, object find)
        {
            if (item == null) return find == null || find is string fs && fs.Length == 0;
            return FlowUtil.Same(item, find);
        }

        protected override void Solve(SolveAccess da)
        {
            var l = da.GetRawList(0);
            var f = da.GetRawList(1);
            var r = da.GetRawList(2);
            var res = new List<object>();
            foreach (var v in l)
            {
                int k = f.FindIndex(x => Match(v, x));
                if (k < 0) res.Add(v);
                else if (r.Count > 0) res.Add(r[Math.Min(k, r.Count - 1)]);
            }
            da.SetList(0, res);
        }
    }

    [Node("std.list.removeconsecutive", "Remove Consecutive Duplicates", "Lists", "Filter",
        Description = "Removes items that equal the item before them (optionally also last = first).",
        Keywords = "duplicate consecutive repeated delete")]
    public sealed class RemoveConsecutiveNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("List", "L", "Items", Access.List);
            AddInput<bool>("Wrap", "W", "Also compare last with first", Access.Item, false);
            AddOutput<object>("List", "L", "Items without consecutive duplicates", Access.List);
            AddOutput<int>("Count", "N", "Removed items");
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.GetRawList(0);
            var res = new List<object>();
            foreach (var o in l) if (res.Count == 0 || !FlowUtil.Same(res[res.Count - 1], o)) res.Add(o);
            if (da.GetOrDefault(1, false) && res.Count > 1 && FlowUtil.Same(res[0], res[res.Count - 1])) res.RemoveAt(res.Count - 1);
            da.SetList(0, res); da.Set(1, l.Count - res.Count);
        }
    }

    [Node("std.tree.swaplast", "Swap Last Level", "Trees", "Structure",
        Description = "Swaps the last path index with the item index: {…;B}(i) becomes {…;i}(B), {B}(i) becomes {i}(B). Paths that only differ in their first index ({A;0}) count as {A}.",
        Keywords = "flip last transpose swap level")]
    public sealed class SwapLastLevelNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("Tree", "T", "Data tree", Access.Tree);
            AddOutput<object>("Tree", "T", "Result", Access.Tree);
        }
        protected override void Solve(SolveAccess da)
        {
            var t = da.GetTree(0);
            // a tree like {0;0},{1;0},{2;0} (one shared trailing index) is treated as the flat list {0},{1},{2}
            var flat = t.Simplify(false);
            if (flat.Paths.All(p => p.Length == 1) && t.Paths.Select(p => p[0]).SequenceEqual(flat.Paths.Select(p => p[0]))) t = flat;
            var res = new DataTree();
            foreach (var kv in t)
            {
                var basePath = kv.Key.Length > 1 ? kv.Key.Parent() : null;
                for (int i = 0; i < kv.Value.Count; i++)
                    res.Add(kv.Value[i], basePath == null ? new DataPath(i) : basePath.Append(i));
            }
            // order inside the new branches follows the old last index, because branches are read in path order
            da.SetTree(0, res);
        }
    }

    [Node("std.tree.branchoutputs", "Branches To Outputs", "Trees", "Structure",
        Description = "Puts the first branches of a tree on separate outputs (Branch 0, Branch 1, …). Number of outputs: right click.",
        Keywords = "explode branches split outputs")]
    public sealed class BranchesToOutputsNode : DynamicOutputsNode
    {
        protected override string OutputPrefix => "Branch";
        protected override Access OutputAccess => Access.List;
        protected override void DefineInputs() => AddInput<object>("Tree", "T", "Data tree", Access.Tree);
        protected override void Solve(SolveAccess da)
        {
            var t = da.GetTree(0);
            for (int i = 0; i < Outputs.Count; i++) da.SetList(i, i < t.BranchCount ? t.Branch(i) : new List<object>());
            if (t.BranchCount > Outputs.Count) da.Remark($"{t.BranchCount - Outputs.Count} more branches are not shown.");
        }
    }

    [Node("std.tree.branchesbyinput", "Branches By Input", "Trees", "Combine",
        Description = "Combines inputs; the input number is put in front of every path: input k, branch {p} → {k;p}.",
        Keywords = "entwine combine prefix inputs")]
    public sealed class BranchesByInputNode : Node, IVariableInputs
    {
        public int MinInputs => 1;
        public int MaxInputs => 50;
        protected override void DefinePorts()
        {
            AddInput<object>("B0", "B0", "Input 0", Access.Tree, null, optional: true);
            AddInput<object>("B1", "B1", "Input 1", Access.Tree, null, optional: true);
            AddOutput<object>("Result", "R", "Combined tree", Access.Tree);
        }
        public InputPort CreateVariableInput(int index) => CreateInput<object>("B", "B", "Input", Access.Tree, null, true);
        protected override void RenameVariableInputs()
        {
            for (int i = 0; i < Inputs.Count; i++) { Inputs[i].Name = "B" + i; Inputs[i].NickName = Inputs[i].Name; }
        }
        protected override void Solve(SolveAccess da)
        {
            var res = new DataTree();
            for (int i = 0; i < Inputs.Count; i++)
                foreach (var kv in da.GetTree(i)) res.AddRange(kv.Value, kv.Key.Prepend(i));
            da.SetTree(0, res);
        }
    }

    [Node("std.tree.replacepaths", "Replace Paths", "Trees", "Structure",
        Description = "Gives branches that match a mask (Search) a new path (Replace at the same position).",
        Keywords = "replace path rename branch")]
    public sealed class ReplacePathsNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("Tree", "T", "Data tree", Access.Tree);
            AddInput<string>("Search", "S", "Path masks", Access.Tree);
            AddInput<string>("Replace", "R", "New paths", Access.Tree);
            AddOutput<object>("Tree", "T", "Result", Access.Tree);
        }
        protected override void Solve(SolveAccess da)
        {
            var masks = da.GetTree(1).AllData().Select(o => new PathMask(DisplayFormatter.Format(o))).ToList();
            var repl = da.GetTree(2).AllData().Select(o => DataPath.TryParse(DisplayFormatter.Format(o), out var p) ? p : null).ToList();
            var res = new DataTree();
            foreach (var kv in da.GetTree(0))
            {
                int k = masks.FindIndex(m => m.Matches(kv.Key));
                var path = k >= 0 && repl.Count > 0 ? repl[Math.Min(k, repl.Count - 1)] ?? kv.Key : kv.Key;
                res.AddRange(kv.Value, path);
            }
            da.SetTree(0, res);
        }
    }

    [Node("std.math.rounddecimals", "Round Decimals", "Math", "Util",
        Description = "Rounds to a number of decimal places (negative = tens, hundreds …). Mode 0 = nearest, 1 = down, 2 = up.",
        Keywords = "round decimals digits precision")]
    public sealed class RoundDecimalsNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<double>("Value", "x", "Number", Access.Item);
            AddInput<int>("Decimals", "D", "Decimal places", Access.Item, 0);
            AddInput<int>("Mode", "M", "0 = nearest, 1 = down, 2 = up", Access.Item, 0);
            AddOutput<double>("Rounded", "R", "Rounded value");
            AddOutput<double>("Difference", "D", "Rounded - value");
        }
        protected override void Solve(SolveAccess da)
        {
            var x = da.Get<double>(0);
            var n = da.GetOrDefault(1, 0);
            var f = Math.Pow(10, n);
            double r;
            switch (da.GetOrDefault(2, 0))
            {
                case 1: r = Math.Floor(x * f + 1e-9) / f; break;
                case 2: r = Math.Ceiling(x * f - 1e-9) / f; break;
                default: r = Math.Round(x * f, MidpointRounding.AwayFromZero) / f; break;
            }
            da.Set(0, r); da.Set(1, r - x);
        }
    }

    [Node("std.geo.flipline", "Flip Line", "Geometry", "Line",
        Description = "Reverses a line; with a guide it is only reversed when it points against the guide.",
        Keywords = "flip reverse direction curve")]
    public sealed class FlipLineNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Line3>("Line", "L", "Line", Access.Item);
            AddInput<Line3>("Guide", "G", "Guide line (optional)", Access.Item, null, optional: true);
            AddOutput<Line3>("Line", "L", "Line");
            AddOutput<bool>("Flipped", "F", "True if reversed");
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.Get<Line3>(0);
            bool flip = true;
            if (da.TryGet<Line3>(1, out var g) && g != null)
            {
                var a = l.Direction; var b = g.Direction;
                flip = a.X * b.X + a.Y * b.Y + a.Z * b.Z < 0;
            }
            da.Set(0, flip ? new Line3(l.End, l.Start) : l);
            da.Set(1, flip);
        }
    }

    [Node("std.geo.extendline", "Extend Line", "Geometry", "Line",
        Description = "Makes a line longer (or shorter with negative values) at its start and end.",
        Keywords = "extend lengthen trim curve")]
    public sealed class ExtendLineNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Line3>("Line", "L", "Line", Access.Item);
            AddInput<double>("Start", "S", "Extension at the start", Access.Item, 0.0);
            AddInput<double>("End", "E", "Extension at the end", Access.Item, 0.0);
            AddOutput<Line3>("Line", "L", "Extended line");
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.Get<Line3>(0);
            var d = l.Direction;
            var len = Math.Sqrt(d.X * d.X + d.Y * d.Y + d.Z * d.Z);
            if (len < 1e-12) throw new SkipIterationException("Line has no length.");
            var u = new Vector3(d.X / len, d.Y / len, d.Z / len);
            var s = da.GetOrDefault(1, 0.0); var e = da.GetOrDefault(2, 0.0);
            da.Set(0, new Line3(l.Start - u * s, l.End + u * e));
        }
    }

    internal static class CurveTools
    {
        public static List<Line3> Segments(object c)
        {
            if (c is Line3 l) return new List<Line3> { l };
            if (c is Polyline3 p) return p.Segments().ToList();
            return null;
        }
        public static double Length(List<Line3> segs) => segs.Sum(s => s.Length);
        public static Point3 PointAtLength(List<Line3> segs, double d)
        {
            double acc = 0;
            foreach (var s in segs)
            {
                if (acc + s.Length >= d - 1e-9) return s.PointAt(s.Length < 1e-12 ? 0 : Math.Max(0, Math.Min(1, (d - acc) / s.Length)));
                acc += s.Length;
            }
            return segs[segs.Count - 1].End;
        }
    }

    [Node("std.geo.curveintersect", "Curve Intersections", "Geometry", "Intersect",
        Description = "Intersection points of two lines or polylines (within the segments). Parameters are lengths along each curve.",
        Keywords = "intersect crossing curve line polyline")]
    public sealed class CurveIntersectionsNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("A", "A", "Line or polyline");
            AddInput<object>("B", "B", "Line or polyline");
            AddOutput<Point3>("Points", "P", "Intersection points", Access.List);
            AddOutput<double>("Length A", "tA", "Length along A", Access.List);
            AddOutput<double>("Length B", "tB", "Length along B", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var a = CurveTools.Segments(da.GetRaw(0)) ?? throw new SkipIterationException("A must be a line or polyline.");
            var b = CurveTools.Segments(da.GetRaw(1)) ?? throw new SkipIterationException("B must be a line or polyline.");
            var pts = new List<Point3>(); var ta = new List<double>(); var tb = new List<double>();
            double accA = 0;
            foreach (var sa in a)
            {
                double accB = 0;
                foreach (var sb in b)
                {
                    if (Intersect(sa, sb, out var s, out var t, out var p) && !pts.Any(q => q.DistanceTo(p) < 1e-6))
                    {
                        pts.Add(p); ta.Add(accA + s * sa.Length); tb.Add(accB + t * sb.Length);
                    }
                    accB += sb.Length;
                }
                accA += sa.Length;
            }
            da.SetList(0, pts); da.SetList(1, ta); da.SetList(2, tb);
        }

        internal static bool Intersect(Line3 a, Line3 b, out double s, out double t, out Point3 p)
        {
            s = t = 0; p = a.Start;
            var d1 = a.Direction; var d2 = b.Direction; var r = a.Start - b.Start;
            double aa = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r), c = Vector3.Dot(d1, r), bb = Vector3.Dot(d1, d2);
            double den = aa * e - bb * bb;
            if (aa < 1e-18 || e < 1e-18 || Math.Abs(den) < 1e-12 * aa * e) return false;
            s = (bb * f - c * e) / den; t = (aa * f - bb * c) / den;
            const double tol = 1e-9;
            if (s < -tol || s > 1 + tol || t < -tol || t > 1 + tol) return false;
            s = Math.Max(0, Math.Min(1, s)); t = Math.Max(0, Math.Min(1, t));
            var pa = a.PointAt(s); var pb = b.PointAt(t);
            if (pa.DistanceTo(pb) > 1e-3) return false;
            p = pa;
            return true;
        }
    }

    [Node("std.geo.dividedistances", "Divide By Distances", "Geometry", "Curve",
        Description = "Points along a line or polyline at the start, after each distance of the sequence (cumulative) and at the end. A rest shorter than 'Min Rest' is merged into the last segment.",
        Keywords = "divide distances sequence spacing split points")]
    public sealed class DivideByDistancesNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("Curve", "C", "Lines or polylines (one sub-branch of points per curve)", Access.List);
            AddInput<double>("Distances", "D", "Segment lengths, in order; repeated until the end of the curve", Access.List);
            AddInput<double>("Min Rest", "R", "Shorter rests are merged into the last segment", Access.Item, 0.0, optional: true);
            AddOutput<Point3>("Points", "P", "Division points, one sub-branch per curve", Access.Tree);
        }
        protected override void Solve(SolveAccess da)
        {
            var dist = da.GetList<double>(1).Where(d => d > 0).ToList();
            var minRest = Math.Max(1e-6, da.GetOrDefault(2, 0.0));
            var res = new DataTree();
            var curves = da.GetList<object>(0);
            for (int c = 0; c < curves.Count; c++)
            {
                var segs = CurveTools.Segments(curves[c]) ?? throw new SkipIterationException("Curve must be a line or polyline.");
                res.AddRange(Divide(segs, dist, minRest).Cast<object>(), new DataPath(c));
            }
            da.SetTree(0, res);
        }

        /// <summary>Start, cumulative distances (the sequence repeats until the end) and the end of the curve.</summary>
        internal static List<Point3> Divide(List<Line3> segs, IList<double> dist, double minRest)
        {
            var len = CurveTools.Length(segs);
            var at = new List<double> { 0 };
            double acc = 0;
            for (int k = 0; dist.Count > 0 && at.Count < 100000; k++)
            {
                acc += dist[k % dist.Count];
                if (acc >= len - 1e-6) break;
                at.Add(acc);
            }
            if (len - at[at.Count - 1] < minRest && at.Count > 1) at.RemoveAt(at.Count - 1);
            at.Add(len);
            return at.Select(x => CurveTools.PointAtLength(segs, x)).ToList();
        }
    }

    [Node("std.list.groupbysum", "Group By Max Sum", "Lists", "Structure",
        Description = "Puts consecutive values into groups whose sum does not exceed a maximum; each group becomes a branch.",
        Keywords = "group chunk partition sum maximum length packing")]
    public sealed class GroupByMaxSumNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<double>("Values", "V", "Values", Access.Tree);
            AddInput<double>("Maximum", "M", "Maximum sum per group", Access.Tree);
            AddOutput<double>("Groups", "G", "One branch per group", Access.Tree);
        }
        protected override void Solve(SolveAccess da)
        {
            var t = da.GetTree(0);
            if (!ValueConverter.TryConvert<double>(da.GetTree(1).FirstItem, out var max)) throw new SkipIterationException("Maximum is missing.");
            var res = new DataTree();
            bool single = t.BranchCount == 1;
            foreach (var path in t.Paths)
            {
                double sum = 0; int group = 0;
                foreach (var o in t.Branch(path))
                {
                    if (!ValueConverter.TryConvert<double>(o, out var v)) continue;
                    if (sum + v > max) { group++; sum = 0; }
                    res.Add(v, single ? new DataPath(group) : path.Append(group));
                    sum += v;
                }
            }
            da.SetTree(0, res);
        }
    }

    [Node("std.geo.uniquecurves", "Remove Duplicate Curves", "Geometry", "Curve",
        Description = "Removes lines/polylines that have the same points (also when reversed) within a tolerance. Map gives for every input the index of its kept curve.",
        Keywords = "duplicate unique curves lines clean overlap")]
    public sealed class UniqueCurvesNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("Curves", "C", "Lines or polylines", Access.List);
            AddInput<double>("Tolerance", "T", "Point tolerance", Access.Item, 0.01, optional: true);
            AddOutput<object>("Unique", "U", "Kept curves", Access.List);
            AddOutput<int>("Map", "M", "Index of the kept curve for every input", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var tol = Math.Max(1e-9, da.GetOrDefault(1, 0.01));
            var keep = new List<object>(); var keepPts = new List<List<Point3>>(); var map = new List<int>();
            foreach (var c in da.GetList<object>(0))
            {
                var pts = Points(c);
                int found = -1;
                if (pts != null)
                    for (int k = 0; k < keepPts.Count && found < 0; k++)
                        if (Same(pts, keepPts[k], tol)) found = k;
                if (found < 0) { keep.Add(c); keepPts.Add(pts ?? new List<Point3>()); found = keep.Count - 1; }
                map.Add(found);
            }
            da.SetList(0, keep); da.SetList(1, map);
        }
        private static List<Point3> Points(object c) =>
            c is Line3 l ? new List<Point3> { l.Start, l.End } : c is Polyline3 p ? p.Points.ToList() : null;
        private static bool Same(List<Point3> a, List<Point3> b, double tol)
        {
            if (a.Count != b.Count || a.Count == 0) return false;
            bool fwd = true, rev = true;
            for (int i = 0; i < a.Count; i++)
            {
                if (fwd && a[i].DistanceTo(b[i]) > tol) fwd = false;
                if (rev && a[i].DistanceTo(b[b.Count - 1 - i]) > tol) rev = false;
                if (!fwd && !rev) return false;
            }
            return true;
        }
    }

    [Node("std.geo.splitatparams", "Split Curve At Parameters", "Geometry", "Curve",
        Description = "Splits a line or polyline at normalized parameters (0 = start, 1 = end, by length) into segments.",
        Keywords = "split shatter cut segments parameters")]
    public sealed class SplitAtParametersNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("Curve", "C", "Line or polyline");
            AddInput<double>("Parameters", "t", "Normalized parameters (0..1)", Access.List);
            AddOutput<object>("Segments", "S", "Pieces", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var c = da.GetRaw(0);
            var segs = CurveTools.Segments(c) ?? throw new SkipIterationException("Curve must be a line or polyline.");
            var len = CurveTools.Length(segs);
            var cuts = da.GetList<double>(1).Where(t => t > 1e-9 && t < 1 - 1e-9).Select(t => t * len).Distinct().OrderBy(x => x).ToList();
            cuts.Insert(0, 0); cuts.Add(len);
            var res = new List<object>();
            for (int i = 1; i < cuts.Count; i++)
            {
                var pts = new List<Point3> { CurveTools.PointAtLength(segs, cuts[i - 1]) };
                double acc = 0;
                foreach (var s in segs)
                {
                    acc += s.Length;
                    if (acc > cuts[i - 1] + 1e-9 && acc < cuts[i] - 1e-9) pts.Add(s.End);
                }
                pts.Add(CurveTools.PointAtLength(segs, cuts[i]));
                res.Add(pts.Count == 2 ? (object)new Line3(pts[0], pts[1]) : new Polyline3(pts));
            }
            da.SetList(0, res);
        }
    }
}
