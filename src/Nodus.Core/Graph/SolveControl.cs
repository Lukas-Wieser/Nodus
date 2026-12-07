// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;

namespace Nodus.Core.Graph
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
        [ThreadStatic] private static bool _cancel;
        [ThreadStatic] private static int _depth;

        /// <summary>A solution is running (graph solves can nest: components).</summary>
        public static bool IsSolving => _depth > 0;

        internal static void Enter() => _depth++;

        /// <summary>
        /// Raised when the outermost solution ends, while <see cref="IsSolving"/> is still true (host commands can still be
        /// cancelled): deferred host work such as one document recompute instead of one per node.
        /// </summary>
        public static event Action SolutionEnding;

        internal static void Exit()
        {
            if (_depth == 1 && SolutionEnding is Action h)
                foreach (Action a in h.GetInvocationList())
                {
                    try { a(); } catch (Exception) { /* a failing handler must not break the solution */ }
                }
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
            return w == null ? work() : (T)w(() => work());
        }
    }
}
