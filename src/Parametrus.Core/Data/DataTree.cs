// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Parametrus.Core.Data
{
    /// <summary>
    /// Hierarchical data container: an ordered set of branches, each addressed by a <see cref="DataPath"/>
    /// and holding a list of items (items may be null).
    /// </summary>
    public sealed class DataTree : IEnumerable<KeyValuePair<DataPath, List<object>>>
    {
        private readonly SortedDictionary<DataPath, List<object>> _branches = new SortedDictionary<DataPath, List<object>>();

        public DataTree() { }

        public static DataTree Empty => new DataTree();

        public static DataTree FromItem(object item, DataPath path = null)
        {
            var t = new DataTree();
            t.Add(item, path ?? DataPath.Root);
            return t;
        }

        public static DataTree FromList(IEnumerable items, DataPath path = null)
        {
            var t = new DataTree();
            t.AddRange(items, path ?? DataPath.Root);
            return t;
        }

        /// <summary>Creates a tree with one branch per item ({0;i} style, as given by <paramref name="basePath"/>).</summary>
        public static DataTree FromBranches(IEnumerable<IEnumerable> branches, DataPath basePath = null)
        {
            var t = new DataTree();
            int i = 0;
            foreach (var b in branches)
            {
                var p = basePath == null ? new DataPath(i) : basePath.Append(i);
                t.EnsureBranch(p);
                if (b != null) t.AddRange(b, p);
                i++;
            }
            return t;
        }

        public int BranchCount => _branches.Count;
        public int DataCount => _branches.Values.Sum(b => b.Count);
        public bool IsEmpty => _branches.Count == 0 || DataCount == 0;
        public IReadOnlyList<DataPath> Paths => _branches.Keys.ToList();
        public IReadOnlyList<List<object>> Branches => _branches.Values.ToList();

        public bool HasPath(DataPath path) => _branches.ContainsKey(path);

        public List<object> EnsureBranch(DataPath path)
        {
            if (!_branches.TryGetValue(path, out var list))
            {
                list = new List<object>();
                _branches[path] = list;
            }
            return list;
        }

        public List<object> Branch(DataPath path) => _branches.TryGetValue(path, out var l) ? l : null;
        public List<object> Branch(int index) => _branches.Values.ElementAt(index);
        public DataPath Path(int index) => _branches.Keys.ElementAt(index);

        public void Add(object item, DataPath path) => EnsureBranch(path).Add(item);

        public void AddRange(IEnumerable items, DataPath path)
        {
            var b = EnsureBranch(path);
            if (items == null) return;
            foreach (var o in items) b.Add(o);
        }

        public void RemoveBranch(DataPath path) => _branches.Remove(path);
        public void Clear() => _branches.Clear();

        /// <summary>Merges all branches of <paramref name="other"/> into this tree (equal paths are concatenated).</summary>
        public void MergeWith(DataTree other)
        {
            if (other == null) return;
            foreach (var kv in other._branches) AddRange(kv.Value, kv.Key);
        }

        public IEnumerable<object> AllData() => _branches.Values.SelectMany(b => b);

        public object FirstItem => AllData().FirstOrDefault();

        public DataTree Duplicate()
        {
            var t = new DataTree();
            foreach (var kv in _branches) t._branches[kv.Key] = new List<object>(kv.Value);
            return t;
        }

        /// <summary>All items in a single branch.</summary>
        public DataTree Collapse(DataPath target = null)
        {
            var t = new DataTree();
            t.EnsureBranch(target ?? DataPath.Root);
            t.AddRange(AllData().ToList(), target ?? DataPath.Root);
            return t;
        }

        /// <summary>Every item gets its own branch: {path;i}.</summary>
        public DataTree Separate(bool skipNulls = false)
        {
            var t = new DataTree();
            foreach (var kv in _branches)
            {
                if (kv.Value.Count == 0) { t.EnsureBranch(kv.Key); continue; }
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    if (skipNulls && kv.Value[i] == null) continue;
                    t.Add(kv.Value[i], kv.Key.Append(i));
                }
            }
            return t;
        }

        /// <summary>Removes the leading indices that all paths share, as long as paths remain distinct and non-empty.</summary>
        public DataTree Simplify() => Simplify(false);

        /// <summary>
        /// Removes path indices that are the same in all branches. With <paramref name="leadingOnly"/>
        /// only the shared start is removed; otherwise every shared position is removed. At least one index remains
        /// (a single branch keeps its first index).
        /// </summary>
        public DataTree Simplify(bool leadingOnly)
        {
            if (_branches.Count == 0) return new DataTree();
            var paths = _branches.Keys.ToList();
            int minLen = paths.Min(p => p.Length);
            var drop = new bool[minLen];
            if (paths.Count == 1)
            {
                // a single branch keeps its first index (GH: {1;0} -> {1})
                for (int i = 1; i < minLen; i++) drop[i] = true;
            }
            else
            {
                for (int i = 0; i < minLen; i++)
                {
                    int v = paths[0][i];
                    bool same = paths.All(p => p[i] == v);
                    if (!same) { if (leadingOnly) break; continue; }
                    drop[i] = true;
                }
            }
            if (!drop.Any(d => d)) return Duplicate();
            var t = new DataTree();
            foreach (var kv in _branches)
            {
                var keep = new List<int>();
                for (int i = 0; i < kv.Key.Length; i++) if (i >= minLen || !drop[i]) keep.Add(kv.Key[i]);
                if (keep.Count == 0) keep.Add(kv.Key[kv.Key.Length - 1]);
                t.AddRange(kv.Value, new DataPath(keep.ToArray()));
            }
            return t;
        }

        /// <summary>Reverses the items in every branch.</summary>
        public DataTree ReverseLists()
        {
            var t = new DataTree();
            foreach (var kv in _branches)
            {
                var l = new List<object>(kv.Value);
                l.Reverse();
                t._branches[kv.Key] = l;
            }
            return t;
        }

        /// <summary>Moves branches <paramref name="depth"/> levels up, merging siblings (negative depth not allowed).</summary>
        public DataTree TrimDepth(int depth)
        {
            var t = new DataTree();
            foreach (var kv in _branches) t.AddRange(kv.Value, kv.Key.Trim(depth));
            return t;
        }

        /// <summary>Renumbers paths to {0},{1},... keeping order.</summary>
        public DataTree Renumber(DataPath basePath = null)
        {
            var t = new DataTree();
            int i = 0;
            foreach (var kv in _branches)
            {
                var p = basePath == null ? new DataPath(i) : basePath.Append(i);
                t.EnsureBranch(p);
                t.AddRange(kv.Value, p);
                i++;
            }
            return t;
        }

        public DataTree Select(Func<object, object> map)
        {
            var t = new DataTree();
            foreach (var kv in _branches)
            {
                var b = t.EnsureBranch(kv.Key);
                foreach (var o in kv.Value) b.Add(map(o));
            }
            return t;
        }

        public IEnumerator<KeyValuePair<DataPath, List<object>>> GetEnumerator() => _branches.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public string ToDisplayString(int maxItemsPerBranch = 50, int maxBranches = 100, Func<object, string> format = null)
        {
            format = format ?? (o => o == null ? "<null>" : DisplayFormatter.Format(o));
            var sb = new StringBuilder();
            int bi = 0;
            foreach (var kv in _branches)
            {
                if (bi++ >= maxBranches) { sb.AppendLine($"... ({_branches.Count - maxBranches} more branches)"); break; }
                sb.AppendLine($"{kv.Key} ({kv.Value.Count})");
                for (int i = 0; i < kv.Value.Count && i < maxItemsPerBranch; i++)
                    sb.AppendLine($"  {i}: {format(kv.Value[i])}");
                if (kv.Value.Count > maxItemsPerBranch) sb.AppendLine($"  ... ({kv.Value.Count - maxItemsPerBranch} more)");
            }
            return sb.ToString().TrimEnd();
        }

        public override string ToString() => $"Tree ({BranchCount} branches, {DataCount} items)";
    }
}
