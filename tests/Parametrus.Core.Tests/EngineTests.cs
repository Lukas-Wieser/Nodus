// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Linq;
using Parametrus.Core.Data;
using Parametrus.Core.Geometry;
using Parametrus.Core.Graph;
using Parametrus.Core.Nodes;
using Parametrus.Core.Serialization;
using Parametrus.Nodes.Standard;
using Xunit;

namespace Parametrus.Core.Tests
{
    public class Fixture
    {
        static Fixture()
        {
            NodeRegistry.Register(typeof(Node).Assembly);
            NodeRegistry.Register(typeof(AddNode).Assembly);
            NodeRegistry.Register(typeof(Parametrus.Scripting.ScriptNode).Assembly);
        }
        public static void Init() { }
    }

    public class DataTreeTests
    {
        [Fact]
        public void PathParseAndCompare()
        {
            var p = DataPath.Parse("{0;2;1}");
            Assert.Equal("{0;2;1}", p.ToString());
            Assert.True(DataPath.Parse("{0;1}") .CompareTo(DataPath.Parse("{0;2}")) < 0);
            Assert.True(DataPath.Parse("{0}").CompareTo(DataPath.Parse("{0;0}")) < 0);
            Assert.Equal(DataPath.Parse("0,2,1"), p);
        }

        [Fact]
        public void CollapseSeparateCompact()
        {
            var t = new DataTree();
            t.AddRange(new object[] { 1, 2 }, DataPath.Parse("{0;0}"));
            t.AddRange(new object[] { 3 }, DataPath.Parse("{0;1}"));

            var f = t.Collapse();
            Assert.Equal(1, f.BranchCount);
            Assert.Equal(new object[] { 1, 2, 3 }, f.Branch(0).ToArray());

            var g = t.Separate();
            Assert.Equal(3, g.BranchCount);
            Assert.Equal("{0;0;1}", g.Path(1).ToString());

            var s = t.Simplify();
            Assert.Equal(new[] { "{0}", "{1}" }, s.Paths.Select(x => x.ToString()).ToArray());
        }

        [Fact]
        public void PathMaskMatches()
        {
            Assert.True(new PathMask("{0;*}").Matches(DataPath.Parse("{0;3;4}")));
            Assert.True(new PathMask("{0;*}").Matches(DataPath.Parse("{0}")));
            Assert.False(new PathMask("{1;?}").Matches(DataPath.Parse("{1}")));
            Assert.True(new PathMask("{(0,2);1..3}").Matches(DataPath.Parse("{2;3}")));
            Assert.False(new PathMask("{(0,2);1..3}").Matches(DataPath.Parse("{1;3}")));
        }
    }

    public class SolverTests
    {
        public SolverTests() => Fixture.Init();

        private static (NodeGraph g, AddNode add) AddGraph(object[] a, object[] b)
        {
            var g = new NodeGraph();
            var add = g.Add(new AddNode());
            add.Inputs[0].PersistentData = DataTree.FromList(a);
            add.Inputs[1].PersistentData = DataTree.FromList(b);
            return (g, add);
        }

        [Fact]
        public void RepeatLastRepeatsLastItem()
        {
            var (g, add) = AddGraph(new object[] { 1.0, 2.0, 3.0 }, new object[] { 10.0 });
            g.Solve();
            Assert.Equal(new object[] { 11.0, 12.0, 13.0 }, add.Outputs[0].Data.AllData().ToArray());
        }

        [Fact]
        public void TruncateStopsAtShortest()
        {
            var (g, add) = AddGraph(new object[] { 1.0, 2.0, 3.0 }, new object[] { 10.0, 20.0 });
            add.Lacing = Lacing.Truncate;
            g.Solve();
            Assert.Equal(new object[] { 11.0, 22.0 }, add.Outputs[0].Data.AllData().ToArray());
        }

        [Fact]
        public void CrossProduct()
        {
            var (g, add) = AddGraph(new object[] { 1.0, 2.0 }, new object[] { 10.0, 20.0 });
            add.Lacing = Lacing.AllCombinations;
            g.Solve();
            Assert.Equal(new object[] { 11.0, 21.0, 12.0, 22.0 }, add.Outputs[0].Data.AllData().ToArray());
        }

        [Fact]
        public void BranchesAreMatchedAndPathsKept()
        {
            var g = new NodeGraph();
            var add = g.Add(new AddNode());
            var t = new DataTree();
            t.AddRange(new object[] { 1.0, 2.0 }, DataPath.Parse("{0;0}"));
            t.AddRange(new object[] { 3.0 }, DataPath.Parse("{0;1}"));
            add.Inputs[0].PersistentData = t;
            add.Inputs[1].PersistentData = DataTree.FromItem(100.0);
            g.Solve();
            var r = add.Outputs[0].Data;
            Assert.Equal(new[] { "{0;0}", "{0;1}" }, r.Paths.Select(p => p.ToString()).ToArray());
            Assert.Equal(new object[] { 101.0, 102.0 }, r.Branch(DataPath.Parse("{0;0}")).ToArray());
            Assert.Equal(new object[] { 103.0 }, r.Branch(DataPath.Parse("{0;1}")).ToArray());
        }

        [Fact]
        public void ListOutputsAreSeparatedPerItemIteration()
        {
            var g = new NodeGraph();
            var s = g.Add(new SeriesNode());
            s.Inputs[2].PersistentData = DataTree.FromList(new object[] { 2, 3 });
            g.Solve();
            var r = s.Outputs[0].Data;
            Assert.Equal(new[] { "{0;0}", "{0;1}" }, r.Paths.Select(p => p.ToString()).ToArray());
            Assert.Equal(3, r.Branch(1).Count);
        }

        [Fact]
        public void WiresPropagateAndModifiersApply()
        {
            var g = new NodeGraph();
            var series = g.Add(new SeriesNode());
            series.Inputs[2].PersistentData = DataTree.FromItem(3);
            var len = g.Add(new ListLengthNode());
            Assert.True(g.Connect(series.Outputs[0], len.Inputs[0]));
            g.Solve();
            Assert.Equal(3, len.Outputs[0].Data.FirstItem);

            len.Inputs[0].SetModifier(PortModifier.Separate);
            g.Solve();
            Assert.Equal(new object[] { 1, 1, 1 }, len.Outputs[0].Data.AllData().ToArray());
            Assert.Equal(3, len.Outputs[0].Data.BranchCount);
        }

