// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using Parametrus.Core.Data;
using Parametrus.Core.Geometry;
using Parametrus.Core.Graph;

namespace Parametrus.Nodes.Standard
{
    internal static class Idx
    {
        /// <summary>Resolves an index with optional wrapping and negative indices (-1 = last). Returns -1 if out of range.</summary>
        public static int Resolve(int index, int count, bool wrap)
        {
            if (count == 0) return -1;
            if (wrap) return ((index % count) + count) % count;
            if (index < 0) index += count;
            return index >= 0 && index < count ? index : -1;
        }
    }

    [Node("std.list.count", "Count Items", "Lists", "Info", Description = "Number of items in a list.", Keywords = "count size")]
    public sealed class ListLengthNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("List", "L", "List", Access.List, null, optional: true);
            AddOutput<int>("Length", "N", "Item count");
        }
        protected override void Solve(SolveAccess da) => da.Set(0, da.GetRawList(0).Count);
    }

    [Node("std.list.getitem", "Get Item", "Lists", "Access", Description = "Item at an index. Negative indices count from the end.", Keywords = "get index element pick")]
    public sealed class ListItemNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("List", "L", "List", Access.List);
            AddInput<int>("Index", "i", "Item index", Access.Item, 0);
            AddInput<bool>("Wrap", "W", "Wrap indices outside the range", Access.Item, false);
            AddOutput<object>("Item", "I", "Item");
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.GetRawList(0);
            var i = Idx.Resolve(da.Get<int>(1), l.Count, da.GetOrDefault(2, false));
            if (i < 0) { da.Warn("Index out of range."); return; }
            da.Set(0, l[i]);
        }
    }

    [Node("std.list.firstlast", "First And Last", "Lists", "Access", Description = "First and last item of a list.", Keywords = "start end head tail")]
    public sealed class FirstLastNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("List", "L", "List", Access.List);
            AddOutput<object>("First", "F", "First item");
            AddOutput<object>("Last", "E", "Last item");
            AddOutput<object>("Inner", "I", "Items without first and last", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.GetRawList(0);
            if (l.Count == 0) return;
            da.Set(0, l[0]); da.Set(1, l[l.Count - 1]);
            da.SetList(2, l.Skip(1).Take(Math.Max(0, l.Count - 2)));
        }
    }

    [Node("std.list.slice", "Slice", "Lists", "Modify", Description = "Items from Start with given Count.", Keywords = "slice range take skip")]
    public sealed class SubListNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("List", "L", "List", Access.List);
            AddInput<int>("Start", "S", "First index (negative = from end)", Access.Item, 0);
            AddInput<int>("Count", "N", "Number of items (-1 = to end)", Access.Item, -1);
            AddOutput<object>("List", "L", "Sub list", Access.List);
            AddOutput<object>("Rest", "R", "Remaining items", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.GetRawList(0);
            var s = da.Get<int>(1); if (s < 0) s += l.Count; s = Math.Max(0, Math.Min(l.Count, s));
            var n = da.Get<int>(2); if (n < 0 || s + n > l.Count) n = l.Count - s;
            da.SetList(0, l.GetRange(s, n));
            da.SetList(1, l.Take(s).Concat(l.Skip(s + n)));
        }
    }

    [Node("std.list.reverseorder", "Reverse Order", "Lists", "Modify", Description = "Reverses the item order.", Keywords = "flip invert")]
    public sealed class ReverseListNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("List", "L", "List", Access.List, null, optional: true);
            AddOutput<object>("List", "L", "Reversed list", Access.List);
        }
        protected override void Solve(SolveAccess da) { var l = da.GetRawList(0); l.Reverse(); da.SetList(0, l); }
    }

    [Node("std.list.sortitems", "Sort Items", "Lists", "Modify", Description = "Sorts keys (numbers or text) and reorders an optional value list in sync.", Keywords = "order sort by")]
    public sealed class SortListNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("Keys", "K", "Sort keys", Access.List);
            AddInput<object>("Values", "V", "Values sorted like the keys", Access.List, null, optional: true);
            AddInput<bool>("Descending", "D", "Sort descending", Access.Item, false).IsSetting = true;
            AddOutput<object>("Keys", "K", "Sorted keys", Access.List);
            AddOutput<object>("Values", "V", "Sorted values", Access.List);
            AddOutput<int>("Indices", "I", "Original indices", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var keys = da.GetRawList(0);
            var vals = da.GetRawList(1);
            var idx = Enumerable.Range(0, keys.Count).ToList();
            // stable sort
            idx = idx.OrderBy(i => keys[i], Comparer<object>.Create((a, b) => Compare.Cmp(a, b, 0))).ThenBy(i => i).ToList();
            if (da.GetOrDefault(2, false)) idx.Reverse();
            da.SetList(0, idx.Select(i => keys[i]));
            if (vals.Count > 0)
            {
                if (vals.Count != keys.Count) da.Warn("Values and keys have different lengths.");
                da.SetList(1, idx.Where(i => i < vals.Count).Select(i => vals[i]));
            }
            da.SetList(2, idx);
        }
    }

    [Node("std.list.rotate", "Rotate List", "Lists", "Modify", Description = "Offsets items by a number of positions.", Keywords = "rotate offset cycle")]
    public sealed class ShiftListNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("List", "L", "List", Access.List);
            AddInput<int>("Shift", "S", "Offset (positive = items move towards the start)", Access.Item, 1);
            AddInput<bool>("Wrap", "W", "Wrap items around", Access.Item, true);
            AddOutput<object>("List", "L", "Shifted list", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.GetRawList(0); var s = da.Get<int>(1); var w = da.GetOrDefault(2, true);
            var n = l.Count;
            if (n == 0) { da.SetList(0, l); return; }
            var res = new List<object>();
            for (int i = 0; i < n; i++)
            {
                var j = i + s;
                if (w) res.Add(l[((j % n) + n) % n]);
                else if (j >= 0 && j < n) res.Add(l[j]);
            }
            da.SetList(0, res);
        }
    }

    [Node("std.list.insertat", "Insert At", "Lists", "Modify", Description = "Inserts items at indices.", Keywords = "add")]
    public sealed class InsertItemsNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("List", "L", "List", Access.List, null, optional: true);
            AddInput<object>("Items", "I", "Items to insert", Access.List, null, optional: true);
            AddInput<int>("Indices", "i", "Insertion indices (in the original list); none = list unchanged", Access.List, null, optional: true);
            AddOutput<object>("List", "L", "Result", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.GetRawList(0); var items = da.GetRawList(1);
            // null / empty indices or items: nothing to insert, the list passes through unchanged
            var idx = da.GetList<int>(2);     // nulls are skipped
            if (idx.Count == 0 || items.Count == 0) { da.SetList(0, l); return; }
            var pairs = items.Select((it, k) => (it, at: idx[Math.Min(k, idx.Count - 1)])).ToList();
            // insert from the back so indices refer to the original list
            foreach (var p in pairs.Select((p, k) => (p.it, p.at, k)).OrderByDescending(p => p.at).ThenByDescending(p => p.k))
            {
                var at = p.at < 0 ? p.at + l.Count + 1 : p.at;
                at = Math.Max(0, Math.Min(l.Count, at));
                l.Insert(at, p.it);
            }
            da.SetList(0, l);
        }
    }

    [Node("std.list.replaceat", "Replace At", "Lists", "Modify", Description = "Replaces items at indices.", Keywords = "set update")]
    public sealed class ReplaceItemsNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("List", "L", "List", Access.List);
            AddInput<object>("Items", "I", "Replacement items", Access.List);
            AddInput<int>("Indices", "i", "Indices", Access.List);
            AddInput<bool>("Wrap", "W", "Wrap indices", Access.Item, false);
            AddOutput<object>("List", "L", "Result", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.GetRawList(0); var items = da.GetRawList(1); var idx = da.GetList<int>(2); var w = da.GetOrDefault(3, false);
            for (int k = 0; k < idx.Count; k++)
            {
                if (items.Count == 0) break;
                var i = Idx.Resolve(idx[k], l.Count, w);
                if (i < 0) { da.Warn($"Index {idx[k]} out of range."); continue; }
                l[i] = items[Math.Min(k, items.Count - 1)];
            }
            da.SetList(0, l);
        }
    }

    [Node("std.list.removeat", "Remove At", "Lists", "Filter", Description = "Removes items at the given indices.", Keywords = "delete index drop")]
    public sealed class RemoveItemsNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("List", "L", "List", Access.List);
            AddInput<int>("Indices", "i", "Indices to remove", Access.List);
            AddInput<bool>("Wrap", "W", "Wrap indices", Access.Item, false);
            AddOutput<object>("List", "L", "Remaining items", Access.List);
            AddOutput<object>("Removed", "R", "Removed items", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.GetRawList(0); var w = da.GetOrDefault(2, false);
            var rm = new HashSet<int>(da.GetList<int>(1).Select(i => Idx.Resolve(i, l.Count, w)).Where(i => i >= 0));
            da.SetList(0, l.Where((o, i) => !rm.Contains(i)));
            da.SetList(1, l.Where((o, i) => rm.Contains(i)));
        }
    }

    [Node("std.list.filter", "Filter By Pattern", "Lists", "Filter", Description = "Keeps items where the (repeating) boolean pattern is true.", Keywords = "mask pattern select where")]
    public sealed class FilterByPatternNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("List", "L", "List", Access.List);
            AddInput<bool>("Pattern", "P", "Boolean mask (repeats)", Access.List);
            AddOutput<object>("True", "T", "Items where pattern is true", Access.List);
            AddOutput<object>("False", "F", "Items where pattern is false", Access.List);
            AddOutput<int>("True Indices", "Ti", "Indices of kept items", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.GetRawList(0); var p = da.GetList<bool>(1);
            if (p.Count == 0) throw new SkipIterationException("Empty pattern.");
            var t = new List<object>(); var f = new List<object>(); var ti = new List<int>();
            for (int i = 0; i < l.Count; i++)
            {
                if (p[i % p.Count]) { t.Add(l[i]); ti.Add(i); } else f.Add(l[i]);
            }
            da.SetList(0, t); da.SetList(1, f); da.SetList(2, ti);
        }
    }

    [Node("std.list.indexof", "Index Of", "Lists", "Info", Description = "Indices where an item occurs in a list.", Keywords = "find search member position")]
    public sealed class IndexOfNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("List", "L", "List", Access.List);
            AddInput<object>("Item", "I", "Item to look for");
            AddOutput<int>("Indices", "i", "All indices", Access.List);
            AddOutput<int>("First", "F", "First index (-1 if not found)");
            AddOutput<bool>("Found", "B", "Item found");
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.GetRawList(0); var it = da.GetRaw(1);
            var res = Enumerable.Range(0, l.Count).Where(i => Compare.Cmp(l[i], it, 1e-9) == 0).ToList();
            da.SetList(0, res); da.Set(1, res.Count > 0 ? res[0] : -1); da.Set(2, res.Count > 0);
        }
    }

    [Node("std.list.removenulls", "Remove Nulls", "Lists", "Filter", Description = "Removes null items (and optionally empty texts).", Keywords = "null remove empty")]
    public sealed class CleanListNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("List", "L", "List", Access.List, null, optional: true);
            AddInput<bool>("Empty Text", "E", "Also remove empty texts", Access.Item, true);
            AddOutput<object>("List", "L", "Cleaned list", Access.List);
            AddOutput<int>("Removed Indices", "R", "Indices that were removed", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.GetRawList(0); var e = da.GetOrDefault(1, true);
            bool Bad(object o) => o == null || (e && o is string s && s.Trim().Length == 0);
            da.SetList(0, l.Where(o => !Bad(o)));
            da.SetList(1, Enumerable.Range(0, l.Count).Where(i => Bad(l[i])));
        }
    }

    [Node("std.list.splitat", "Split At Index", "Lists", "Modify", Description = "Splits a list at an index into two lists.", Keywords = "divide cut")]
    public sealed class SplitListNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("List", "L", "List", Access.List);
            AddInput<int>("Index", "i", "Split index", Access.Item, 1);
            AddOutput<object>("A", "A", "Items before index", Access.List);
            AddOutput<object>("B", "B", "Items from index", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.GetRawList(0); var i = da.Get<int>(1); if (i < 0) i += l.Count; i = Math.Max(0, Math.Min(l.Count, i));
            da.SetList(0, l.Take(i)); da.SetList(1, l.Skip(i));
        }
    }

    [Node("std.list.chunk", "Chunk List", "Lists", "Modify", Description = "Splits a list into chunks; the sizes list repeats its last value. A size of 0 gives an empty chunk.", Keywords = "chunk group batch split")]
    public sealed class PartitionListNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("List", "L", "List", Access.List);
            AddInput<int>("Size", "S", "Chunk sizes", Access.List, 2);
            AddOutput<object>("Chunks", "C", "Chunks (one branch each)", Access.Tree);
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.GetRawList(0); var sizes = da.GetList<int>(1);
            if (sizes.Count == 0 || sizes.Any(s => s < 0) || sizes[sizes.Count - 1] == 0) throw new SkipIterationException("Sizes must not be negative and the last size must be positive.");
            // a size of 0 gives an empty chunk
            var t = new DataTree(); int pos = 0, k = 0;
            while (pos < l.Count)
            {
                var n = sizes[Math.Min(k, sizes.Count - 1)];
                var path = new DataPath(k);
                t.EnsureBranch(path);
                t.AddRange(l.Skip(pos).Take(n).ToList(), path);
                pos += n; k++;
            }
            da.SetTree(0, t);
        }
    }

    [Node("std.list.splitmask", "Split By Mask", "Lists", "Filter", Description = "Sends items to A or B according to a (repeating) boolean pattern.", Keywords = "split route pattern")]
    public sealed class DispatchNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("List", "L", "List", Access.List);
            AddInput<bool>("Pattern", "P", "Pattern (repeats)", Access.List, true);
            AddOutput<object>("A", "A", "Items for true", Access.List);
            AddOutput<object>("B", "B", "Items for false", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.GetRawList(0); var p = da.GetList<bool>(1);
            if (p.Count == 0) throw new SkipIterationException("Empty pattern.");
            da.SetList(0, l.Where((o, i) => p[i % p.Count]));
            da.SetList(1, l.Where((o, i) => !p[i % p.Count]));
        }
    }

    [Node("std.list.repeatto", "Repeat To Length", "Lists", "Create", Description = "Repeats a list pattern until a length is reached.", Keywords = "fill cycle")]
    public sealed class RepeatDataNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("Data", "D", "Pattern", Access.List);
            AddInput<int>("Length", "L", "Target length", Access.Item, 10);
            AddOutput<object>("Data", "D", "Repeated data", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.GetRawList(0); var n = da.Get<int>(1);
            if (l.Count == 0) return;
            da.SetList(0, Enumerable.Range(0, Math.Max(0, n)).Select(i => l[i % l.Count]));
        }
    }

    [Node("std.list.repeateach", "Repeat Each", "Lists", "Create", Description = "Duplicates every item (or the whole list) N times.", Keywords = "copy repeat")]
    public sealed class DuplicateDataNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("Data", "D", "Data", Access.List);
            AddInput<int>("Number", "N", "Number of copies", Access.Item, 2);
            AddInput<bool>("Keep Order", "O", "true: ABAB, false: AABB", Access.Item, true);
            AddOutput<object>("Data", "D", "Duplicated data", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.GetRawList(0); var n = Math.Max(0, da.Get<int>(1)); var order = da.GetOrDefault(2, true);
            var res = new List<object>();
            if (order) for (int k = 0; k < n; k++) res.AddRange(l);
            else foreach (var o in l) for (int k = 0; k < n; k++) res.Add(o);
            da.SetList(0, res);
        }
    }

    [Node("std.list.interleave", "Interleave", "Lists", "Modify", Description = "Interleaves the lists A, B, ... following an index pattern (default 0,1).", Keywords = "alternate merge zip alternate")]
    public sealed class InterleaveNode : Node, IVariableInputs
    {
        public int MinInputs => 3;
        public int MaxInputs => 21;

        protected override void DefinePorts()
        {
            AddInput<int>("Pattern", "P", "Stream index pattern, e.g. 0,1 or 0,0,1", Access.List, null, optional: true);
            AddInput<object>("A", "A", "Stream 0", Access.List, null, optional: true);
            AddInput<object>("B", "B", "Stream 1", Access.List, null, optional: true);
            AddOutput<object>("List", "L", "Interleaved", Access.List);
        }

        public InputPort CreateVariableInput(int index) => CreateInput<object>("S", "S", "Stream", Access.List, null, true);

        protected override void RenameVariableInputs()
        {
            for (int i = 1; i < Inputs.Count; i++) { var n = ((char)('A' + i - 1)).ToString(); Inputs[i].Name = n; Inputs[i].NickName = n; Inputs[i].Description = $"Stream {i - 1}"; }
        }

        protected override void Solve(SolveAccess da)
        {
            var streams = Enumerable.Range(1, Inputs.Count - 1).Select(i => new Queue<object>(da.GetRawList(i))).ToList();
            var p = da.GetList<int>(0);
            if (p.Count == 0) p = Enumerable.Range(0, streams.Count).ToList();
            var res = new List<object>();
            int k = 0, idle = 0;
            while (streams.Any(s => s.Count > 0) && idle < p.Count)
            {
                var si = p[k++ % p.Count];
                if (si >= 0 && si < streams.Count && streams[si].Count > 0) { res.Add(streams[si].Dequeue()); idle = 0; }
                else idle++;
            }
            da.SetList(0, res);
        }
    }

    [Node("std.list.combinations", "Combinations", "Lists", "Create", Description = "All combinations of A and B (cartesian product).", Keywords = "cartesian product pairs")]
    public sealed class CombinationsNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("A", "A", "List A", Access.List);
            AddInput<object>("B", "B", "List B", Access.List);
            AddOutput<object>("A", "A", "A per combination", Access.List);
            AddOutput<object>("B", "B", "B per combination", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var a = da.GetRawList(0); var b = da.GetRawList(1);
            da.SetList(0, a.SelectMany(x => b.Select(_ => x)));
            da.SetList(1, a.SelectMany(_ => b));
        }
    }

    public enum AlignMode { Longest, Shortest, Pad }

    [Node("std.list.align", "Align Lists", "Lists", "Modify", Description = "Makes two lists the same length (repeat last, trim, or pad with nulls).", Keywords = "match longest shortest")]
    public sealed class AlignListsNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("A", "A", "List A", Access.List, null, optional: true);
            AddInput<object>("B", "B", "List B", Access.List, null, optional: true);
            AddInput<AlignMode>("Mode", "M", "Longest, Shortest, Pad", Access.Item, "Longest");
            AddOutput<object>("A", "A", "Aligned A", Access.List);
            AddOutput<object>("B", "B", "Aligned B", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var a = da.GetRawList(0); var b = da.GetRawList(1); var m = da.GetOrDefault(2, AlignMode.Longest);
            int n = m == AlignMode.Shortest ? Math.Min(a.Count, b.Count) : Math.Max(a.Count, b.Count);
            List<object> Fit(List<object> l) => Enumerable.Range(0, n).Select(i => i < l.Count ? l[i] : (m == AlignMode.Pad || l.Count == 0 ? null : l[l.Count - 1])).ToList();
            da.SetList(0, Fit(a)); da.SetList(1, Fit(b));
        }
    }

    [Node("std.list.pairs", "Consecutive Pairs", "Lists", "Create", Description = "Pairs each item with the next one (optionally closing the loop).", Keywords = "segments adjacent neighbours")]
    public sealed class ConsecutivePairsNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("List", "L", "List", Access.List);
            AddInput<bool>("Closed", "C", "Pair last with first", Access.Item, false);
            AddOutput<object>("A", "A", "Current items", Access.List);
            AddOutput<object>("B", "B", "Next items", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.GetRawList(0); var c = da.GetOrDefault(1, false);
            int n = c ? l.Count : l.Count - 1;
            if (n <= 0) return;
            da.SetList(0, Enumerable.Range(0, n).Select(i => l[i]));
            da.SetList(1, Enumerable.Range(0, n).Select(i => l[(i + 1) % l.Count]));
        }
    }
}
