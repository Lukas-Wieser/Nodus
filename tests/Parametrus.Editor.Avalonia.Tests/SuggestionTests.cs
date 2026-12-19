// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Parametrus.Core.Graph;
using Parametrus.Core.Nodes;
using Xunit;

namespace Parametrus.Editor.Avalonia.Tests
{
    /// <summary>Node suggestions for a wire dropped on empty canvas, node hover, quick entry in the node search, light colours.</summary>
    public class SuggestionTests
    {
        private static NodeInfo Info(string id) => NodeRegistry.All.First(i => i.Id == id);

        private static void Shot(global::Avalonia.Media.Imaging.Bitmap frame, string name)
        {
            var dir = System.Environment.GetEnvironmentVariable("PARAMETRUS_SCREENSHOTS");
            if (!string.IsNullOrEmpty(dir) && frame != null) frame.Save(Path.Combine(dir, name));
        }

        [AvaloniaFact]
        public void Suggestions_fit_the_wire_and_put_the_most_used_first()
        {
            NodeUsage.Reset();
            var slider = NodeRegistry.Create("core.input.slider");
            var list = NodeSuggestions.For(slider.Outputs[0]);
            Assert.NotEmpty(list);
            Assert.All(list, x => Assert.True(x.Score >= 2));
            Assert.DoesNotContain(list, x => x.Info.Hidden);
            for (int i = 0; i < 3; i++) NodeUsage.Count("std.math.sin");
            NodeUsage.Count("std.math.add");
            list = NodeSuggestions.For(slider.Outputs[0]);
            Assert.Equal("std.math.sin", list[0].Info.Id);
            Assert.Equal("std.math.add", list[1].Info.Id);
            Assert.Equal(3, list[0].Uses);
            // search: all fitting nodes that match
            var search = NodeSuggestions.For(slider.Outputs[0], "round");
            Assert.Contains(search, x => x.Info.Id == "std.math.round");
            // wire from an input: nodes with a fitting output
            var add = NodeRegistry.Create("std.math.add");
            var back = NodeSuggestions.For(add.Inputs[0], "slider");
            Assert.Contains(back, x => x.Info.Id == "core.input.slider");
            NodeUsage.Reset();
        }

        [AvaloniaFact]
        public void Wire_dropped_on_empty_canvas_offers_nodes_and_connects_the_choice()
        {
            NodeUsage.Reset();
            var win = new MainWindow { Width = 1000, Height = 650 };
            win.Show();
            var canvas = win.GetVisualDescendants().OfType<GraphCanvas>().Single();
            var g = new NodeGraph();
            var slider = g.Add(NodeRegistry.Create("core.input.slider"), 0, 0);
            g.Add(NodeRegistry.Create("std.math.add"), 0, 160);
            canvas.LoadGraph(g);
            canvas.ZoomToFit();
            win.UpdateLayout();
            canvas.ZoomToFit();
            var off = canvas.TranslatePoint(new Point(0, 0), win) ?? new Point(0, 0);
            var from = canvas.PortScreenPosition(slider.Outputs[0]) + off;
            var drop = from + new Point(160, 30);
            win.MouseMove(from);
            win.MouseDown(from, MouseButton.Left);
            for (int i = 1; i <= 5; i++) win.MouseMove(from + (drop - from) * (i / 5.0));
            win.MouseUp(drop, MouseButton.Left);
            var view = canvas.SuggestionsView;
            Assert.NotNull(view);
            Assert.NotEmpty(view.Items);
            ColorSettings.Preview("dark", ColorSettings.UserCanvas, ColorSettings.UserNode, ColorSettings.UserRibbon);
            Shot(win.CaptureRenderedFrame(), "wire-suggestions.png");
            ColorSettings.Preview("light", ColorSettings.UserCanvas, ColorSettings.UserNode, ColorSettings.UserRibbon);
            win.CaptureRenderedFrame();
            Shot(win.CaptureRenderedFrame(), "wire-suggestions-light.png");
            ColorSettings.Preview("dark", ColorSettings.UserCanvas, ColorSettings.UserNode, ColorSettings.UserRibbon);

            var sg = NodeSuggestions.For(slider.Outputs[0], "multiply").First(x => x.Info.Id == "std.math.multiply");
            var n = canvas.AddSuggested(slider.Outputs[0], sg, new Point(400, 40));
            Assert.NotNull(n);
            Assert.Contains(n, g.Nodes);
            Assert.Contains(n.Inputs[sg.PortIndex].Sources, w => w == slider.Outputs[0]);
            Assert.Equal(1, NodeUsage.Get("std.math.multiply"));
            canvas.Undo();
            Assert.Equal(2, canvas.Graph.Nodes.Count);     // node and wire are one undo step
            canvas.IsDirty = false;
            win.Close();
            NodeUsage.Reset();
        }

        private static void SetState(Node n, NodeState st) => typeof(Node).GetProperty("State").SetValue(n, st);

