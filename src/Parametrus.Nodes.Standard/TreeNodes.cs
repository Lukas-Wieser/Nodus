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
using Parametrus.Core.Data;
using Parametrus.Core.Graph;

namespace Parametrus.Nodes.Standard
{
    /// <summary>
    /// Path mask: "{0;*}", "{?;2}", "{(0,2);1..3}". Tokens: number, ? (any single index), * (any number of indices),
    /// (a,b,c) alternatives, a..b or "a to b" inclusive range, "x or y", "x and y", "!x".
    /// </summary>
    public sealed class PathMask
    {
        private readonly List<Func<int, bool>> _tokens = new List<Func<int, bool>>();
        private readonly List<bool> _star = new List<bool>();

        public PathMask(string mask)
        {
            var t = (mask ?? "").Trim().TrimStart('{').TrimEnd('}');
            foreach (var raw in t.Split(';'))
            {
                var s = raw.Trim();
                if (s == "*") { _tokens.Add(null); _star.Add(true); continue; }
                _star.Add(false);
                _tokens.Add(ParseToken(s));
            }
        }

        private static Func<int, bool> ParseToken(string s)
        {
            if (s.Length == 0) return _ => true;
            var p = new TokenParser(s);
            var parts = new List<Func<int, bool>> { p.Or() };
            while (p.Comma()) parts.Add(p.Or());
            Func<int, bool> f = parts.Count == 1 ? parts[0] : i => parts.Any(q => q(i));
            if (!p.AtEnd) throw new FormatException($"Path mask element '{s}' could not be read.");
            return f;
        }

        /// <summary>Element grammar: alternatives "a or b", "a and b", "!a", lists "(a,b)", ranges "a to b" / "a..b", "?".</summary>
        private sealed class TokenParser
        {
            private readonly string _s; private int _i;
            public TokenParser(string s) { _s = s; }
            public bool AtEnd { get { Skip(); return _i >= _s.Length; } }
            public bool Comma() => Word(",");
            private void Skip() { while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++; }
            private bool Word(string w)
            {
                Skip();
                if (string.Compare(_s, _i, w, 0, w.Length, StringComparison.OrdinalIgnoreCase) != 0) return false;
                int e = _i + w.Length;
                if (char.IsLetter(w[0]) && e < _s.Length && char.IsLetter(_s[e])) return false;
                _i = e; return true;
            }
            public Func<int, bool> Or()
            {
                var a = And();
                while (Word("or") || Word("|")) { var x = a; var b = And(); a = i => x(i) || b(i); }
                return a;
            }
            private Func<int, bool> And()
            {
                var a = Factor();
                while (Word("and") || Word("&")) { var x = a; var b = Factor(); a = i => x(i) && b(i); }
                return a;
            }
            private Func<int, bool> Factor()
            {
                if (Word("!") || Word("not")) { var f = Factor(); return i => !f(i); }
                if (Word("("))
                {
                    var parts = new List<Func<int, bool>> { Or() };
                    while (Word(",")) parts.Add(Or());
                    if (!Word(")")) throw new FormatException($"Path mask element '{_s}': missing ')'.");
                    return i => parts.Any(q => q(i));
                }
                if (Word("["))
                {
                    // a range written like an interval: [0 To 5]
                    var inner = Or();
                    if (!Word("]")) throw new FormatException($"Path mask element '{_s}': missing ']'.");
                    return inner;
                }
                if (Word("?") || Word("*")) return _ => true;
                int a = Int();
                if (Word("to") || Word(".."))
                {
                    int b = Int();
                    int lo = Math.Min(a, b), hi = Math.Max(a, b);
                    return i => i >= lo && i <= hi;
                }
                return i => i == a;
            }
            private int Int()
            {
                Skip(); int st = _i;
                if (_i < _s.Length && (_s[_i] == '-' || _s[_i] == '+')) _i++;
                while (_i < _s.Length && char.IsDigit(_s[_i])) _i++;
                if (st == _i || !int.TryParse(_s.Substring(st, _i - st), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
                    throw new FormatException($"Path mask element '{_s}' could not be read.");
                return v;
            }
        }

        public bool Matches(DataPath p) => Match(p, 0, 0);

        private bool Match(DataPath p, int pi, int ti)
        {
            if (ti == _tokens.Count) return pi == p.Length;
            if (_star[ti])
            {
                for (int k = pi; k <= p.Length; k++)
                    if (Match(p, k, ti + 1)) return true;
                return false;
            }
            if (pi >= p.Length) return false;
            return _tokens[ti](p[pi]) && Match(p, pi + 1, ti + 1);
        }
    }