        [Fact]
        public void PortExpressionsApplyToEveryItem()
        {
            var g = new NodeGraph();
            var series = g.Add(new SeriesNode());
            series.Inputs[2].PersistentData = DataTree.FromItem(3);     // 0, 1, 2
            series.Outputs[0].SetExpression("x * 2");                   // 0, 2, 4
            var len = g.Add(new ListLengthNode());
            Assert.True(g.Connect(series.Outputs[0], len.Inputs[0]));
            len.Outputs[0].SetExpression("x - 1");
            g.Solve();
            Assert.Equal(new object[] { 0.0, 2.0, 4.0 }, series.Outputs[0].Data.AllData().ToArray());
            Assert.Equal(2, len.Outputs[0].Data.FirstItem);              // integers stay integers
            series.Inputs[2].SetExpression("x + 1");                    // count 4
            g.Solve();
            Assert.Equal(3, len.Outputs[0].Data.FirstItem);
            Assert.Equal(new object[] { true, false }, NodeSolver.ApplyExpression(DataTree.FromList(new object[] { false, true }), "1 - x").AllData().ToArray());
            // not a number: error on the node, no data
            series.Outputs[0].SetExpression("x +");
            g.Solve();
            Assert.Equal(NodeState.Error, series.State);
            Assert.True(series.Outputs[0].Data.IsEmpty);
        }

        [Fact]
        public void PortExpressionsAreSaved()
        {
            var g = new NodeGraph();
            var series = g.Add(new SeriesNode());
            series.Inputs[2].SetExpression("x+1");
            series.Outputs[0].SetExpression("x*2");
            var back = GraphSerializer.Deserialize(GraphSerializer.Serialize(g)).Graph.Nodes.Single();
            Assert.Equal("x+1", back.Inputs[2].Expression);
            Assert.Equal("x*2", back.Outputs[0].Expression);
            Assert.Null(back.Inputs[0].Expression);
        }

        [Fact]
        public void CyclesAreRejected()
        {
            var g = new NodeGraph();
            var a = g.Add(new AddNode());
            var b = g.Add(new AddNode());
            Assert.True(g.Connect(a.Outputs[0], b.Inputs[0]));
            Assert.False(g.Connect(b.Outputs[0], a.Inputs[0]));
            Assert.False(g.Connect(a.Outputs[0], a.Inputs[1]));
        }

        [Fact]
        public void MissingInputGivesWarning()
        {
            var g = new NodeGraph();
            var a = g.Add(new ListItemNode());
            g.Solve();
            Assert.Equal(NodeState.Warning, a.State);
        }

        [Fact]
        public void ErrorsAreCaught()
        {
            var g = new NodeGraph();
            var d = g.Add(new DivideNode());
            d.Inputs[0].PersistentData = DataTree.FromItem(1.0);
            d.Inputs[1].PersistentData = DataTree.FromItem(0.0);
            g.Solve();
            Assert.Equal(NodeState.Error, d.State);
        }

        [Fact]
        public void OnlyExpiredNodesAreSolved()
        {
            var g = new NodeGraph();
            var slider = g.Add(new SliderNode { Value = 5 });
            var add = g.Add(new AddNode());
            var other = g.Add(new SeriesNode());
            g.Connect(slider.Outputs[0], add.Inputs[0]);
            g.Solve();
            slider.Value = 7;
            var rep = g.Solve();
            Assert.Equal(2, rep.SolvedNodes);
            Assert.Equal(7.0, add.Outputs[0].Data.FirstItem);
        }

        [Fact]
        public void SerializationRoundTrip()
        {
            var g = new NodeGraph();
            var slider = g.Add(new SliderNode { Min = 0, Max = 50, Decimals = 1 }, 10, 20);
            slider.Value = 12.5;
            var expr = g.Add(new ExpressionNode(), 200, 20);
            expr.AddVariableInput();
            expr.Inputs[0].PersistentData = DataTree.FromItem("x*2+z");
            expr.Inputs[3].PersistentData = DataTree.FromItem(1.0);
            expr.Inputs[1].Modifier = PortModifier.Collapse;
            g.Connect(slider.Outputs[0], expr.Inputs[1]);
            slider.Preview = false;
            expr.Inputs[1].WireDisplay = WireDisplay.Hidden;
            var json = GraphSerializer.Serialize(g);

            var res = GraphSerializer.Deserialize(json);
            Assert.Empty(res.Warnings);
            var g2 = res.Graph;
            Assert.Equal(2, g2.Nodes.Count);
            Assert.Single(g2.Wires);
            var e2 = g2.Nodes.OfType<ExpressionNode>().Single();
            Assert.Equal(4, e2.Inputs.Count);
            Assert.Equal("z", e2.Inputs[3].Name);
            Assert.Equal(PortModifier.Collapse, e2.Inputs[1].Modifier);
            Assert.Equal(WireDisplay.Hidden, e2.Inputs[1].WireDisplay);
            Assert.Equal(WireDisplay.Normal, e2.Inputs[3].WireDisplay);
            Assert.False(g2.Nodes.OfType<SliderNode>().Single().Preview);
            Assert.True(e2.Preview);
            g2.Solve();
            Assert.Equal(26.0, e2.Outputs[0].Data.FirstItem);
        }
    }

    public class NodeTests
    {
        public NodeTests() => Fixture.Init();

        private static DataTree Run(Node n, params object[] inputs)
        {
            var g = new NodeGraph();
            g.Add(n);
            for (int i = 0; i < inputs.Length; i++)
            {
                if (inputs[i] == null) continue;
                n.Inputs[i].PersistentData = inputs[i] is DataTree t ? t
                    : inputs[i] is object[] arr ? DataTree.FromList(arr)
                    : DataTree.FromItem(inputs[i]);
            }
            g.Solve();
            Assert.True(n.State == NodeState.Ok, string.Join("; ", n.Messages));
            return n.Outputs[0].Data;
        }

        [Fact]
        public void Expression() => Assert.Equal(7.0, (double)ExpressionEvaluator.Evaluate("1 + 2*3"), 9);

        [Fact]
        public void ExpressionFunctions()
        {
            Assert.Equal(1.0, ExpressionEvaluator.Evaluate("sin(pi/2)"), 9);
            Assert.Equal(8.0, ExpressionEvaluator.Evaluate("2^3"), 9);
            Assert.Equal(5.0, ExpressionEvaluator.Evaluate("if(x > 1, 5, 6)", new System.Collections.Generic.Dictionary<string, double> { ["x"] = 2 }), 9);
            Assert.Equal(-4.0, ExpressionEvaluator.Evaluate("-2^2"), 9);
        }

