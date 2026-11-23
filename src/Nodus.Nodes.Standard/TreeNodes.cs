using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Nodus.Core.Data;
using Nodus.Core.Graph;

namespace Nodus.Nodes.Standard
{
    /// <summary>
    /// Path mask: "{0;*}", "{?;2}", "{(0,2);1..3}". Tokens: number, ? (any single index), * (any number of indices),
    /// (a,b,c) alternatives, a..b inclusive range.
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
            if (s == "?" || s.Length == 0) return _ => true;
            if (s.StartsWith("(") && s.EndsWith(")"))
            {
                var parts = s.Substring(1, s.Length - 2).Split(',').Select(p => ParseToken(p.Trim())).ToList();
                return i => parts.Any(p => p(i));
            }
            var r = s.IndexOf("..", StringComparison.Ordinal);
            if (r > 0)
            {
                var a = int.Parse(s.Substring(0, r), CultureInfo.InvariantCulture);
                var b = int.Parse(s.Substring(r + 2), CultureInfo.InvariantCulture);
                return i => i >= Math.Min(a, b) && i <= Math.Max(a, b);
            }
            var v = int.Parse(s, CultureInfo.InvariantCulture);
            return i => i == v;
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

    [Node("std.tree.stripprefix", "Strip Common Prefix", "Trees", "Structure", Description = "Removes leading path indices shared by all branches.", Keywords = "clean shorten")]
    public sealed class SimplifyTreeNode : TreeUnaryNode
    {
        protected override DataTree Op(DataTree t, SolveAccess da) => t.Simplify();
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
            AddInput<string>("Source", "S", "Source pattern, e.g. {A;B}", Access.Tree, "{A;B}");
            AddInput<string>("Target", "Tg", "Target pattern, e.g. {B;A} or {A}(i)", Access.Tree, "{B;A}");
        }

        private static List<string> Tokens(string s)
        {
            var idx = s.IndexOf('}');
            var body = (idx >= 0 ? s.Substring(0, idx) : s).Trim().TrimStart('{');
            return body.Split(';').Select(x => x.Trim()).ToList();
        }

        protected override DataTree Op(DataTree t, SolveAccess da)
        {
            var src = Tokens(DisplayFormatter.Format(da.GetTree(1).FirstItem ?? "{A;B}"));
            var tgtStr = DisplayFormatter.Format(da.GetTree(2).FirstItem ?? "{A}");
            var tgt = Tokens(tgtStr);
            bool usesItem = tgt.Any(x => x == "i");
            var res = new DataTree();
            foreach (var kv in t)
            {
                if (kv.Key.Length != src.Count)
                {
                    da.Warn($"Path {kv.Key} does not match source pattern; kept unchanged.");
                    res.AddRange(kv.Value, kv.Key);
                    continue;
                }
                var vars = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int k = 0; k < src.Count; k++) vars[src[k]] = kv.Key[k];

                DataPath Build(int item)
                {
                    return new DataPath(tgt.Select(tok =>
                    {
                        if (tok == "i") return item;
                        if (vars.TryGetValue(tok, out var v)) return v;
                        if (int.TryParse(tok, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return n;
                        var dv = vars.ToDictionary(x => x.Key, x => (double)x.Value);
                        dv["i"] = item;
                        return (int)Math.Round(ExpressionEvaluator.Evaluate(tok, dv));
                    }).ToArray());
                }

                if (usesItem) for (int i = 0; i < kv.Value.Count; i++) res.Add(kv.Value[i], Build(i));
                else res.AddRange(kv.Value, Build(0));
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
