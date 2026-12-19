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

namespace Parametrus.Editor.Avalonia
{
    /// <summary>
    /// How often each node type was added (Parametrus/user-settings.json, key "NodeUsage": { id: count }).
    /// Used to sort the node suggestions when a wire is dropped on empty canvas.
    /// </summary>
    public static class NodeUsage
    {
        private static Dictionary<string, int> _counts;
        /// <summary>Tests: no file access (counts stay in memory).</summary>
        public static bool InMemoryOnly { get; set; }

        private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Parametrus", "user-settings.json");

        private static Dictionary<string, int> Counts
        {
            get
            {
                if (_counts != null) return _counts;
                _counts = new Dictionary<string, int>();
                if (InMemoryOnly) return _counts;
                try
                {
                    if (File.Exists(FilePath) && JsonNode.Parse(File.ReadAllText(FilePath)) is JsonObject j && j["NodeUsage"] is JsonObject u)
                        foreach (var kv in u)
                            if (kv.Value is JsonValue v && v.TryGetValue<int>(out var c) && c > 0) _counts[kv.Key] = c;
                }
                catch { }
                return _counts;
            }
        }

        public static int Get(string id) => id != null && Counts.TryGetValue(id, out var c) ? c : 0;

        /// <summary>Counts one use of a node type and saves the counts.</summary>
        public static void Count(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            Counts[id] = Get(id) + 1;
            if (InMemoryOnly) return;
            try
            {
                var j = (File.Exists(FilePath) ? JsonNode.Parse(File.ReadAllText(FilePath)) as JsonObject : null) ?? new JsonObject();
                var u = new JsonObject();
                foreach (var kv in Counts.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.Ordinal)) u[kv.Key] = kv.Value;
                j["NodeUsage"] = u;
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath, j.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }

        /// <summary>Tests: forget the loaded counts.</summary>
        public static void Reset() => _counts = null;
    }

    /// <summary>A node that fits a dragged wire: which of its ports takes the wire and how well.</summary>
    public sealed class NodeSuggestion
    {
        public NodeInfo Info { get; set; }
        /// <summary>Index of the input (wire from an output) or output (wire from an input) of the new node.</summary>
        public int PortIndex { get; set; }
        public string PortName { get; set; }
        /// <summary>3 = exact type, 2 = fits, 1 = may fit.</summary>
        public int Score { get; set; }
        public int Uses { get; set; }

        public string Title => Info.Name;
        public string Detail => (PortName != null ? "→ " + PortName + "    " : "") + Info.Category + " › " + Info.Subcategory + (Uses > 0 ? $"    ({Uses}×)" : "");
    }

    /// <summary>Nodes that fit a dragged wire, most used first.</summary>
    public static class NodeSuggestions
    {
        private sealed class Signature { public List<(string Name, Type Type)> Ins = new(), Outs = new(); }
        private static readonly Dictionary<string, Signature> _sigs = new Dictionary<string, Signature>();

        private static Signature SignatureOf(NodeInfo info)
        {
            if (_sigs.TryGetValue(info.Id, out var s)) return s;
            s = null;
            try
            {
                var n = NodeRegistry.Create(info.Id);
                s = new Signature();
                foreach (var p in n.Inputs) s.Ins.Add((p.DisplayName, p.DataType));
                foreach (var p in n.Outputs) s.Outs.Add((p.DisplayName, p.DataType));
            }
            catch { }
            _sigs[info.Id] = s;
            return s;
        }

        /// <summary>Port lists of custom nodes can change: forget them (e.g. after editing a component).</summary>
        public static void ClearCache() => _sigs.Clear();

        private static int Score(Type from, Type to)
        {
            var c = PortCompatibility.Check(from, to);
            if (c == Compatibility.No) return 0;
            if (c == Compatibility.Maybe) return 1;
            var f = from == null ? null : Nullable.GetUnderlyingType(from) ?? from;
            var t = to == null ? null : Nullable.GetUnderlyingType(to) ?? to;
            bool generic = t == null || t == typeof(object) || (t == typeof(string) && f != typeof(string));
            return !generic && f != null && t.IsAssignableFrom(f) ? 3 : 2;
        }

        /// <summary>
        /// Nodes with a port that takes a wire from <paramref name="from"/>. Without <paramref name="query"/>: the
        /// <paramref name="max"/> best (most used, then exact type, then wire on the first port, then name); "may fit" only when nothing fits for sure.
        /// With a query: all matching nodes that fit or may fit.
        /// </summary>
        public static List<NodeSuggestion> For(Port from, string query = null, int max = 12)
        {
            var list = new List<NodeSuggestion>();
            if (from == null) return list;
            bool fromOut = from is OutputPort;
            bool search = !string.IsNullOrWhiteSpace(query);
            foreach (var info in NodeRegistry.All)
            {
                if (info.Hidden || (search && !info.Matches(query))) continue;
                var sig = SignatureOf(info);
                if (sig == null) continue;
                var ports = fromOut ? sig.Ins : sig.Outs;
                int best = 0, idx = -1;
                for (int i = 0; i < ports.Count; i++)
                {
                    var sc = fromOut ? Score(from.DataType, ports[i].Type) : Score(ports[i].Type, from.DataType);
                    if (sc > best) { best = sc; idx = i; }
                }
                if (best == 0) continue;
                list.Add(new NodeSuggestion { Info = info, PortIndex = idx, PortName = ports.Count > 1 ? ports[idx].Name : null, Score = best, Uses = NodeUsage.Get(info.Id) });
            }
            if (!search && list.Any(x => x.Score >= 2)) list.RemoveAll(x => x.Score < 2);
            return list.OrderByDescending(x => x.Uses).ThenByDescending(x => x.Score).ThenBy(x => x.PortIndex == 0 ? 0 : 1).ThenBy(x => x.Info.Name, StringComparer.OrdinalIgnoreCase)
                .Take(search ? Math.Max(max, 50) : max).ToList();
        }
    }
}