        [Fact]
        public void SetOperations()
        {
            Assert.Equal(new object[] { 1.0, 2.0, 3.0 }, Run(new SetUnionNode(), new object[] { 1.0, 2.0 }, new object[] { 2, 3.0 }).AllData().ToArray());
            Assert.Equal(new object[] { 2.0 }, Run(new SetIntersectionNode(), new object[] { 1.0, 2.0 }, new object[] { 2, 3.0 }).AllData().ToArray());
            Assert.Equal(new object[] { 1.0 }, Run(new SetDifferenceNode(), new object[] { 1.0, 2.0 }, new object[] { 2, 3.0 }).AllData().ToArray());
        }

        [Fact]
        public void DistinctMap()
        {
            var n = new DistinctNode();
            Run(n, (object)new object[] { "a", "b", "a" });
            Assert.Equal(new object[] { 0, 1, 0 }, n.Outputs[1].Data.AllData().ToArray());
        }

        [Fact]
        public void ListItemNegativeIndex() => Assert.Equal("c", Run(new ListItemNode(), new object[] { "a", "b", "c" }, -1).FirstItem);

        [Fact]
        public void SortWithValues()
        {
            var n = new SortListNode();
            Run(n, new object[] { 3.0, 1.0, 2.0 }, new object[] { "c", "a", "b" });
            Assert.Equal(new object[] { "a", "b", "c" }, n.Outputs[1].Data.AllData().ToArray());
        }

        [Fact]
        public void PortLabelsSurviveSaveLoad()
        {
            var g = new NodeGraph();
            var n = g.Add(new InsertItemsNode(), 0, 0);
            n.Inputs[2].Label = "Where";
            n.Outputs[0].Label = "Result list";
            var g2 = GraphSerializer.Deserialize(GraphSerializer.Serialize(g)).Graph;
            var n2 = g2.Nodes.Single();
            Assert.Equal("Where", n2.Inputs[2].DisplayName);
            Assert.Equal("Indices", n2.Inputs[2].Name);
            Assert.Equal("Result list", n2.Outputs[0].DisplayName);
            Assert.Null(n2.Inputs[0].Label);
        }

        [Fact]
        public void DeinterleaveSplitsByPattern()
        {
            var n = new Parametrus.Nodes.Standard.DeinterleaveNode();
            var g = new NodeGraph(); g.Add(n);
            n.Inputs[0].PersistentData = DataTree.FromList(new object[] { 1, 2, 3, 4, 5 });
            g.Solve();
            Assert.Equal(new object[] { 1, 3, 5 }, n.Outputs[0].Data.AllData());
            Assert.Equal(new object[] { 2, 4 }, n.Outputs[1].Data.AllData());
            n.Inputs[1].PersistentData = DataTree.FromList(new object[] { 0, 0, 1 });
            n.Expire(); g.Solve();
            Assert.Equal(new object[] { 1, 2, 4, 5 }, n.Outputs[0].Data.AllData());
            Assert.Equal(new object[] { 3 }, n.Outputs[1].Data.AllData());
        }

        [Fact]
        public void InsertAtWithoutIndicesPassesTheListThrough()
        {
            var r = Run(new InsertItemsNode(), new object[] { 1, 2, 3 }, new object[] { 9 }, new object[] { null });
            Assert.Equal(new object[] { 1, 2, 3 }, r.AllData());
            var r2 = Run(new InsertItemsNode(), new object[] { 1, 2, 3 }, new object[] { 9 });
            Assert.Equal(new object[] { 1, 2, 3 }, r2.AllData());
            var r3 = Run(new InsertItemsNode(), new object[] { 1, 2, 3 }, new object[] { 9 }, 1);
            Assert.Equal(new object[] { 1, 9, 2, 3 }, r3.AllData());
        }

        [Fact]
        public void PartitionCreatesBranches()
        {
            var r = Run(new PartitionListNode(), new object[] { 1, 2, 3, 4, 5 }, 2);
            Assert.Equal(3, r.BranchCount);
            Assert.Single(r.Branch(2));
        }

        [Fact]
        public void RemapPaths()
        {
            var t = new DataTree();
            t.AddRange(new object[] { 1, 2 }, DataPath.Parse("{0;5}"));
            var r = Run(new RemapPathsNode(), t, "{A;B}", "{B;A}");
            Assert.Equal("{5;0}", r.Path(0).ToString());
            var r2 = Run(new RemapPathsNode(), t, "{A;B}", "{A;i}");
            Assert.Equal(2, r2.BranchCount);
        }

        [Fact]
        public void FlipMatrix()
        {
            var t = new DataTree();
            t.AddRange(new object[] { 1, 2 }, new DataPath(0));
            t.AddRange(new object[] { 3, 4 }, new DataPath(1));
            var r = Run(new FlipMatrixNode(), t);
            Assert.Equal(new object[] { 1, 3 }, r.Branch(0).ToArray());
        }

        [Fact]
        public void PointGrid()
        {
            var r = Run(new PointGridNode(), Plane3.WorldXY, 1000.0, 500.0, 2, 1);
            Assert.Equal(3, r.BranchCount);
            Assert.Equal(new Point3(2000, 500, 0), r.Branch(2)[1]);
        }

        [Fact]
        public void PanelLinesAreItems()
        {
            var p = new PanelNode { Text = "a\nb\n" };
            var g = new NodeGraph();
            g.Add(p);
            g.Solve();
            Assert.Equal(new object[] { "a", "b" }, p.Outputs[0].Data.AllData().ToArray());
        }

        [Fact]
        public void TextConversionToNumber()
        {
            var r = Run(new AddNode(), "2.5", 1.0);
            Assert.Equal(3.5, r.FirstItem);
        }

        [Fact]
        public void ExampleGraphSolvesWithoutTekla()
        {
            var file = System.IO.Path.Combine(System.AppContext.BaseDirectory, "../../../../../examples/portal-frame.prmtrs");
            var res = GraphSerializer.Load(file);
            Assert.Equal(2, res.Warnings.Count(w => w.Contains("tekla.model")));
            res.Graph.Solve();
            var panel = res.Graph.Nodes.OfType<PanelNode>().Single();
            var pts = panel.Outputs[0].Data.AllData().Cast<Point3>().ToList();
            Assert.Equal(5, pts.Count);
            Assert.Equal(new Point3(24000, 0, 4500), pts[4]);
        }

