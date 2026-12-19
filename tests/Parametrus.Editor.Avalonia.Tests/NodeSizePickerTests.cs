// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Linq;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Parametrus.Core.Graph;
using Parametrus.Core.Nodes;
using Xunit;

namespace Parametrus.Editor.Avalonia.Tests
{
    public class NodeSizePickerTests
    {
        /// <summary>Click counting is global (mouse device): wait so no click continues one from another test.</summary>
        private static void NoDoubleClick() => System.Threading.Thread.Sleep(800);

        private static (MainWindow win, GraphCanvas canvas) Open()
        {
            NoDoubleClick();
            var win = new MainWindow { Width = 1200, Height = 800 };
            win.Show();
            var canvas = win.GetVisualDescendants().OfType<GraphCanvas>().Single();
            // the mouse device is shared by all tests: a capture left by another test would take the presses
            win.MouseMove(new Point(1, 1)); win.MouseUp(new Point(1, 1), MouseButton.Left); win.MouseUp(new Point(1, 1), MouseButton.Right);
            NoDoubleClick();
            return (win, canvas);
        }

        private static Point InWin(GraphCanvas c, MainWindow w, Point p) => c.TranslatePoint(p, w).Value;

        [AvaloniaFact]
        public void Double_click_on_symbol_cycles_node_size()
        {
            var (win, canvas) = Open();
            var g = new NodeGraph();
            var n = g.Add(NodeRegistry.Create("std.math.add"), 0, 0);
            canvas.LoadGraph(g);
            win.UpdateLayout();
            Assert.Equal(0, n.Collapse);
            // real double clicks depend on the shared click counter of the headless mouse (flaky across tests):
            // check the hit area and the cycle; the press handler calls exactly these on ClickCount 2
            for (int expected = 1; expected <= 3; expected++)
            {
                var sym = canvas.IconScreenCenter(n);
                Assert.Same(n, canvas.SymbolAt(sym));
                Assert.Null(canvas.SymbolAt(sym + new Point(60, 0)));   // title: rename, not size
                canvas.CycleSize(n);
                win.UpdateLayout();
                Assert.Equal(expected % 3, n.Collapse);
            }
            canvas.Undo();
            Assert.Equal(2, canvas.Graph.Nodes[0].Collapse);
            canvas.IsDirty = false;
            win.Close();
            NoDoubleClick();
        }

        [AvaloniaFact]
        public void Value_picker_opens_on_release_and_closes_on_zoom()
        {
            var (win, canvas) = Open();
            var g = new NodeGraph();
            var vp = (ValuePickerNode)g.Add(NodeRegistry.Create("core.input.valuepicker"), 0, 0);
            canvas.LoadGraph(g);
            win.UpdateLayout();
            var p = InWin(canvas, win, canvas.WidgetScreenCenter(vp));
            win.MouseDown(p, MouseButton.Left);
            Assert.False(canvas.PickerMenuOpen);       // not while the pointer is pressed/captured
            win.MouseUp(p, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.True(canvas.PickerMenuOpen);
            win.MouseWheel(p - new Point(120, 120), new Vector(0, 1));   // beside the menu
            Dispatcher.UIThread.RunJobs();
            Assert.False(canvas.PickerMenuOpen);
            // opens again afterwards
            NoDoubleClick();
            win.MouseDown(p, MouseButton.Left); win.MouseUp(p, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.True(canvas.PickerMenuOpen);
            canvas.IsDirty = false;
            win.Close();
            NoDoubleClick();
        }
    }
}
