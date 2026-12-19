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
using Parametrus.Core.Geometry;
using Parametrus.Core.Graph;

namespace Parametrus.Nodes.Standard
{
    /// <summary>Equality used by set operations: numbers rounded to 1e-9, points/vectors rounded, text ordinal, others by Equals.</summary>
    internal sealed class SetKeyComparer : IEqualityComparer<object>
    {
        public static readonly SetKeyComparer Instance = new SetKeyComparer();

        public static object Key(object o)
        {
            switch (o)
            {
                case null: return "<null>";
                case string s: return "s:" + s;
                case bool b: return b ? "b:1" : "b:0";
                case Point3 p: return string.Format(CultureInfo.InvariantCulture, "p:{0:0.######};{1:0.######};{2:0.######}", p.X, p.Y, p.Z);
                case Vector3 v: return string.Format(CultureInfo.InvariantCulture, "v:{0:0.######};{1:0.######};{2:0.######}", v.X, v.Y, v.Z);
            }
            if (o is IConvertible && Arith.Num(o, out var d)) return "n:" + Math.Round(d, 9).ToString("R", CultureInfo.InvariantCulture);
            return o;
        }

        public new bool Equals(object a, object b) => object.Equals(Key(a), Key(b));
        public int GetHashCode(object o) => Key(o).GetHashCode();
    }

