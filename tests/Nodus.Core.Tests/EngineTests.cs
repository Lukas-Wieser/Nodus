using System.Linq;
using Nodus.Core.Data;
using Nodus.Core.Geometry;
using Nodus.Core.Graph;
using Nodus.Core.Nodes;
using Nodus.Core.Serialization;
using Nodus.Nodes.Standard;
using Xunit;

namespace Nodus.Core.Tests
{
    public class Fixture
    {
        static Fixture()
        {
            NodeRegistry.Register(typeof(Node).Assembly);
            NodeRegistry.Register(typeof(AddNode).Assembly);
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
        public void CollapseSeparateSimplify()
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
        public void LongestListRepeatsLastItem()
        {
            var (g, add) = AddGraph(new object[] { 1.0, 2.0, 3.0 }, new object[] { 10.0 });
            g.Solve();
            Assert.Equal(new object[] { 11.0, 12.0, 13.0 }, add.Outputs[0].Data.AllData().ToArray());
        }

        [Fact]
        public void ShortestListStops()
        {
            var (g, add) = AddGraph(new object[] { 1.0, 2.0, 3.0 }, new object[] { 10.0, 20.0 });
            add.Lacing = Lacing.Shortest;
            g.Solve();
            Assert.Equal(new object[] { 11.0, 22.0 }, add.Outputs[0].Data.AllData().ToArray());
        }

        [Fact]
        public void CrossProduct()
        {
            var (g, add) = AddGraph(new object[] { 1.0, 2.0 }, new object[] { 10.0, 20.0 });
            add.Lacing = Lacing.Cross;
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
            g2.Solve();
            Assert.Equal(26.0, e2.Outputs[0].Data.FirstItem);
        }

        [Fact]
        public void LegacyNamesStillLoad()
        {
            // files written before the rename use std.tree.flatten/graft/entwine and the modifiers Flatten/Graft
            var json = @"{ ""format"": ""nodus-graph"", ""version"": 1, ""nodes"": [
                { ""id"": ""00000000-0000-0000-0000-000000000001"", ""type"": ""std.tree.flatten"", ""x"": 0, ""y"": 0 },
                { ""id"": ""00000000-0000-0000-0000-000000000002"", ""type"": ""std.tree.graft"", ""x"": 0, ""y"": 0,
                  ""inputs"": [ { ""name"": ""Tree"", ""modifier"": ""Flatten, Reverse"" } ] },
                { ""id"": ""00000000-0000-0000-0000-000000000003"", ""type"": ""std.tree.entwine"", ""x"": 0, ""y"": 0,
                  ""inputs"": [ { ""name"": ""A"", ""modifier"": ""Graft"" } ] } ], ""wires"": [] }";
            var res = GraphSerializer.Deserialize(json);
            Assert.Empty(res.Warnings);
            var nodes = res.Graph.Nodes.ToList();
            Assert.Equal(3, nodes.Count);
            Assert.IsType<CollapseTreeNode>(nodes[0]);
            Assert.IsType<SeparateItemsNode>(nodes[1]);
            Assert.IsType<InputsToBranchesNode>(nodes[2]);
            Assert.Equal(PortModifier.Collapse | PortModifier.Reverse, nodes[1].Inputs[0].Modifier);
            Assert.Equal(PortModifier.Separate, nodes[2].Inputs[0].Modifier);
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
            var file = System.IO.Path.Combine(System.AppContext.BaseDirectory, "../../../../../examples/portal-frame.nodus");
            var res = GraphSerializer.Load(file);
            Assert.Equal(2, res.Warnings.Count(w => w.Contains("tekla.model")));
            res.Graph.Solve();
            var panel = res.Graph.Nodes.OfType<PanelNode>().Single();
            var pts = panel.Outputs[0].Data.AllData().Cast<Point3>().ToList();
            Assert.Equal(5, pts.Count);
            Assert.Equal(new Point3(24000, 0, 4500), pts[4]);
        }

        [Fact]
        public void RegistryContainsNodes()
        {
            Assert.NotNull(NodeRegistry.Find("std.math.add"));
            Assert.NotNull(NodeRegistry.Find("core.input.slider"));
            Assert.Empty(NodeRegistry.LoadErrors);
        }
    }
}