        [Fact]
        public void BeamPickPointTemplateComputesAxis()
        {
            var file = System.IO.Path.Combine(System.AppContext.BaseDirectory, "../../../../../examples/beam-pick-point.prmtrs");
            var res = GraphSerializer.Load(file);
            Assert.Equal(2, res.Warnings.Count(w => w.Contains("tekla.model")));
            var g = res.Graph;
            // Tekla nodes are not available here: they stay as placeholders (with their wires); remove them and feed the picked point as fixed value
            Assert.Equal(2, g.Nodes.OfType<MissingNode>().Count());
            foreach (var m in g.Nodes.OfType<MissingNode>().ToList()) g.Remove(m);
            var lineSdl = g.Nodes.Single(n => n.Label == "Achse (in +X)");
            var rotate = g.Nodes.Single(n => n.Label == "Drehen um Z");
            var start = new Point3(1000, 2000, 0);
            lineSdl.Inputs[0].SetPersistentValue(start);
            rotate.Inputs[3].SetPersistentValue(start);
            g.Nodes.OfType<SliderNode>().Single(n => n.Label == "Richtung [Grad]").Value = 90;
            g.Solve();
            var dec = g.Nodes.Single(n => n.Inputs.Count == 1 && n.Outputs.Count == 5);
            var end = (Point3)dec.Outputs[1].Data.AllData().Single();
            Assert.Equal(1000, end.X, 6);
            Assert.Equal(8000, end.Y, 6);
            Assert.Equal(0, end.Z, 6);
            Assert.Equal(6000.0, System.Convert.ToDouble(g.Nodes.OfType<PanelNode>().Single().Outputs[0].Data.AllData().Single()), 6);
        }

        [Fact]
        public void RequiredInputsAreReported()
        {
            var n = NodeRegistry.Create("std.geo.lineprops");      // Line input without default
            Assert.True(n.Inputs[0].IsRequired);
            Assert.True(n.Inputs[0].IsMissing);
            n.Inputs[0].SetPersistentValue(new Line3(Point3.Origin, new Point3(1, 0, 0)));
            Assert.False(n.Inputs[0].IsMissing);
            var r = NodeRegistry.Create("std.geo.rotate");           // all inputs have defaults except Geometry
            Assert.Equal(new[] { "Geometry" }, r.Inputs.Where(i => i.IsRequired).Select(i => i.Name).ToArray());
        }

        [Fact]
        public void LegacyIdsStillLoad()
        {
            var json = "{\"format\":\"parametrus-graph\",\"version\":1,\"nodes\":[{\"id\":\"00000000-0000-0000-0000-000000000001\",\"type\":\"std.tree.flatten\",\"x\":0,\"y\":0,\"lacing\":\"Cross\",\"inputs\":[{\"name\":\"Tree\",\"modifier\":\"Graft\"}]},{\"id\":\"00000000-0000-0000-0000-000000000002\",\"type\":\"std.list.item\",\"x\":0,\"y\":0}],\"wires\":[]}";
            var res = GraphSerializer.Deserialize(json);
            Assert.Empty(res.Warnings);
            var a = res.Graph.Nodes.First(x => x.Info.Id == "std.tree.collapse");
            Assert.Equal(Lacing.AllCombinations, a.Lacing);
            Assert.Equal(PortModifier.Separate, a.Inputs[0].Modifier);
            Assert.Contains(res.Graph.Nodes, x => x.Info.Id == "std.list.getitem");
        }

        [Fact]
        public void RegistryContainsNodes()
        {
            Assert.NotNull(NodeRegistry.Find("std.math.add"));
            Assert.NotNull(NodeRegistry.Find("core.input.slider"));
            Assert.Empty(NodeRegistry.LoadErrors);
        }
    
    public class ComponentTests
    {
        public ComponentTests() => Fixture.Init();

        [Fact]
        public void SelectionBecomesComponentAndSurvivesSaveLoad()
        {
            var g = new NodeGraph();
            var slider = g.Add(new SliderNode { Value = 5 }, 0, 0);
            var add = g.Add(new AddNode(), 300, 0);
            add.Inputs[1].PersistentData = DataTree.FromList(new object[] { 2.0 });
            var mul = g.Add(new MultiplyNode(), 600, 0);
            mul.Inputs[1].PersistentData = DataTree.FromList(new object[] { 3.0 });
            var after = g.Add(new AddNode(), 900, 0);
            after.Inputs[1].PersistentData = DataTree.FromList(new object[] { 1.0 });
            g.Connect(slider.Outputs[0], add.Inputs[0]);
            g.Connect(add.Outputs[0], mul.Inputs[0]);
            g.Connect(mul.Outputs[0], after.Inputs[0]);
            g.Solve();
            Assert.Equal(22.0, after.Outputs[0].Data.FirstItem);

            var sel = new Node[] { add, mul };
            var def = ComponentLibrary.FromSelection(g, sel, "Plus Two Times Three", out var srcs, out var dsts);
            ComponentLibrary.Register(def);
            Assert.NotNull(NodeRegistry.Find(def.Id));
            var inst = ComponentLibrary.ReplaceSelection(g, sel, def, srcs, dsts);
            Assert.Single(inst.Inputs);
            Assert.Single(inst.Outputs);
            Assert.True(inst.Inputs[0].IsRequired);
            g.Solve();
            Assert.Equal(22.0, after.Outputs[0].Data.FirstItem);

            var json = GraphSerializer.Serialize(g);
            ComponentLibrary.Remove(def.Id);
            Assert.Null(NodeRegistry.Find(def.Id));
            var loaded = GraphSerializer.Deserialize(json).Graph;
            Assert.NotNull(NodeRegistry.Find(def.Id));
            var s2 = loaded.Nodes.OfType<SliderNode>().Single();
            s2.Value = 10;
            loaded.Solve();
            var last = loaded.Nodes.OfType<AddNode>().Single();
            Assert.Equal(37.0, last.Outputs[0].Data.FirstItem);

            // edit the definition: change factor 3 -> 4, instances follow
            var inner = GraphSerializer.Deserialize(def.Graph).Graph;
            inner.Nodes.OfType<MultiplyNode>().Single().Inputs[1].PersistentData = DataTree.FromList(new object[] { 4.0 });
            def.Graph = GraphSerializer.Serialize(inner);
            def.Revision++;
            ComponentLibrary.Register(def);
            Assert.Equal(1, ComponentLibrary.UpdateInstances(loaded, def));
            loaded.Solve();
            Assert.Equal(49.0, last.Outputs[0].Data.FirstItem);
        }
    }