    public abstract class TreeUnaryNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("Tree", "T", "Data tree", Access.Tree, null, optional: true);
            DefineExtra();
            AddOutput<object>("Tree", "T", "Result", Access.Tree);
        }
        protected virtual void DefineExtra() { }
        protected abstract DataTree Op(DataTree t, SolveAccess da);
        protected override void Solve(SolveAccess da) => da.SetTree(0, Op(da.GetTree(0), da));
    }

    [Node("std.tree.collapse", "Collapse Tree", "Trees", "Structure", Description = "Moves all items into one branch.", Keywords = "flat merge")]
    public sealed class CollapseTreeNode : TreeUnaryNode
    {
        protected override void DefineExtra() => AddInput<string>("Path", "P", "Target path", Access.Tree, "{0}");
        protected override DataTree Op(DataTree t, SolveAccess da) => t.Collapse(da.GetTree(1).FirstItem is object o && DataPath.TryParse(DisplayFormatter.Format(o), out var p) ? p : DataPath.Root);
    }

    [Node("std.tree.separate", "Separate Items", "Trees", "Structure", Description = "Puts every item in its own branch.", Keywords = "branch each")]
    public sealed class SeparateItemsNode : TreeUnaryNode
    {
        protected override void DefineExtra() => AddInput<bool>("Skip Nulls", "N", "Do not create branches for nulls", Access.Tree, false);
        protected override DataTree Op(DataTree t, SolveAccess da) => t.Separate(da.GetTree(1).FirstItem is bool b && b);
    }

    [Node("std.tree.stripprefix", "Strip Shared Indices", "Trees", "Structure", Description = "Removes path indices shared by all branches (only the leading ones if 'Leading Only').", Keywords = "clean shorten simplify prefix common")]
    public sealed class SimplifyTreeNode : TreeUnaryNode
    {
        protected override void DefineExtra() => AddInput<bool>("Leading Only", "L", "Only remove shared indices at the start", Access.Tree, false);
        protected override DataTree Op(DataTree t, SolveAccess da) => t.Simplify(da.GetTree(1).FirstItem is bool b && b);
    }

    [Node("std.tree.droplast", "Drop Last Levels", "Trees", "Structure", Description = "Removes the last N path indices, merging branches.", Keywords = "collapse depth parent")]
    public sealed class TrimTreeNode : TreeUnaryNode
    {
        protected override void DefineExtra() => AddInput<int>("Depth", "D", "Indices to remove", Access.Tree, 1);
        protected override DataTree Op(DataTree t, SolveAccess da)
        {
            ValueConverter.TryConvert<int>(da.GetTree(1).FirstItem, out var d);
            return t.TrimDepth(d);
        }
    }

    [Node("std.tree.renumber", "Renumber Branches", "Trees", "Structure", Description = "Renames branches to {0},{1},... keeping their order.", Keywords = "reset paths")]
    public sealed class RenumberTreeNode : TreeUnaryNode
    {
        protected override DataTree Op(DataTree t, SolveAccess da) => t.Renumber();
    }