        [AvaloniaFact]
        public void Click_places_a_node_where_the_mouse_is_and_escape_cancels()
        {
            var win = new MainWindow { Width = 1000, Height = 650 };
            win.Show();
            var canvas = win.GetVisualDescendants().OfType<GraphCanvas>().Single();
            var g = new NodeGraph();
            var a = g.Add(NodeRegistry.Create("std.math.add"), 0, 0);
            var b = g.Add(NodeRegistry.Create("std.math.add"), 0, 140);
            var c = g.Add(NodeRegistry.Create("std.math.add"), 0, 280);
            var d = g.Add(NodeRegistry.Create("std.math.add"), 200, 0);
            canvas.LoadGraph(g);
            canvas.ZoomToFit();
            win.UpdateLayout();
            canvas.ZoomToFit();
            canvas.IsDirty = false;
            int before = canvas.Graph.Nodes.Count;
            canvas.BeginPlace(Info("std.math.multiply"));
            Assert.True(canvas.IsPlacing);
            var off = canvas.TranslatePoint(new Point(0, 0), win) ?? new Point(0, 0);
            win.MouseMove(off + new Point(500, 300));
            Assert.Equal(before, canvas.Graph.Nodes.Count);          // nothing added until the click
            { var rtb = new global::Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(616, 452)); rtb.Render(canvas); Shot(rtb, "place-ghost.png"); }
            win.MouseDown(off + new Point(500, 300), MouseButton.Left);
            win.MouseUp(off + new Point(500, 300), MouseButton.Left);
            Assert.False(canvas.IsPlacing);
            Assert.Equal(before + 1, canvas.Graph.Nodes.Count);
            // Esc and right click cancel
            canvas.BeginPlace(Info("std.math.multiply"));
            win.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Assert.False(canvas.IsPlacing);
            canvas.BeginPlace(Info("std.math.multiply"));
            win.MouseDown(off + new Point(300, 300), MouseButton.Right);
            win.MouseUp(off + new Point(300, 300), MouseButton.Right);
            Assert.False(canvas.IsPlacing);
            Assert.Equal(before + 1, canvas.Graph.Nodes.Count);
            canvas.IsDirty = false;
            win.Close();
        }

        [AvaloniaFact]
        public void Selected_nodes_and_nodes_with_errors_look_different()
        {
            var win = new MainWindow { Width = 1000, Height = 650 };
            win.Show();
            var canvas = win.GetVisualDescendants().OfType<GraphCanvas>().Single();
            var g = new NodeGraph();
            var ok = g.Add(NodeRegistry.Create("std.math.add"), 0, 0);
            var sel = g.Add(NodeRegistry.Create("std.math.add"), 200, 0);
            var err = g.Add(NodeRegistry.Create("std.math.add"), 400, 0);
            var warn = g.Add(NodeRegistry.Create("std.math.add"), 600, 0);
            var both = g.Add(NodeRegistry.Create("std.math.add"), 800, 0);
            SetState(err, NodeState.Error); SetState(warn, NodeState.Warning); SetState(both, NodeState.Error);
            canvas.LoadGraph(g);
            canvas.SetSelection(sel, both);
            canvas.ZoomToFit();
            win.UpdateLayout();
            canvas.ZoomToFit();
            foreach (var style in new[] { "Classic", "Flat", "Soft", "Outline" })
                foreach (var mode in new[] { "dark", "light" })
                {
                    UiSettings.SetNodeStyle(style);
                    ColorSettings.Preview(mode, ColorSettings.UserCanvas, ColorSettings.UserNode, ColorSettings.UserRibbon);
                    SetState(err, NodeState.Error); SetState(warn, NodeState.Warning); SetState(both, NodeState.Error);     // a re-solve resets them
                    canvas.InvalidateVisual();
                    Shot(win.CaptureRenderedFrame(), $"state-{style.ToLower()}-{mode}.png");
                }
            UiSettings.SetNodeStyle("Classic");
            ColorSettings.Preview("dark", ColorSettings.UserCanvas, ColorSettings.UserNode, ColorSettings.UserRibbon);
            canvas.IsDirty = false;
            win.Close();
        }

        [AvaloniaFact]
        public void Hovering_a_node_highlights_it()
        {
            var win = new MainWindow { Width = 1000, Height = 600 };
            win.Show();
            var canvas = win.GetVisualDescendants().OfType<GraphCanvas>().Single();
            var g = new NodeGraph();
            var a = g.Add(NodeRegistry.Create("std.math.add"), 0, 0);
            g.Add(NodeRegistry.Create("std.math.multiply"), 220, 0);
            canvas.LoadGraph(g);
            canvas.ZoomToFit();
            win.UpdateLayout();
            canvas.ZoomToFit();
            var off = canvas.TranslatePoint(new Point(0, 0), win) ?? new Point(0, 0);
            var head = canvas.PortScreenPosition(a.Inputs[0]) + off + new Point(30, -28);
            Assert.Null(canvas.HoveredNode);
            win.MouseMove(head);
            Assert.Equal(a, canvas.HoveredNode);
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            win.CaptureRenderedFrame();
            Shot(win.CaptureRenderedFrame(), "node-hover.png");
            win.MouseMove(new Point(5, 595));
            Assert.Null(canvas.HoveredNode);
            win.Close();
        }