    public class StairTowerTests
    {
        public StairTowerTests() => Fixture.Init();

        [Fact]
        public void LayoutHasConsistentStepGeometry()
        {
            var g = new NodeGraph();
            var st = g.Add(new StairTowerLayoutNode());
            g.Solve();
            Assert.DoesNotContain(st.Messages, m => m.Level == MessageLevel.Error);
            // defaults: H 9000, 6 flights -> 1500 per flight, 8 risers of 187.5, going 255
            Assert.Equal("PL30", st.Outputs[7].Data.FirstItem);
            Assert.Contains("going 255", (string)st.Outputs[17].Data.FirstItem);
            Assert.Equal(8, st.Outputs[0].Data.AllData().Count());            // columns
            Assert.Equal(6 * 2, st.Outputs[4].Data.AllData().Count());        // stringers
            Assert.Equal(6 * 7, st.Outputs[6].Data.BranchCount);              // treads
            Assert.Equal(6, st.Outputs[16].Data.BranchCount);                 // landings
            var ss = st.Outputs[4].Data.AllData().Cast<Point3>().ToList();
            var se = st.Outputs[5].Data.AllData().Cast<Point3>().ToList();
            for (int i = 0; i < ss.Count; i++)
            {
                Assert.Equal(1500.0, se[i].Z - ss[i].Z, 6);
                Assert.Equal(8 * 255.0, Math.Abs(se[i].X - ss[i].X), 6);   // slope r/g
            }
            // every tread lies on the stringer line of its flight
            var ts = st.Outputs[6].Data.AllData().Cast<Point3>().ToList();
            Assert.All(ts, p => Assert.True(p.Z > 0 && p.Z < 9000));
            Assert.Equal(st.Outputs[14].Data.AllData().Count(), st.Outputs[15].Data.AllData().Count());
            Assert.True(st.Outputs[8].Data.AllData().Count() > 0);
            Assert.Contains("2r+g = 630", (string)st.Outputs[17].Data.FirstItem);
        }

        [Fact]
        public void StairTowerTemplateLoads()
        {
            var file = System.IO.Path.Combine(System.AppContext.BaseDirectory, "../../../../../examples/stair-tower-exc2.prmtrs");
            Assert.True(System.IO.File.Exists(file), file);
            var res = GraphSerializer.Load(file);
            Assert.True(res.Graph.Nodes.Count > 10);
            res.Graph.Solve();      // no host connected: bake nodes only warn
        }

        [Fact]
        public void CustomNodePreviewShowsInnerGeometry()
        {
            var g = new NodeGraph();
            var line = g.Add(new LineNode());
            line.Inputs[0].PersistentData = DataTree.FromItem(new Point3(0, 0, 0));
            line.Inputs[1].PersistentData = DataTree.FromItem(new Point3(1000, 0, 0));
            var def = ComponentLibrary.FromSelection(g, new Node[] { line }, "Preview Line", out var srcs, out var dsts);
            ComponentLibrary.Register(def);
            try
            {
                var inst = ComponentLibrary.ReplaceSelection(g, new Node[] { line }, def, srcs, dsts);
                g.Solve();
                var geo = ((Parametrus.Core.Nodes.IPreviewSource)inst).PreviewGeometry.ToList();
                Assert.Contains(geo, o => o is Line3 l && Math.Abs(l.End.X - 1000) < 1e-9);
                inst.InnerGraph.Nodes.OfType<LineNode>().Single().Preview = false;      // preview off inside → nothing
                Assert.Empty(((Parametrus.Core.Nodes.IPreviewSource)inst).PreviewGeometry);
            }
            finally { ComponentLibrary.Remove(def.Id); }
        }

        [Fact]
        public void StairTowerFrameTemplateSolves()
        {
            var file = System.IO.Path.Combine(System.AppContext.BaseDirectory, "../../../../../examples/stair-tower-frame-exc2.prmtrs");
            Assert.True(System.IO.File.Exists(file), file);
            var g = GraphSerializer.Load(file).Graph;
            g.Solve();
            // the frame is the 'Stair Tower Frame' node or its C# script version (Lukas edits the template as a script;
            // script outputs are named without spaces). Host nodes of the template (Tekla, FreeCAD) are not tested here.
            var st = g.Nodes.OfType<StairTowerFrameNode>().Cast<Node>()
                .Concat(g.Nodes.OfType<Parametrus.Scripting.ScriptNode>().Where(n => n.Outputs.Any(o => o.Name == "ColumnBase"))).Single();
            Assert.DoesNotContain(st.Messages, m => m.Level == MessageLevel.Error);
            DataTree O(string name) => st.Outputs.Single(o => o.Name == name || o.Name == name.Replace(" ", "")).Data;
            Assert.Equal(8, O("Column Base").AllData().Count());                   // columns
            Assert.Equal(6, O("Stringer Polyline").BranchCount);                    // stringer polylines: 2 per flight (template: 3 flights, 8 columns)
            Assert.True(O("Tread Outline").BranchCount > 30);                       // treads
            Assert.Contains("EN ISO 14122-3", (string)O("Report").AllData().First());
            Assert.All(O("Main Beam").AllData(), v => Assert.IsType<Line3>(v));     // members as lines
            int braces = O("Brace").AllData().Count();
            Assert.Equal(2 * braces, O("Brace Gusset Outline").BranchCount);        // two gussets per vertical brace
            Assert.Equal(braces, O("Brace Rotation").AllData().Count());            // rotation per brace
            Assert.Equal(2 * O("Plan Brace").AllData().Count(), O("Plan Gusset Outline").BranchCount);
            // railing: one bolted foot plate per post, handrails as polylines bent down into the end posts
            Assert.Equal(O("Post Base").AllData().Count(), O("Post Plate Outline").BranchCount);
            Assert.Equal(O("Post Base").AllData().Count(), O("Post Plate Bolt Point").AllData().Count());
            Assert.True(O("Handrail").BranchCount > 8);
            Assert.All(O("Handrail").Branches, b => Assert.True(b.Count >= 4));
            Assert.Equal(O("Post Base").AllData().Count(), O("Post Cut Plane").AllData().Count());   // one cut per post
            // first flights start with a vertical piece on the foot plate (first two points: same x/y, rising)
            var sp = O("Stringer Polyline").Branches.First().Cast<Point3>().ToList();
            Assert.True(Math.Abs(sp[0].X - sp[1].X) < 1e-6 && Math.Abs(sp[0].Y - sp[1].Y) < 1e-6 && sp[1].Z > sp[0].Z + 50);
            Assert.DoesNotContain(st.Messages, m => m.Text.Contains("> 120 mm"));
        }
    }

