// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Parametrus.Core.Graph;
using Parametrus.Core.Nodes;
using Xunit;

namespace Parametrus.Editor.Avalonia.Tests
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
    
        private sealed class SleepHost : Node
        {
            public System.Action During;
            protected override void DefinePorts() => AddOutput<double>("Out", "O", "");
            protected override void Solve(SolveAccess da)
            {
                var d = During; During = null;
                if (d == null) { da.Set(0, 0.0); return; }
                Dispatcher.UIThread.Post(d);
                da.Set(0, SolveControl.Run(() => { Release.Wait(5000); return 1.0; }));
            }
            public readonly ManualResetEventSlim Release = new ManualResetEventSlim();
        }

        // the shared headless app may not have produced a frame yet: tick the render timer until there is one
        private static global::Avalonia.Media.Imaging.WriteableBitmap Frame(global::Avalonia.Controls.Window win)
        {
            for (int i = 0; i < 20; i++)
            {
                global::Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();
                var f = global::Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(win);
                if (f != null) return f;
            }
            return null;
        }

        private static byte[] Corner(global::Avalonia.Media.Imaging.WriteableBitmap bmp, global::Avalonia.Controls.Window win)
        {
            using var fb = bmp.Lock();
            int w = fb.Size.Width, h = fb.Size.Height, cw = w / 3, ch = h / 3;
            var all = new byte[fb.RowBytes * h];
            System.Runtime.InteropServices.Marshal.Copy(fb.Address, all, 0, all.Length);
            var res = new byte[cw * ch * 4];
            for (int y = 0; y < ch; y++)
                System.Array.Copy(all, (h - ch + y) * fb.RowBytes + (w - cw) * 4, res, y * cw * 4, cw * 4);
            return res;
        }

        [AvaloniaFact]
        public async Task LoadingWatermarkTurnsWhileTheHostWorks()
        {
            var canvas = new GraphCanvas();
            var win = new global::Avalonia.Controls.Window { Content = canvas, Width = 900, Height = 600 };
            win.Show();
            var g = new NodeGraph();
            var slow = g.Add(new SleepHost(), 0, 0);
            canvas.LoadGraph(g);
            var idle = Corner(Frame(win), win);
            byte[] a = null, b = null;
            string err = null;
            slow.During = async () => { try { await Inner(); } catch (System.Exception ex) { err = ex.ToString(); slow.Release.Set(); } };
            async Task Inner()
            {
                await Task.Delay(500);
                var fa = Frame(win); a = Corner(fa, win);
                var dir = System.Environment.GetEnvironmentVariable("PARAMETRUS_TEST_SHOTS");
                if (dir != null) fa.Save(System.IO.Path.Combine(dir, "solving-watermark.png"));
                await Task.Delay(250);
                b = Corner(Frame(win), win);
                slow.Release.Set();
            }
            canvas.Recompute();
            for (int i = 0; i < 100 && b == null && err == null; i++) await Task.Delay(20);
            Assert.Null(err);
            Assert.NotNull(a); Assert.NotNull(b);
            Assert.False(idle.SequenceEqual(a));                 // spinner shown while solving
            Assert.False(a.SequenceEqual(b));                    // and it turns
            // b is captured just before the host command is released: wait until the solution has really ended (otherwise
            // the spinner is still on screen on a slow machine), then until the canvas has redrawn without it
            for (int i = 0; i < 250 && canvas.IsSolving; i++) await Task.Delay(20);
            Assert.False(canvas.IsSolving);
            bool gone = false;
            for (int i = 0; i < 50 && !gone; i++)
            {
                await Task.Delay(20);
                gone = idle.SequenceEqual(Corner(Frame(win), win));
            }
            Assert.True(gone);                                   // gone afterwards
            canvas.IsDirty = false;
            win.Close();
        }
}
}
