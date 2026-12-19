// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Parametrus.Core.Graph
{
    public sealed class SolveReport
    {
        public int SolvedNodes { get; internal set; }
        public int Errors { get; internal set; }
        public int Warnings { get; internal set; }
        public TimeSpan Duration { get; internal set; }
        public override string ToString() => $"{SolvedNodes} nodes solved in {Duration.TotalMilliseconds:0} ms, {Errors} errors, {Warnings} warnings";
    }

    /// <summary>A document: nodes plus the wires between them. Solves expired nodes in topological order.</summary>
    public sealed class NodeGraph
    {
        private readonly List<Node> _nodes = new List<Node>();
        private bool _solving;

        public IReadOnlyList<Node> Nodes => _nodes;

        /// <summary>The node that owns this graph (a custom component instance), or null for a top-level graph.</summary>
        public Node Host { get; set; }

        /// <summary>The graph that contains <see cref="Host"/>.</summary>
        public NodeGraph ParentGraph => Host?.Graph;

        public Dictionary<string, string> Metadata { get; } = new Dictionary<string, string>();

        /// <summary>Visual groups of nodes (editor only, no effect on solving).</summary>
        public List<NodeGroup> Groups { get; } = new List<NodeGroup>();

        /// <summary>Raised when a node asks for a new solution (e.g. slider moved). The host decides when to call <see cref="Solve"/>.</summary>
        public event EventHandler SolveRequested;
        public event EventHandler<SolveReport> SolutionCompleted;
        public event EventHandler Changed;

        public bool IsSolving => _solving;

        public IEnumerable<Wire> Wires =>
            _nodes.SelectMany(n => n.Inputs).SelectMany(i => i.Sources.Select(s => new Wire(s, i)));

        public T Add<T>(T node, double x = double.NaN, double y = double.NaN) where T : Node
        {
            if (node.Graph == this) return node;
            if (node.Graph != null) throw new InvalidOperationException("Node already belongs to another graph.");
            if (_nodes.Any(n => n.Id == node.Id)) node.Id = Guid.NewGuid();
            if (!double.IsNaN(x)) node.X = x;
            if (!double.IsNaN(y)) node.Y = y;
            node.Graph = this;
            node.IsExpired = true;
            _nodes.Add(node);
            node.OnAdded(this);
            OnChanged();
            return node;
        }

        public void Remove(Node node) => Remove(node, true);

        /// <param name="notify">false = do not call <see cref="Node.OnRemoved"/> (closing/replacing a document must not delete model objects).</param>
        public void Remove(Node node, bool notify)
        {
            if (node.Graph != this) return;
            foreach (var i in node.Inputs) DisconnectAll(i);
            foreach (var o in node.Outputs) DisconnectAll(o);
            try { if (notify) node.OnRemoved(this); }
            finally
            {
                _nodes.Remove(node);
                node.Graph = null;
                foreach (var g in Groups) g.Members.Remove(node.Id);
                Groups.RemoveAll(g => g.Members.Count == 0);
                OnChanged();
            }
        }

        /// <summary>Removes all nodes without calling <see cref="Node.OnRemoved"/>.</summary>
        public void Clear()
        {
            foreach (var n in _nodes.ToList()) Remove(n, false);
        }

        public NodeGroup GroupOf(Node n) => Groups.FirstOrDefault(g => g.Members.Contains(n.Id));

        public Node Find(Guid id) => _nodes.FirstOrDefault(n => n.Id == id);

        /// <summary>Connects an output to an input. Returns false if the wire would create a cycle or already exists.</summary>
        public bool Connect(OutputPort source, InputPort target)
        {
            if (source == null || target == null) return false;
            if (source.Owner.Graph != this || target.Owner.Graph != this) throw new InvalidOperationException("Ports do not belong to this graph.");
            if (target.Sources.Contains(source)) return false;
            if (source.Owner == target.Owner || IsDownstream(target.Owner, source.Owner)) return false;
            target._sources.Add(source);
            source._targets.Add(target);
            Expire(target.Owner);
            OnChanged();
            return true;
        }

        /// <summary>Replaces all existing sources of <paramref name="target"/> with <paramref name="source"/>.</summary>
        public bool ConnectExclusive(OutputPort source, InputPort target)
        {
            DisconnectAll(target);
            return Connect(source, target);
        }

        public bool Disconnect(OutputPort source, InputPort target)
        {
            if (!target._sources.Remove(source)) return false;
            source._targets.Remove(target);
            Expire(target.Owner);
            OnChanged();
            return true;
        }

        public void DisconnectAll(InputPort target)
        {
            foreach (var s in target.Sources.ToList()) Disconnect(s, target);
        }

        public void DisconnectAll(OutputPort source)
        {
            foreach (var t in source.Targets.ToList()) Disconnect(source, t);
        }

        /// <summary>True if <paramref name="candidate"/> is reachable downstream from <paramref name="start"/> (or equal).</summary>
        public bool IsDownstream(Node start, Node candidate)
        {
            var seen = new HashSet<Node>();
            var stack = new Stack<Node>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                var n = stack.Pop();
                if (n == candidate) return true;
                if (!seen.Add(n)) continue;
                foreach (var o in n.Outputs)
                    foreach (var t in o.Targets) stack.Push(t.Owner);
            }
            return false;
        }

        /// <summary>source -> nodes that depend on it without a wire.</summary>
        private Dictionary<Node, List<Node>> HiddenTargets()
        {
            var d = new Dictionary<Node, List<Node>>();
            foreach (var n in _nodes)
                foreach (var src in n.HiddenSources(this))
                {
                    if (src == null || src == n || src.Graph != this) continue;
                    if (!d.TryGetValue(src, out var l)) d[src] = l = new List<Node>();
                    if (!l.Contains(n)) l.Add(n);
                }
            return d;
        }

        public IEnumerable<Node> Downstream(Node start)
        {
            var hidden = HiddenTargets();
            var seen = new HashSet<Node>();
            var stack = new Stack<Node>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                var n = stack.Pop();
                if (!seen.Add(n)) continue;
                yield return n;
                foreach (var o in n.Outputs)
                    foreach (var t in o.Targets) stack.Push(t.Owner);
                if (hidden.TryGetValue(n, out var ht)) foreach (var t in ht) stack.Push(t);
            }
        }

        public void Expire(Node node)
        {
            foreach (var n in Downstream(node)) n.IsExpired = true;
        }

        public void ExpireAll()
        {
            foreach (var n in _nodes) n.IsExpired = true;
        }

        public void RequestSolve() => SolveRequested?.Invoke(this, EventArgs.Empty);

        /// <summary>Nodes in dependency order (sources first).</summary>
        public List<Node> TopologicalOrder()
        {
            var hidden = HiddenTargets();
            var indeg = _nodes.ToDictionary(n => n, n => n.Inputs.Sum(i => i.Sources.Count));
            foreach (var l in hidden.Values) foreach (var t in l) indeg[t]++;
            var queue = new Queue<Node>(_nodes.Where(n => indeg[n] == 0));
            var order = new List<Node>(_nodes.Count);
            while (queue.Count > 0)
            {
                var n = queue.Dequeue();
                order.Add(n);
                foreach (var o in n.Outputs)
                    foreach (var t in o.Targets)
                        if (--indeg[t.Owner] == 0) queue.Enqueue(t.Owner);
                if (hidden.TryGetValue(n, out var ht))
                    foreach (var t in ht)
                        if (--indeg[t] == 0) queue.Enqueue(t);
            }
            if (order.Count != _nodes.Count) throw new InvalidOperationException("Graph contains a cycle (check wires and remote sender/receiver names).");
            return order;
        }

        /// <summary>Solves all expired nodes. Re-entrant calls are ignored.</summary>
        public SolveReport Solve()
        {
            var report = new SolveReport();
            if (_solving) return report;
            _solving = true;
            var sw = Stopwatch.StartNew();
            SolveControl.Enter();
            try
            {
                var todo = TopologicalOrder().Where(n => n.IsExpired).ToList();
                foreach (var n in todo)
                {
                    if (!n.IsExpired) continue;
                    SolveControl.ThrowIfCancelled();
                    SolveControl.ReportNode(report.SolvedNodes, todo.Count, n.DisplayName);
                    NodeSolver.Run(n);
                    report.SolvedNodes++;
                }
                foreach (var n in _nodes)
                {
                    if (n.State == NodeState.Error) report.Errors++;
                    else if (n.State == NodeState.Warning) report.Warnings++;
                }
            }
            finally
            {
                SolveControl.Exit();     // before _solving: deferred host work at the end must not start a nested solution
                _solving = false;
                report.Duration = sw.Elapsed;
            }
            SolutionCompleted?.Invoke(this, report);
            return report;
        }

        /// <summary>Expires everything and solves.</summary>
        public SolveReport Recompute()
        {
            ExpireAll();
            return Solve();
        }

        internal void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);
    }
}