    public class RemoteAndGroupTests
    {
        public RemoteAndGroupTests() => Fixture.Init();

        [Fact]
        public void RemoteSenderFeedsReceiverWithoutWire()
        {
            var g = new NodeGraph();
            var add = g.Add(new AddNode());                      // receiver result + 1, added first on purpose
            add.Inputs[1].PersistentData = DataTree.FromList(new object[] { 1.0 });
            var rec = g.Add(new RemoteReceiverNode { Key = "len" });
            var slider = g.Add(new SliderNode { Value = 5 });
            var snd = g.Add(new RemoteSenderNode { Key = "LEN" });
            g.Connect(slider.Outputs[0], snd.Inputs[0]);
            g.Connect(rec.Outputs[0], add.Inputs[0]);
            g.Solve();
            Assert.Equal(6.0, add.Outputs[0].Data.FirstItem);

            slider.Value = 9;
            g.Solve();
            Assert.Equal(10.0, add.Outputs[0].Data.FirstItem);

            snd.Key = "other";
            g.Solve();
            Assert.Contains(rec.Messages, m => m.Level == MessageLevel.Warning);

            var json = GraphSerializer.Serialize(g);
            var g2 = GraphSerializer.Deserialize(json).Graph;
            Assert.Equal("other", g2.Nodes.OfType<RemoteSenderNode>().Single().Key);
        }

        [Fact]
        public void SenderTakesNameFromInput()
        {
            var g = new NodeGraph();
            var s1 = g.Add(new SliderNode { Label = "Laufbreite" });
            var s2 = g.Add(new SliderNode { Label = "Laufbreite" });
            var a = g.Add(new RemoteSenderNode());
            var b = g.Add(new RemoteSenderNode());
            g.Connect(s1.Outputs[0], a.Inputs[0]);
            g.Connect(s2.Outputs[0], b.Inputs[0]);
            Assert.True(a.ApplyAutoKey());
            Assert.True(b.ApplyAutoKey());
            Assert.Equal("Laufbreite", a.Key);
            Assert.Equal("Laufbreite 2", b.Key);
            b.AutoKey = false;
            b.Key = "Mine";
            Assert.False(b.ApplyAutoKey());
            var b2 = (RemoteSenderNode)GraphSerializer.Deserialize(GraphSerializer.Serialize(g)).Graph.Nodes.OfType<RemoteSenderNode>().Single(n => n.Key == "Mine");
            Assert.False(b2.AutoKey);
        }

        [Fact]
        public void PresetFromOneNodeCreatesThatNodeWithSettings()
        {
            var g = new NodeGraph();
            var sl = g.Add(new SliderNode { Label = "Stufenhöhe", Min = 100, Max = 250, Value = 175, Collapse = 1 });
            var def = ComponentDefinition.PresetFrom(g, sl, "Stufenhöhe");
            var def2 = ComponentDefinition.FromJson(def.ToJson());
            Assert.True(def2.IsPreset);
            Assert.Equal(typeof(SliderNode), def2.ToInfo().Type);
            ComponentLibrary.Register(def2);
            try
            {
                var n = Assert.IsType<SliderNode>(NodeRegistry.Create(def2.Id));
                Assert.Equal(175, n.Value);
                Assert.Equal(250, n.Max);
                Assert.Equal("Stufenhöhe", n.Label);
                Assert.Equal("Stufenhöhe", n.PresetName);
                Assert.Null(n.Graph);
                var g2 = new NodeGraph();
                g2.Add(n);
                var back = GraphSerializer.Deserialize(GraphSerializer.Serialize(g2)).Graph.Nodes.OfType<SliderNode>().Single();
                Assert.Equal("Stufenhöhe", back.PresetName);
            }
            finally { ComponentLibrary.Remove(def2.Id); }
        }

        [Fact]
        public void EmbeddedComponentThatLosesToAnOtherLoadedRevisionIsReported()
        {
            string File(int rev, string label) => "{\"format\":\"parametrus-graph\",\"version\":1,\"nodes\":[],\"wires\":[],\"components\":[{\"format\":\"parametrus-component\","
                + "\"id\":\"custom.test-stale.1\",\"name\":\"Stale\",\"revision\":" + rev + ",\"graph\":{\"format\":\"parametrus-graph\",\"version\":1,"
                + "\"nodes\":[{\"id\":\"a\",\"type\":\"core.component.input\",\"x\":0,\"y\":0,\"label\":\"" + label + "\"}],\"wires\":[]}}]}";
            try
            {
                Assert.Empty(GraphSerializer.Deserialize(File(3, "Start")).Warnings);
                Assert.Empty(GraphSerializer.Deserialize(File(3, "Start")).Warnings);          // same content: silent
                var w = GraphSerializer.Deserialize(File(1, "Line")).Warnings;                // older revision, other content
                Assert.Contains(w, x => x.Contains("custom.test-stale.1") && x.Contains("revision 3"));
            }
            finally { ComponentLibrary.Remove("custom.test-stale.1"); }
        }

        [Fact]
        public void CollapseLevelIsSavedForAllNodes()
        {
            var g = new NodeGraph();
            g.Add(new SliderNode { Collapse = 2 });
            g.Add(new AddNode { Collapse = 1 });
            var g2 = GraphSerializer.Deserialize(GraphSerializer.Serialize(g)).Graph;
            Assert.Equal(2, g2.Nodes.OfType<SliderNode>().Single().Collapse);
            Assert.Equal(1, g2.Nodes.OfType<AddNode>().Single().Collapse);
        }

        [Fact]
        public void PortCompatibilityByType()
        {
            Assert.Equal(Compatibility.Yes, PortCompatibility.Check(typeof(int), typeof(double)));
            Assert.Equal(Compatibility.Yes, PortCompatibility.Check(typeof(Point3), typeof(string)));
            Assert.Equal(Compatibility.Yes, PortCompatibility.Check(typeof(Point3), typeof(Vector3)));
            Assert.Equal(Compatibility.Yes, PortCompatibility.Check(typeof(double), typeof(object)));
            Assert.Equal(Compatibility.Maybe, PortCompatibility.Check(typeof(string), typeof(double)));
            Assert.Equal(Compatibility.Maybe, PortCompatibility.Check(typeof(object), typeof(Point3)));
            Assert.Equal(Compatibility.No, PortCompatibility.Check(typeof(Point3), typeof(double)));
            Assert.Equal(Compatibility.No, PortCompatibility.Check(typeof(bool), typeof(Point3)));
        }