        [AvaloniaFact]
        public void Port_modifiers_are_shown_as_badges()
        {
            Assert.Equal(0, GraphCanvas.ModifiersW(PortModifier.None));
            Assert.Equal(2 * GraphCanvas.ModifiersW(PortModifier.Reverse), GraphCanvas.ModifiersW(PortModifier.Collapse | PortModifier.Reverse));
            Assert.Equal("Collapse, Reverse", GraphCanvas.ModifierNames(PortModifier.Collapse | PortModifier.Reverse));
            var win = new MainWindow { Width = 1000, Height = 600 };
            win.Show();
            var canvas = win.GetVisualDescendants().OfType<GraphCanvas>().Single();
            var g = new NodeGraph();
            var a = g.Add(NodeRegistry.Create("std.math.add"), 0, 0);
            var m = g.Add(NodeRegistry.Create("std.math.multiply"), 0, 120);
            var s = g.Add(NodeRegistry.Create("std.math.subtract"), 0, 240);
            a.Inputs[0].SetModifier(PortModifier.Collapse);
            a.Inputs[1].SetModifier(PortModifier.Separate);
            a.Outputs[0].SetModifier(PortModifier.Compact);
            m.Inputs[0].SetModifier(PortModifier.Reverse);
            m.Inputs[1].SetModifier(PortModifier.Collapse | PortModifier.Compact | PortModifier.Reverse);
            m.Outputs[0].SetModifier(PortModifier.Separate | PortModifier.Reverse);
            canvas.LoadGraph(g);
            canvas.ZoomToFit();
            win.UpdateLayout();
            canvas.ZoomToFit();
            Assert.Contains("modifiers: Collapse", GraphCanvas.PortTipText(a.Inputs[0]));
            Assert.DoesNotContain("modifiers", GraphCanvas.PortTipText(s.Inputs[0]));
            win.CaptureRenderedFrame();
            Shot(win.CaptureRenderedFrame(), "port-modifiers.png");
            canvas.IsDirty = false;
            win.Close();
        }

        [AvaloniaFact]
        public void Quick_entry_creates_operator_with_number_on_B()
        {
            var q = QuickOp.Parse("-5");
            Assert.NotNull(q);
            Assert.Equal("std.math.subtract", q.Info.Id);
            var n = NodeRegistry.Create(q.Info.Id);
            q.Apply(n);
            var b = n.Inputs.First(p => p.Name == "B");
            Assert.Equal("5", b.DisplayName);
            Assert.Equal(5.0, b.PersistentData.FirstItem);

            Assert.Equal("std.math.add", QuickOp.Parse("+ 2,5").Info.Id);
            Assert.Equal(2.5, QuickOp.Parse("+ 2,5").Value);
            Assert.Equal("std.math.multiply", QuickOp.Parse("*2").Info.Id);
            Assert.Equal("std.math.divide", QuickOp.Parse("/4").Info.Id);
            Assert.Equal("std.math.power", QuickOp.Parse("^3").Info.Id);
            Assert.Equal("std.math.modulo", QuickOp.Parse("%2").Info.Id);
            Assert.Equal("std.logic.compare", QuickOp.Parse(">10").Info.Id);
            Assert.Equal("std.logic.compare", QuickOp.Parse("<=-1").Info.Id);
            Assert.Equal(-1.0, QuickOp.Parse("<=-1").Value);
            Assert.Equal(-3.0, QuickOp.Parse("- -3").Value);
            Assert.Null(QuickOp.Parse("5"));
            Assert.Null(QuickOp.Parse("-"));
            Assert.Null(QuickOp.Parse("add"));
            Assert.Null(QuickOp.Parse("//text"));
        }

        private static Color C(string key) =>
            Application.Current.TryGetResource("Parametrus." + key, null, out var v) && v is ISolidColorBrush b ? b.Color : Colors.Transparent;

        [AvaloniaFact]
        public void Light_mode_default_colours()
        {
            try
            {
                ColorSettings.Preview("light", ColorSettings.UserCanvas, ColorSettings.UserNode, ColorSettings.UserRibbon);
                Assert.Equal(Color.Parse("#DCE6F0"), C("Background"));
                Assert.Equal(Color.Parse("#F5F8FB"), C("NodeBody"));
                Assert.Equal(Color.Parse("#E2E2E2"), C("RibbonBack"));
                ColorSettings.Preview("dark", ColorSettings.UserCanvas, ColorSettings.UserNode, ColorSettings.UserRibbon);
                Assert.Equal(C("Background"), C("RibbonBack"));
            }
            finally { ColorSettings.Preview("dark", ColorSettings.UserCanvas, ColorSettings.UserNode, ColorSettings.UserRibbon); }
        }
    }
}