    public abstract class SetBinaryNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("A", "A", "Set A", Access.List, null, optional: true);
            AddInput<object>("B", "B", "Set B", Access.List, null, optional: true);
            AddOutput<object>("Result", "R", "Resulting set", Access.List);
        }
        protected abstract IEnumerable<object> Op(List<object> a, List<object> b);
        protected override void Solve(SolveAccess da) => da.SetList(0, Op(da.GetRawList(0), da.GetRawList(1)));
    }

    [Node("std.set.union", "Union", "Logic & Sets", "Set Operations", Description = "Distinct items contained in A or B.", Keywords = "or combine")]
    public sealed class SetUnionNode : SetBinaryNode { protected override IEnumerable<object> Op(List<object> a, List<object> b) => a.Concat(b).Distinct(SetKeyComparer.Instance); }

    [Node("std.set.intersection", "Intersection", "Logic & Sets", "Set Operations", Description = "Distinct items contained in A and B.", Keywords = "and common")]
    public sealed class SetIntersectionNode : SetBinaryNode { protected override IEnumerable<object> Op(List<object> a, List<object> b) => a.Distinct(SetKeyComparer.Instance).Intersect(b, SetKeyComparer.Instance); }

    [Node("std.set.difference", "Difference", "Logic & Sets", "Set Operations", Description = "Items in A that are not in B.", Keywords = "minus except subtract")]
    public sealed class SetDifferenceNode : SetBinaryNode { protected override IEnumerable<object> Op(List<object> a, List<object> b) => a.Distinct(SetKeyComparer.Instance).Except(b, SetKeyComparer.Instance); }

    [Node("std.set.symdifference", "Symmetric Difference", "Logic & Sets", "Set Operations", Description = "Items in A or B but not in both.", Keywords = "xor symmetric difference")]
    public sealed class SetExclusiveNode : SetBinaryNode
    {
        protected override IEnumerable<object> Op(List<object> a, List<object> b)
        {
            var ha = new HashSet<object>(a, SetKeyComparer.Instance);
            var hb = new HashSet<object>(b, SetKeyComparer.Instance);
            return a.Where(x => !hb.Contains(x)).Concat(b.Where(x => !ha.Contains(x))).Distinct(SetKeyComparer.Instance);
        }
    }

    [Node("std.set.distinct", "Distinct", "Logic & Sets", "Sets", Description = "Unique items of a list plus a map from every original item to its unique index.", Keywords = "unique create set dedupe")]
    public sealed class DistinctNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("List", "L", "List", Access.List);
            AddOutput<object>("Set", "S", "Unique items", Access.List);
            AddOutput<int>("Map", "M", "Index of each original item in the set", Access.List);
            AddOutput<int>("Count", "N", "Occurrences per unique item", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.GetRawList(0);
            var set = new List<object>(); var counts = new List<int>(); var map = new List<int>();
            var lookup = new Dictionary<object, int>(SetKeyComparer.Instance);
            foreach (var o in l)
            {
                if (!lookup.TryGetValue(o ?? "<null>", out var i)) { i = set.Count; lookup[o ?? "<null>"] = i; set.Add(o); counts.Add(0); }
                counts[i]++; map.Add(i);
            }
            da.SetList(0, set); da.SetList(1, map); da.SetList(2, counts);
        }
    }

    [Node("std.set.contains", "Contains", "Logic & Sets", "Set Info", Description = "Tests whether a set contains an item.", Keywords = "member includes has")]
    public sealed class SetContainsNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("Set", "S", "Set", Access.List, null, optional: true);
            AddInput<object>("Item", "I", "Item");
            AddOutput<bool>("Contains", "B", "Item is member");
            AddOutput<int>("Index", "i", "First index (-1 if missing)");
        }
        protected override void Solve(SolveAccess da)
        {
            var s = da.GetRawList(0); var it = da.GetRaw(1);
            var i = s.FindIndex(x => SetKeyComparer.Instance.Equals(x, it));
            da.Set(0, i >= 0); da.Set(1, i);
        }
    }

    [Node("std.set.subset", "Is Subset", "Logic & Sets", "Set Info", Description = "Checks whether all items of A are in B.", Keywords = "includes superset")]
    public sealed class IsSubsetNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("A", "A", "Candidate subset", Access.List, null, optional: true);
            AddInput<object>("B", "B", "Superset", Access.List, null, optional: true);
            AddOutput<bool>("Subset", "S", "A ⊆ B");
            AddOutput<bool>("Equal", "E", "A and B contain the same items");
        }
        protected override void Solve(SolveAccess da)
        {
            var a = new HashSet<object>(da.GetRawList(0), SetKeyComparer.Instance);
            var b = new HashSet<object>(da.GetRawList(1), SetKeyComparer.Instance);
            da.Set(0, a.IsSubsetOf(b)); da.Set(1, a.SetEquals(b));
        }
    }

    [Node("std.set.groupby", "Group By Key", "Logic & Sets", "Sets", Description = "Groups values by equal keys into branches.", Keywords = "classify bucket categorize dictionary")]
    public sealed class GroupByKeyNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("Keys", "K", "Key per value", Access.List);
            AddInput<object>("Values", "V", "Values (defaults to keys)", Access.List, null, optional: true);
            AddOutput<object>("Keys", "K", "Unique keys", Access.List);
            AddOutput<object>("Groups", "G", "One branch per key", Access.Tree);
            AddOutput<int>("Indices", "I", "Original indices per key", Access.Tree);
        }
        protected override void Solve(SolveAccess da)
        {
            var keys = da.GetRawList(0); var vals = da.GetRawList(1);
            if (vals.Count == 0) vals = keys;
            var order = new List<object>();
            var groups = new Dictionary<object, List<int>>(SetKeyComparer.Instance);
            for (int i = 0; i < keys.Count; i++)
            {
                var k = keys[i] ?? "<null>";
                if (!groups.TryGetValue(k, out var g)) { g = new List<int>(); groups[k] = g; order.Add(keys[i]); }
                g.Add(i);
            }
            var tree = new DataTree(); var itree = new DataTree();
            for (int gi = 0; gi < order.Count; gi++)
            {
                var g = groups[order[gi] ?? "<null>"];
                tree.AddRange(g.Where(i => i < vals.Count).Select(i => vals[i]).ToList(), new DataPath(gi));
                itree.AddRange(g, new DataPath(gi));
            }
            da.SetList(0, order); da.SetTree(1, tree); da.SetTree(2, itree);
        }
    }
}