        [Fact]
        public void RemoteCollapsedIsSaved()
        {
            var g = new NodeGraph();
            g.Add(new RemoteSenderNode { Collapsed = true, Key = "X" });
            g.Add(new RemoteReceiverNode { Key = "X" });
            var g2 = GraphSerializer.Deserialize(GraphSerializer.Serialize(g)).Graph;
            Assert.True(g2.Nodes.OfType<RemoteSenderNode>().Single().Collapsed);
            Assert.False(g2.Nodes.OfType<RemoteReceiverNode>().Single().Collapsed);
        }

        [Fact]
        public void GroupsAreSavedAndFollowNodes()
        {
            var g = new NodeGraph();
            var a = g.Add(new SliderNode());
            var b = g.Add(new AddNode());
            var grp = new NodeGroup { Name = "Inputs", Color = "#E0A33B" };
            grp.Members.Add(a.Id); grp.Members.Add(b.Id);
            g.Groups.Add(grp);
            var g2 = GraphSerializer.Deserialize(GraphSerializer.Serialize(g)).Graph;
            Assert.Single(g2.Groups);
            Assert.Equal("Inputs", g2.Groups[0].Name);
            Assert.Equal(2, g2.Groups[0].Members.Count);
            g2.Remove(g2.Nodes[0]); g2.Remove(g2.Nodes[0]);
            Assert.Empty(g2.Groups);
        }
    }

    public class ScriptTests
    {
        public ScriptTests() => Fixture.Init();

        [Fact]
        public void DefaultScriptAddsAndLogs()
        {
            var g = new NodeGraph();
            var sc = g.Add(new Parametrus.Scripting.ScriptNode());
            sc.Inputs[0].PersistentData = DataTree.FromList(new object[] { 2.0, 3.0 });
            sc.Inputs[1].PersistentData = DataTree.FromList(new object[] { 10.0 });
            g.Solve();
            Assert.True(sc.LastCompile.Ok, string.Join("\n", sc.LastCompile.Errors));
            Assert.Equal(new object[] { 12.0, 13.0 }, sc.Outputs[0].Data.AllData().ToArray());
            Assert.Contains("a + b = 13", (string)sc.Outputs[1].Data.AllData().Last());
        }

        [Fact]
        public void CompileErrorsHaveScriptLineNumbers()
        {
            var g = new NodeGraph();
            var sc = g.Add(new Parametrus.Scripting.ScriptNode());
            sc.SetScript("// comment\nresult = a +;\n", sc.InputDefs, sc.OutputDefs);
            g.Solve();
            Assert.False(sc.LastCompile.Ok);
            Assert.Contains(sc.Messages, m => m.Level == MessageLevel.Error && m.Text.StartsWith("Line 2"));
        }

        [Fact]
        public void PortsAndCodeSurviveSaveLoadAndWiresStay()
        {
            var g = new NodeGraph();
            var sl = g.Add(new SliderNode { Value = 4 });
            var sc = g.Add(new Parametrus.Scripting.ScriptNode());
            var add = g.Add(new AddNode());
            g.Connect(sl.Outputs[0], sc.Inputs[0]);
            g.Connect(sc.Outputs[0], add.Inputs[0]);
            add.Inputs[1].PersistentData = DataTree.FromList(new object[] { 1.0 });
            sc.SetScript("using System.Globalization;\nvar n = (int)a;\nsquares = Enumerable.Range(1, n).Select(i => (double)(i * i)).ToList();\nresult = a * 2;",
                new[] { new Parametrus.Scripting.ScriptParam { Name = "a", Type = "double" } },
                new[] { new Parametrus.Scripting.ScriptParam { Name = "result" }, new Parametrus.Scripting.ScriptParam { Name = "squares", Type = "double", Access = Access.List } });
            Assert.Contains(sc.Inputs[0], sl.Outputs[0].Targets);          // wire kept by name
            Assert.Contains(add.Inputs[0], sc.Outputs[0].Targets);
            g.Solve();
            Assert.Equal(9.0, add.Outputs[0].Data.FirstItem);
            Assert.Equal(new object[] { 1.0, 4.0, 9.0, 16.0 }, sc.Outputs[1].Data.AllData().ToArray());

            var g2 = GraphSerializer.Deserialize(GraphSerializer.Serialize(g)).Graph;
            var sc2 = g2.Nodes.OfType<Parametrus.Scripting.ScriptNode>().Single();
            Assert.Equal(3, sc2.Outputs.Count);   // result, squares, Log
            g2.Solve();
            Assert.Equal(9.0, g2.Nodes.OfType<AddNode>().Single().Outputs[0].Data.FirstItem);
        }

        [Fact]
        public void StairTowerFrameScriptMatchesNode()
        {
            var g = new NodeGraph();
            var node = g.Add(new StairTowerFrameNode());
            node.Inputs[4].PersistentData = DataTree.FromList(new object[] { 2400.0, 4800.0, 7500.0 });   // landing levels
            var tpl = Parametrus.Scripting.ScriptNode.TemplateFor(node);
            Assert.Equal("StairTowerFrame", tpl);
            var sc = g.Add(new Parametrus.Scripting.ScriptNode());
            sc.SetScript(Parametrus.Scripting.ScriptNode.Template(tpl),
                Parametrus.Scripting.ScriptNode.ParamsOf(node.Inputs), Parametrus.Scripting.ScriptNode.ParamsOf(node.Outputs));
            Assert.Equal(node.Inputs.Count, sc.Inputs.Count);
            Assert.Equal(node.Outputs.Count + 1, sc.Outputs.Count);   // + Log
            for (int i = 0; i < node.Inputs.Count; i++) sc.Inputs[i].PersistentData = node.Inputs[i].PersistentData;
            g.Solve();
            Assert.True(sc.LastCompile.Ok, string.Join("\n", sc.LastCompile.Errors));
            Assert.DoesNotContain(sc.Messages, m => m.Level == MessageLevel.Error);
            Assert.True(sc.Outputs[0].Data.DataCount > 0);
            for (int o = 0; o < node.Outputs.Count; o++)
                Assert.Equal(node.Outputs[o].Data.ToDisplayString(100000, 100000), sc.Outputs[o].Data.ToDisplayString(100000, 100000));
        }