    [Node("std.tree.removeempty", "Remove Empty", "Trees", "Filter", Description = "Removes nulls and/or empty branches.", Keywords = "null empty remove")]
    public sealed class CleanTreeNode : TreeUnaryNode
    {
        protected override void DefineExtra()
        {
            AddInput<bool>("Remove Nulls", "N", "Remove null items", Access.Tree, true);
            AddInput<bool>("Remove Empty", "E", "Remove empty branches", Access.Tree, true);
        }
        protected override DataTree Op(DataTree t, SolveAccess da)
        {
            bool nulls = !(da.GetTree(1).FirstItem is bool b1) || b1;
            bool empty = !(da.GetTree(2).FirstItem is bool b2) || b2;
            var res = new DataTree();
            foreach (var kv in t)
            {
                var items = nulls ? kv.Value.Where(o => o != null).ToList() : kv.Value;
                if (empty && items.Count == 0) continue;
                res.AddRange(items, kv.Key);
            }
            return res;
        }
    }

    [Node("std.tree.droplevels", "Drop Path Levels", "Trees", "Structure", Description = "Removes indices from the front (positive) or back (negative) of all paths.", Keywords = "offset trim")]
    public sealed class ShiftPathsNode : TreeUnaryNode
    {
        protected override void DefineExtra() => AddInput<int>("Offset", "O", "Positive: remove from front, negative: remove from end", Access.Tree, 1);
        protected override DataTree Op(DataTree t, SolveAccess da)
        {
            ValueConverter.TryConvert<int>(da.GetTree(1).FirstItem, out var o);
            var res = new DataTree();
            foreach (var kv in t)
            {
                var p = kv.Key;
                DataPath np = o >= 0
                    ? (p.Length - o >= 1 ? p.SubPath(o, p.Length - o) : DataPath.Root)
                    : p.Trim(-o);
                res.AddRange(kv.Value, np);
            }
            return res;
        }
    }

    [Node("std.tree.transpose", "Transpose Tree", "Trees", "Structure", Description = "Swaps rows and columns of a two-level tree ({i}(j) -> {j}(i)).", Keywords = "transpose swap rows columns")]
    public sealed class FlipMatrixNode : TreeUnaryNode
    {
        protected override DataTree Op(DataTree t, SolveAccess da)
        {
            var res = new DataTree();
            var branches = t.Branches;
            if (branches.Count == 0) return res;
            var basePath = t.Paths[0].Length > 1 ? t.Paths[0].Parent() : null;
            int max = branches.Max(b => b.Count);
            for (int j = 0; j < max; j++)
            {
                var p = basePath == null ? new DataPath(j) : basePath.Append(j);
                foreach (var b in branches) res.Add(j < b.Count ? b[j] : null, p);
            }
            return res;
        }
    }

