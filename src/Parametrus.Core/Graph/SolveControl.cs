// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Parametrus.Core.Graph
{
    /// <summary>The running solution was cancelled (by the user or because the graph changed).</summary>
    public sealed class SolveCancelledException : Exception
    {
        public SolveCancelledException() : base("Solution cancelled.") { }
    }

    /// <summary>
    /// Cancelling a running solution and waiting for slow work (e.g. a command in the host program) without blocking the
    /// editor. The editor installs <see cref="Wait"/>; checks happen between nodes and before each host command.
    /// </summary>
    public static class SolveControl
    {
        // per thread: the editor solves on its UI thread (host commands wait in a nested message loop), tests solve in parallel
        // the cancel flag lives in an object so worker threads of the same solution (see Capture/Adopt) can share it
        internal sealed class CancelState { public volatile bool Cancel; }
        [ThreadStatic] private static CancelState _state;
        [ThreadStatic] private static int _depth;
        [ThreadStatic] private static bool _worker;
        private static CancelState State => _state ?? (_state = new CancelState());
        private static bool _cancel { get => State.Cancel; set => State.Cancel = value; }

        /// <summary>A solution is running (graph solves can nest: components).</summary>
        public static bool IsSolving => _depth > 0;

        internal static void Enter() => _depth++;

        /// <summary>
        /// Raised when the outermost solution ends, while <see cref="IsSolving"/> is still true (host commands can still be
        /// cancelled): deferred host work such as one document recompute instead of one per node.
        /// </summary>
        public static event Action SolutionEnding;

        // progress of the outermost solution (nested component graphs do not report)
        [ThreadStatic] private static int _nodesDone, _nodesTotal;
        [ThreadStatic] private static double _nodeFraction;
        [ThreadStatic] private static string _nodeName, _itemText;

        /// <summary>Progress of the running solution for host programs (e.g. FreeCAD's status bar); null when none runs.</summary>
        public static SolveProgress Progress => _depth > 0 && _nodesTotal > 0
            ? new SolveProgress(_nodesDone + _nodeFraction, _nodesTotal, _nodeName, _itemText) : null;

        internal static void ReportNode(int done, int total, string name)
        {
            if (_depth != 1) return;
            _nodesDone = done; _nodesTotal = total; _nodeName = name; _nodeFraction = 0; _itemText = null;
        }

        /// <summary>Item <paramref name="item"/> of <paramref name="items"/> in branch <paramref name="branch"/> of <paramref name="branches"/> of the node being solved.</summary>
        internal static void ReportItem(int branch, int branches, int item, int items)
        {
            if (_depth != 1 || _nodesTotal == 0) return;
            branches = Math.Max(branches, 1); items = Math.Max(items, 1);
            _nodeFraction = (branch + (double)item / items) / branches;
            _itemText = branches > 1 ? $"{branch + 1}/{branches}" : items > 1 ? $"{item + 1}/{items}" : null;
        }

        internal static void Exit()
        {
            if (_depth == 1 && SolutionEnding is Action h)
                RunParallel(h.GetInvocationList().Cast<Action>().Select(a => (Action)(() =>
                {
                    try { a(); } catch (Exception) { /* a failing handler must not break the solution */ }
                })).ToList());
            if (_depth == 1) { _nodesDone = _nodesTotal = 0; _nodeName = _itemText = null; _nodeFraction = 0; }
            if (--_depth <= 0) { _depth = 0; _cancel = false; }   // the request ends with the solution it was meant for
        }

        /// <summary>Set to stop the running solution at the next node or host command (ignored when none runs).</summary>
        public static bool CancelRequested { get => _cancel; set => _cancel = value && _depth > 0; }

        public static void ThrowIfCancelled()
        {
            if (_cancel && _depth > 0) throw new SolveCancelledException();
        }

        /// <summary>Runs slow work and returns its result; the editor keeps its window responsive meanwhile. Null = run directly.</summary>
        public static Func<Func<object>, object> Wait { get; set; }

        public static T Run<T>(Func<T> work)
        {
            var w = Wait;
            return w == null || _worker ? work() : (T)w(() => work());   // a worker thread has no window to keep alive
        }

        /// <summary>The state of the running solution that worker threads of it need (cancel flag, progress).</summary>
        public sealed class Fork
        {
            internal CancelState State; internal int Done, Total; internal double Fraction; internal string Node, Item;
        }

        /// <summary>Captures the running solution so that <see cref="Adopt"/> can join worker threads to it.</summary>
        public static Fork Capture() => new Fork { State = State, Done = _nodesDone, Total = _nodesTotal, Fraction = _nodeFraction, Node = _nodeName, Item = _itemText };

        /// <summary>
        /// Makes the calling thread a worker of the captured solution: it sees the same cancel request and progress, host
        /// commands run directly on it. Dispose at the end of the thread's work.
        /// </summary>
        public static IDisposable Adopt(Fork fork)
        {
            _state = fork.State; _depth = 1; _worker = true;
            _nodesDone = fork.Done; _nodesTotal = fork.Total; _nodeFraction = fork.Fraction; _nodeName = fork.Node; _itemText = fork.Item;
            return new AdoptScope();
        }

        private sealed class AdoptScope : IDisposable
        {
            public void Dispose()
            {
                _depth = 0; _worker = false; _state = null;
                _nodesDone = _nodesTotal = 0; _nodeName = _itemText = null; _nodeFraction = 0;
            }
        }

        /// <summary>
        /// Runs the actions at the same time, one thread each, and waits for all (the editor stays responsive). A single action
        /// runs on the calling thread. The first exception is rethrown after all have finished; a cancel request wins.
        /// </summary>
        public static void RunParallel(IReadOnlyList<Action> actions)
        {
            if (actions.Count == 0) return;
            if (actions.Count == 1) { actions[0](); return; }
            var fork = Capture();
            var tasks = actions.Select(a => Task.Factory.StartNew(() =>
            {
                using (Adopt(fork)) a();
            }, TaskCreationOptions.LongRunning)).ToArray();
            Run(() => { try { Task.WaitAll(tasks); } catch (AggregateException) { /* inspected below */ } return 0; });
            var failed = tasks.Where(t => t.IsFaulted).Select(t => t.Exception.InnerException).ToList();
            var cancelled = failed.OfType<SolveCancelledException>().FirstOrDefault();
            if (cancelled != null) throw cancelled;
            if (failed.Count > 0) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failed[0]).Throw();
        }
    }

    /// <summary>Progress of a solution: <see cref="Done"/> of <see cref="Total"/> nodes (fractional within the current node).</summary>
    public sealed class SolveProgress
    {
        public SolveProgress(double done, int total, string node, string item) { Done = done; Total = total; Node = node; Item = item; }
        public double Done { get; }
        public int Total { get; }
        /// <summary>Display name of the node being solved.</summary>
        public string Node { get; }
        /// <summary>Item or branch of that node ("37/252"), null for single items.</summary>
        public string Item { get; }

        public override string ToString() => $"{Node} ({System.Math.Min((int)Done + 1, Total)}/{Total})" + (Item != null ? " " + Item : "");
    }
}