        [Fact]
        public void StairTowerScriptMatchesNode()
        {
            var g = new NodeGraph();
            var node = g.Add(new StairTowerLayoutNode());
            var sc = g.Add(new Parametrus.Scripting.ScriptNode());
            var tpl = Parametrus.Scripting.ScriptNode.Template("StairTower");
            Assert.NotNull(tpl);
            sc.SetScript(tpl,
                Parametrus.Scripting.ScriptNode.ParseParams(Parametrus.Scripting.ScriptNode.StairTowerInputs),
                Parametrus.Scripting.ScriptNode.ParseParams(Parametrus.Scripting.ScriptNode.StairTowerOutputs));
            for (int i = 0; i < node.Inputs.Count; i++) sc.Inputs[i].PersistentData = node.Inputs[i].PersistentData;
            g.Solve();
            Assert.True(sc.LastCompile.Ok, string.Join("\n", sc.LastCompile.Errors));
            Assert.DoesNotContain(sc.Messages, m => m.Level == MessageLevel.Error);
            Assert.True(sc.Outputs[0].Data.DataCount > 0);
            for (int o = 0; o < node.Outputs.Count; o++)
                Assert.Equal(node.Outputs[o].Data.ToDisplayString(5000, 5000), sc.Outputs[o].Data.ToDisplayString(5000, 5000));
        }
    }

    public class PythonScriptTests
    {
        public PythonScriptTests() => Fixture.Init();

        [Fact]
        public void DefaultPythonScriptAddsAndLogs()
        {
            var g = new NodeGraph();
            var sc = g.Add(new Parametrus.Scripting.PythonScriptNode());
            sc.Inputs[0].PersistentData = DataTree.FromList(new object[] { 2.0, 3.0 });
            sc.Inputs[1].PersistentData = DataTree.FromList(new object[] { 10.0 });
            g.Solve();
            Assert.True(sc.LastCompile.Ok, string.Join("\n", sc.LastCompile.Errors));
            Assert.DoesNotContain(sc.Messages, m => m.Level == MessageLevel.Error);
            Assert.Equal(new object[] { 12.0, 13.0 }, sc.Outputs[0].Data.AllData().ToArray());
            Assert.Contains("a + b = 13.0", (string)sc.Outputs[1].Data.AllData().Last());
        }

        [Fact]
        public void PythonErrorsHaveScriptLineNumbers()
        {
            var g = new NodeGraph();
            var sc = g.Add(new Parametrus.Scripting.PythonScriptNode());
            sc.SetScript("# comment\nresult = a +\n", sc.InputDefs, sc.OutputDefs);
            g.Solve();
            Assert.False(sc.LastCompile.Ok);
            Assert.Contains(sc.Messages, m => m.Level == MessageLevel.Error && m.Text.StartsWith("Line 2"));

            sc.SetScript("def f(x):\n    return x / 0\n\nresult = f(a)\n", sc.InputDefs, sc.OutputDefs);
            sc.Inputs[0].PersistentData = DataTree.FromItem(1.0);
            g.Solve();
            Assert.Contains(sc.Messages, m => m.Level == MessageLevel.Error && m.Text.Contains("ZeroDivisionError") && m.Text.Contains("(line 2)"));
        }

        [Fact]
        public void PythonListsTreesGeometryAndSaveLoad()
        {
            var g = new NodeGraph();
            var sl = g.Add(new SliderNode { Value = 4 });
            var sc = g.Add(new Parametrus.Scripting.PythonScriptNode());
            var add = g.Add(new AddNode());
            g.Connect(sl.Outputs[0], sc.Inputs[0]);
            g.Connect(sc.Outputs[0], add.Inputs[0]);
            add.Inputs[1].PersistentData = DataTree.FromList(new object[] { 1.0 });
            sc.SetScript(
                "import math\n" +
                "n = int(a)\n" +
                "squares = [float(i * i) for i in range(1, n + 1)]\n" +
                "rows = [[i, i * 10] for i in range(3)]\n" +
                "pt = Point3(1, 2, math.sqrt(9))\n" +
                "total = sum(values)\n" +
                "Warn('careful') if n > 3 else None\n" +
                "result = a * 2\n",
                new[] { new Parametrus.Scripting.ScriptParam { Name = "a", Type = "double" }, new Parametrus.Scripting.ScriptParam { Name = "values", Type = "double", Access = Access.List } },
                new[] {
                    new Parametrus.Scripting.ScriptParam { Name = "result" },
                    new Parametrus.Scripting.ScriptParam { Name = "squares", Type = "double", Access = Access.List },
                    new Parametrus.Scripting.ScriptParam { Name = "rows", Access = Access.Tree },
                    new Parametrus.Scripting.ScriptParam { Name = "pt", Type = "Point3" },
                    new Parametrus.Scripting.ScriptParam { Name = "total", Type = "double" } });
            sc.Inputs[1].PersistentData = DataTree.FromList(new object[] { 1.5, 2.5 });
            Assert.Contains(sc.Inputs[0], sl.Outputs[0].Targets);
            g.Solve();
            Assert.DoesNotContain(sc.Messages, m => m.Level == MessageLevel.Error);
            Assert.Contains(sc.Messages, m => m.Level == MessageLevel.Warning && m.Text == "careful");
            Assert.Equal(9.0, add.Outputs[0].Data.FirstItem);
            Assert.Equal(new object[] { 1.0, 4.0, 9.0, 16.0 }, sc.Outputs[1].Data.AllData().ToArray());
            Assert.Equal(3, sc.Outputs[2].Data.BranchCount);
            Assert.Equal(new Point3(1, 2, 3), sc.Outputs[3].Data.FirstItem);
            Assert.Equal(4.0, sc.Outputs[4].Data.FirstItem);

            var g2 = GraphSerializer.Deserialize(GraphSerializer.Serialize(g)).Graph;
            var sc2 = g2.Nodes.OfType<Parametrus.Scripting.PythonScriptNode>().Single();
            Assert.Equal(6, sc2.Outputs.Count);   // 5 + Log
            Assert.Contains("math.sqrt", sc2.Code);
            g2.Solve();
            Assert.Equal(9.0, g2.Nodes.OfType<AddNode>().Single().Outputs[0].Data.FirstItem);
        }
    }
}
}
