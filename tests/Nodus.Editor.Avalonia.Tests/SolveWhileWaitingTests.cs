// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Nodus.Core.Graph;
using Nodus.Core.Nodes;
using Xunit;

namespace Nodus.Editor.Avalonia.Tests
{
    public class SolveWhileWaitingTests
    {
        // stands in for a host command: slow work through SolveControl.Run
        private sealed class SlowHost : Node
        {
            public int Started, Finished;
            public System.Action During;
            protected override void DefinePorts() => AddOutput<double>("Out", "O", "");
            protected override void Solve(SolveAccess da)
            {
                Started++;
                var d = During; During = null;
                if (d != null) Dispatcher.UIThread.Post(d);           // runs while the solution waits
                da.Set(0, SolveControl.Run(() => { Thread.Sleep(300); return 1.0; }));
                Finished++;
            }
        }

        private sealed class After : Node
        {
            public int Runs;
            protected override void DefinePorts() { AddInput<double>("In", "I", "", Access.Item, optional: true); AddOutput<double>("Out", "O", ""); }
            protected override void Solve(SolveAccess da) { Runs++; SolveControl.Run(() => 0); da.Set(0, 2.0); }
        }

        [AvaloniaFact]
        public async Task EditWhileTheHostWorksCancelsAndSolvesAgain()
        {
            var canvas = new GraphCanvas();
            var win = new global::Avalonia.Controls.Window { Content = canvas };
            win.Show();
            var g = new NodeGraph();
            var slow = g.Add(new SlowHost(), 0, 0);
            var after = g.Add(new After(), 200, 0);
            g.Connect(slow.Outputs[0], after.Inputs[0]);
            canvas.LoadGraph(g);
            bool uiRan = false;
            slow.During = () => { uiRan = true; slow.Expire(); canvas.RequestSolve(); };   // user changes something
            canvas.SolveNow();
            Assert.True(uiRan);                                   // the UI thread was free during the host command
            Assert.True(canvas.LastSolveCancelled);
            Assert.Equal(0, after.Runs);                          // stopped before the next host command
            for (int i = 0; i < 100 && after.Runs == 0; i++) await Task.Delay(20);
            Assert.Equal(2, slow.Finished);                       // solved again after the change
            Assert.Equal(1, after.Runs);
            Assert.False(canvas.LastSolveCancelled);
            canvas.IsDirty = false;
            win.Close();
        }
    }
}
