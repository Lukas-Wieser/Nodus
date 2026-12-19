// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using Parametrus.Core.Graph;
using Parametrus.Core.Nodes;
using Xunit;

namespace Parametrus.Core.Tests
{
    public class SolveCancelTests
    {
        // passes its input on; the first one asks to cancel the solution (like a change during a host command)
        private sealed class Step : Node
        {
            public bool Cancel;
            public int Runs;
            protected override void DefinePorts()
            {
                AddInput<double>("In", "I", "", Access.Item, optional: true);
                AddOutput<double>("Out", "O", "");
            }
            protected override void Solve(SolveAccess da)
            {
                Runs++;
                if (Cancel) SolveControl.CancelRequested = true;
                da.Set(0, 1.0);
            }
        }

        [Fact]
        public void SolutionEndingIsRaisedOnceWhileStillSolving()
        {
            var g = new NodeGraph();
            var a = g.Add(new Step(), 0, 0);
            var b = g.Add(new Step(), 200, 0);
            g.Connect(a.Outputs[0], b.Inputs[0]);
            var thread = System.Threading.Thread.CurrentThread;
            int calls = 0; bool solving = false;
            Action h = () => { if (System.Threading.Thread.CurrentThread != thread) return; calls++; solving = SolveControl.IsSolving; };
            SolveControl.SolutionEnding += h;
            try
            {
                g.Solve();
                Assert.Equal(1, calls);
                Assert.True(solving);
                Assert.False(SolveControl.IsSolving);
            }
            finally { SolveControl.SolutionEnding -= h; }
        }

        [Fact]
        public void CancelStopsAtTheNextNodeAndLeavesTheRestExpired()
        {
            var g = new NodeGraph();
            var a = g.Add(new Step { Cancel = true }, 0, 0);
            var b = g.Add(new Step(), 200, 0);
            g.Connect(a.Outputs[0], b.Inputs[0]);
            Assert.Throws<SolveCancelledException>(() => g.Solve());
            Assert.False(a.IsExpired);
            Assert.True(b.IsExpired);
            Assert.Equal(0, b.Runs);
            Assert.False(SolveControl.CancelRequested);      // request ends with its solution
            a.Cancel = false;
            g.Solve();
            Assert.Equal(1, b.Runs);
            Assert.Equal(1, a.Runs);                          // a was not solved again
        }

        private sealed class Four : Node
        {
            protected override void DefinePorts() => AddOutput<double>("Out", "O", "", Access.List);
            protected override void Solve(SolveAccess da) => da.SetList(0, new[] { 1.0, 2.0, 3.0, 4.0 });
        }

        private sealed class Record : Node
        {
            public readonly System.Collections.Generic.List<SolveProgress> Seen = new System.Collections.Generic.List<SolveProgress>();
            protected override void DefinePorts() => AddInput<double>("In", "I", "", Access.Item);
            protected override void Solve(SolveAccess da) => Seen.Add(SolveControl.Progress);
        }

        [Fact]
        public void ProgressCountsNodesAndItemsOfTheSolution()
        {
            var g = new NodeGraph();
            var a = g.Add(new Four(), 0, 0);
            var r = new Record();
            g.Add(r, 200, 0);
            g.Connect(a.Outputs[0], r.Inputs[0]);
            g.Solve();
            Assert.Equal(4, r.Seen.Count);
            Assert.All(r.Seen, p => Assert.Equal(2, p.Total));
            Assert.Equal(new[] { 1.0, 1.25, 1.5, 1.75 }, r.Seen.ConvertAll(p => p.Done));
            Assert.Equal("1/4", r.Seen[0].Item);
            Assert.Equal(r.DisplayName + " (2/2) 4/4", r.Seen[3].ToString());
            Assert.Null(SolveControl.Progress);
        }

        [Fact]
        public void CancelOutsideASolutionIsIgnored()
        {
            SolveControl.CancelRequested = true;
            Assert.False(SolveControl.CancelRequested);
        }
    }
}