    [Node("std.tree.structure", "Tree Structure", "Trees", "Info", Description = "Paths, branch sizes and counts of a tree.", Keywords = "statistics paths count structure")]
    public sealed class TreeInfoNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("Tree", "T", "Data tree", Access.Tree, null, optional: true);
            AddOutput<DataPath>("Paths", "P", "Branch paths", Access.List);
            AddOutput<int>("Lengths", "L", "Items per branch", Access.List);
            AddOutput<int>("Branch Count", "B", "Number of branches");
            AddOutput<int>("Item Count", "N", "Total items");
        }
        protected override void Solve(SolveAccess da)
        {
            var t = da.GetTree(0);
            da.SetList(0, t.Paths); da.SetList(1, t.Branches.Select(b => b.Count)); da.Set(2, t.BranchCount); da.Set(3, t.DataCount);
        }
    }

    [Node("std.tree.getbranch", "Get Branch", "Trees", "Access", Description = "Returns a branch by path ({0;1}) or by index.", Keywords = "list path select")]
    public sealed class GetBranchNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("Tree", "T", "Data tree", Access.Tree);
            AddInput<object>("Path", "P", "Path like {0;1} or branch index", Access.Tree, 0);
            AddOutput<object>("Branch", "B", "Branch items", Access.Tree);
        }
        protected override void Solve(SolveAccess da)
        {
            var t = da.GetTree(0);
            var res = new DataTree();
            int k = 0;
            foreach (var sel in da.GetTree(1).AllData())
            {
                List<object> b = null;
                if (sel is string s && DataPath.TryParse(s, out var p) && s.Contains("{")) b = t.Branch(p);
                else if (sel is DataPath dp) b = t.Branch(dp);
                else if (ValueConverter.TryConvert<int>(sel, out var i))
                {
                    i = Idx.Resolve(i, t.BranchCount, false);
                    if (i >= 0) b = t.Branch(i);
                }
                if (b == null) da.Warn($"Branch '{DisplayFormatter.Format(sel)}' not found.");
                res.EnsureBranch(new DataPath(k));
                if (b != null) res.AddRange(b, new DataPath(k));
                k++;
            }
            da.SetTree(0, res);
        }
    }

    [Node("std.tree.filterpaths", "Filter By Path", "Trees", "Filter", Description = "Splits branches by path masks, e.g. {0;*} or {?;(0,2)}.", Keywords = "mask filter path")]
    public sealed class SplitTreeNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("Tree", "T", "Data tree", Access.Tree);
            AddInput<string>("Masks", "M", "Path masks", Access.Tree, "{0;*}");
            AddOutput<object>("Matching", "P", "Branches matching any mask", Access.Tree);
            AddOutput<object>("Rest", "N", "Other branches", Access.Tree);
        }
        protected override void Solve(SolveAccess da)
        {
            var t = da.GetTree(0);
            var masks = da.GetTree(1).AllData().Select(o => new PathMask(DisplayFormatter.Format(o))).ToList();
            var pos = new DataTree(); var neg = new DataTree();
            foreach (var kv in t) (masks.Any(m => m.Matches(kv.Key)) ? pos : neg).AddRange(kv.Value, kv.Key);
            da.SetTree(0, pos); da.SetTree(1, neg);
        }
    }

    [Node("std.tree.filtersize", "Filter By Size", "Trees", "Filter", Description = "Keeps branches whose item count is within [Min, Max] (Max < 0 = unlimited).", Keywords = "filter branch size")]
    public sealed class PruneTreeNode : TreeUnaryNode
    {
        protected override void DefineExtra()
        {
            AddInput<int>("Min", "N0", "Minimum item count", Access.Tree, 1);
            AddInput<int>("Max", "N1", "Maximum item count (-1 = no limit)", Access.Tree, -1);
        }
        protected override DataTree Op(DataTree t, SolveAccess da)
        {
            ValueConverter.TryConvert<int>(da.GetTree(1).FirstItem, out var min);
            int max = ValueConverter.TryConvert<int>(da.GetTree(2).FirstItem, out var mx) ? mx : -1;
            var res = new DataTree();
            foreach (var kv in t)
                if (kv.Value.Count >= min && (max < 0 || kv.Value.Count <= max)) res.AddRange(kv.Value, kv.Key);
            return res;
        }
    }

    [Node("std.tree.mappaths", "Map Paths", "Trees", "Structure",
        Description = "Rewrites paths with a pattern. Source like {A;B;C}, target like {A;C} or {B}(i) or {A;i} where i is the item index.",
        Keywords = "restructure lexical rename paths")]
    public sealed class RemapPathsNode : TreeUnaryNode
    {
        protected override void DefineExtra()
        {
            AddInput<string>("Source", "S", "Source patterns, e.g. {A;B} or {A;B}(i); several = several rules, the first matching rule wins", Access.Tree, "{A;B}");
            AddInput<string>("Target", "Tg", "Target patterns, e.g. {B;A}, {B;i}(A), {A;path_index}, {A;B+1}", Access.Tree, "{B;A}");
        }

        /// <summary>One mapping rule: source pattern {A;B}(i) and target pattern {B;i}(A).</summary>
        internal sealed class Rule
        {
            public List<string> Src, Tgt;
            public string SrcItem, TgtItem;
            public static Rule Parse(string src, string tgt)
            {
                var r = new Rule();
                (r.Src, r.SrcItem) = Split(src);
                (r.Tgt, r.TgtItem) = Split(tgt);
                return r;
            }

            private static (List<string>, string) Split(string s)
            {
                s = (s ?? "").Trim();
                string item = null;
                // path part: between the first '{' or '(' and the first '}' (tolerates "(A;B}")
                int close = s.IndexOf('}');
                string body = close >= 0 ? s.Substring(0, close) : s;
                body = body.TrimStart('{', '(').Trim();
                if (close >= 0)
                {
                    var rest = s.Substring(close + 1).Trim();
                    if (rest.StartsWith("(") && rest.EndsWith(")")) item = rest.Substring(1, rest.Length - 2).Trim();
                }
                var toks = body.Length == 0 ? new List<string>() : body.Split(';').Select(x => x.Trim()).ToList();
                return (toks, string.IsNullOrEmpty(item) ? null : item);
            }

            /// <summary>Binds variables when the path matches the source pattern.</summary>
            public bool Match(DataPath p, Dictionary<string, int> vars)
            {
                int star = Src.IndexOf("*");
                if (star < 0 && p.Length != Src.Count) return false;
                if (star >= 0 && p.Length < Src.Count - 1) return false;
                int tail = Src.Count - star - 1; // tokens after '*'
                for (int k = 0; k < Src.Count; k++)
                {
                    if (k == star) continue;
                    int pi = star >= 0 && k > star ? p.Length - (Src.Count - k) : k;
                    if (pi < 0 || pi >= p.Length) return false;
                    var tok = Src[k];
                    if (int.TryParse(tok, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) { if (p[pi] != n) return false; continue; }
                    vars[tok] = p[pi];
                }
                return true;
            }
        }

        private static int Eval(string tok, Dictionary<string, int> vars)
        {
            if (vars.TryGetValue(tok, out var v)) return v;
            if (int.TryParse(tok, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return n;
            var dv = vars.ToDictionary(x => x.Key, x => (double)x.Value, StringComparer.OrdinalIgnoreCase);
            return (int)Math.Round(ExpressionEvaluator.Evaluate(tok, dv));
        }

        private static List<string> Texts(DataTree t, string fallback)
        {
            var l = t.AllData().Where(o => o != null).Select(o => DisplayFormatter.Format(o)).Where(x => x.Length > 0).ToList();
            if (l.Count == 0) l.Add(fallback);
            return l;
        }

        protected override DataTree Op(DataTree t, SolveAccess da)
        {
            var srcs = Texts(da.GetTree(1), "{A;B}");
            var tgts = Texts(da.GetTree(2), "{B;A}");
            var rules = new List<Rule>();
            for (int k = 0; k < srcs.Count; k++) rules.Add(Rule.Parse(srcs[k], tgts[Math.Min(k, tgts.Count - 1)]));

            // collect placements; items with an explicit target index are placed at that index
            var placed = new SortedDictionary<DataPath, List<(int? idx, object item)>>();
            int pathIndex = 0, unmatched = 0;
            foreach (var kv in t)
            {
                var vars = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var rule = rules.FirstOrDefault(r => { vars.Clear(); return r.Match(kv.Key, vars); });
                if (rule == null)
                {
                    unmatched++;
                    if (!placed.TryGetValue(kv.Key, out var keep)) placed[kv.Key] = keep = new List<(int?, object)>();
                    keep.AddRange(kv.Value.Select(o => ((int?)null, o)));
                    pathIndex++;
                    continue;
                }
                vars["path_index"] = pathIndex++;
                var itemVar = rule.SrcItem ?? "i";
                bool perItem = rule.Tgt.Any(x => x.IndexOf(itemVar, StringComparison.OrdinalIgnoreCase) >= 0 && !vars.ContainsKey(x))
                               || (rule.TgtItem != null && rule.TgtItem != itemVar);
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    vars[itemVar] = i;
                    var path = rule.Tgt.Count == 0 ? DataPath.Root : new DataPath(rule.Tgt.Select(x => Eval(x, vars)).ToArray());
                    int? idx = rule.TgtItem != null && rule.TgtItem != itemVar ? Eval(rule.TgtItem, vars) : (int?)null;
                    if (!placed.TryGetValue(path, out var list)) placed[path] = list = new List<(int?, object)>();
                    list.Add((idx, kv.Value[i]));
                }
                if (kv.Value.Count == 0 && !perItem)
                {
                    vars[itemVar] = 0;
                    var path = rule.Tgt.Count == 0 ? DataPath.Root : new DataPath(rule.Tgt.Select(x => Eval(x, vars)).ToArray());
                    if (!placed.ContainsKey(path)) placed[path] = new List<(int?, object)>();
                }
                vars.Remove(itemVar);
            }
            if (unmatched > 0) da.Warn($"{unmatched} branches match no source pattern; kept unchanged.");

            var res = new DataTree();
            foreach (var kv in placed)
            {
                var b = res.EnsureBranch(kv.Key);
                var free = kv.Value.Where(x => x.idx == null).Select(x => x.item).ToList();
                var indexed = kv.Value.Where(x => x.idx != null && x.idx >= 0).ToList();
                if (indexed.Count == 0) { b.AddRange(free); continue; }
                int n = indexed.Max(x => x.idx.Value) + 1;
                var arr = new object[n];
                foreach (var x in indexed) arr[x.idx.Value] = x.item;
                b.AddRange(arr);
                b.AddRange(free);
            }
            return res;
        }
    }

    [Node("std.tree.reshape", "Reshape Like", "Trees", "Structure", Description = "Gives the data the branch structure of a guide tree (items are distributed in order).", Keywords = "restructure shape guide")]
    public sealed class MatchTreeNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("Data", "D", "Data (any structure)", Access.Tree);
            AddInput<object>("Guide", "G", "Guide tree", Access.Tree);
            AddOutput<object>("Tree", "T", "Data in guide structure", Access.Tree);
        }
        protected override void Solve(SolveAccess da)
        {
            var items = da.GetTree(0).AllData().ToList();
            var g = da.GetTree(1);
            var res = new DataTree(); int pos = 0;
            foreach (var kv in g)
            {
                var b = res.EnsureBranch(kv.Key);
                for (int i = 0; i < kv.Value.Count && pos < items.Count; i++) b.Add(items[pos++]);
            }
            if (pos < items.Count) da.Warn($"{items.Count - pos} items left over.");
            da.SetTree(0, res);
        }
    }

    [Node("std.tree.combine", "Combine Trees", "Trees", "Combine", Description = "Merges all inputs into one tree (equal paths are joined).", Keywords = "combine join append")]
    public sealed class MergeNode : Node, IVariableInputs
    {
        public int MinInputs => 1;
        public int MaxInputs => 50;

        protected override void DefinePorts()
        {
            AddInput<object>("D1", "D1", "Data", Access.Tree, null, optional: true);
            AddInput<object>("D2", "D2", "Data", Access.Tree, null, optional: true);
            AddOutput<object>("Result", "R", "Merged data", Access.Tree);
        }

        public InputPort CreateVariableInput(int index) => CreateInput<object>("D", "D", "Data", Access.Tree, null, true);

        protected override void RenameVariableInputs()
        {
            for (int i = 0; i < Inputs.Count; i++) { Inputs[i].Name = "D" + (i + 1); Inputs[i].NickName = Inputs[i].Name; }
        }

        protected override void Solve(SolveAccess da)
        {
            var t = new DataTree();
            for (int i = 0; i < Inputs.Count; i++) t.MergeWith(da.GetTree(i));
            da.SetTree(0, t);
        }
    }

    [Node("std.tree.inputbranches", "Inputs To Branches", "Trees", "Combine", Description = "Puts every input (collapsed) into its own branch {i}.", Keywords = "combine branches inputs")]
    public sealed class InputsToBranchesNode : Node, IVariableInputs
    {
        public int MinInputs => 1;
        public int MaxInputs => 50;

        protected override void DefinePorts()
        {
            AddInput<object>("B0", "B0", "Branch 0", Access.Tree, null, optional: true);
            AddInput<object>("B1", "B1", "Branch 1", Access.Tree, null, optional: true);
            AddInput<object>("B2", "B2", "Branch 2", Access.Tree, null, optional: true);
            AddOutput<object>("Result", "R", "Tree with one branch per input", Access.Tree);
        }

        public InputPort CreateVariableInput(int index) => CreateInput<object>("B", "B", "Branch", Access.Tree, null, true);

        protected override void RenameVariableInputs()
        {
            for (int i = 0; i < Inputs.Count; i++) { Inputs[i].Name = "B" + i; Inputs[i].NickName = Inputs[i].Name; }
        }

        protected override void Solve(SolveAccess da)
        {
            var t = new DataTree();
            for (int i = 0; i < Inputs.Count; i++) t.AddRange(da.GetTree(i).AllData().ToList(), new DataPath(i));
            da.SetTree(0, t);
        }
    }

    [Node("std.tree.itemat", "Get Item At Path", "Trees", "Access", Description = "Item at a path and index.", Keywords = "get element")]
    public sealed class TreeItemNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("Tree", "T", "Data tree", Access.Tree);
            AddInput<string>("Path", "P", "Branch path", Access.Tree, "{0}");
            AddInput<int>("Index", "i", "Item index", Access.Tree, 0);
            AddInput<bool>("Wrap", "W", "Wrap index", Access.Tree, false);
            AddOutput<object>("Item", "I", "Item", Access.Tree);
        }
        protected override void Solve(SolveAccess da)
        {
            var t = da.GetTree(0);
            var paths = da.GetTree(1).AllData().ToList();
            var idx = da.GetTree(2).AllData().ToList();
            bool wrap = da.GetTree(3).FirstItem is bool b && b;
            int n = Math.Max(paths.Count, idx.Count);
            var res = new DataTree();
            for (int k = 0; k < n; k++)
            {
                var ps = paths[Math.Min(k, paths.Count - 1)];
                DataPath p = ps as DataPath;
                if (p == null && !DataPath.TryParse(DisplayFormatter.Format(ps), out p)) { da.Warn($"Invalid path '{ps}'."); continue; }
                var br = t.Branch(p);
                if (br == null) { da.Warn($"Branch {p} not found."); continue; }
                ValueConverter.TryConvert<int>(idx[Math.Min(k, idx.Count - 1)], out var i);
                i = Idx.Resolve(i, br.Count, wrap);
                if (i < 0) { da.Warn("Index out of range."); continue; }
                res.Add(br[i], DataPath.Root);
            }
            da.SetTree(0, res);
        }
    }

    [Node("std.tree.makepath", "Make Path", "Trees", "Info", Description = "Creates a path from integers.", Keywords = "branch address")]
    public sealed class ConstructPathNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<int>("Indices", "I", "Path indices", Access.List);
            AddOutput<DataPath>("Path", "P", "Path");
        }
        protected override void Solve(SolveAccess da) => da.Set(0, new DataPath(da.GetList<int>(0)));
    }

    [Node("std.tree.pathindices", "Path Indices", "Trees", "Info", Description = "Indices of a path.", Keywords = "branch address")]
    public sealed class DeconstructPathNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<DataPath>("Path", "P", "Path");
            AddOutput<int>("Indices", "I", "Indices", Access.List);
        }
        protected override void Solve(SolveAccess da) => da.SetList(0, da.Get<DataPath>(0).Indices);
    }
}
