// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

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
    /// <summary>Nodes and engine behaviour added for importing larger definitions.</summary>
    public class ImportNodeTests
    {
        public ImportNodeTests() => Fixture.Init();

        private static (NodeGraph g, Node n) One(string type, params DataTree[] inputs)
        {
            var g = new NodeGraph();
            var n = NodeRegistry.Create(type);
            g.Add(n);
            for (int i = 0; i < inputs.Length; i++) if (inputs[i] != null) n.Inputs[i].PersistentData = inputs[i];
            g.Solve();
            return (g, n);
        }

        private static DataTree L(params object[] items) => DataTree.FromList(items.ToList());

        [Fact]
        public void MapPathsWithSeveralRulesAndItemIndex()
        {
            var t = new DataTree();
            t.AddRange(new object[] { 1, 2, 3 }, DataPath.Parse("{0}"));
            t.AddRange(new object[] { 4, 5 }, DataPath.Parse("{1}"));
            // transpose: {A}(i) -> {i}(A); a second rule for deeper paths is not used here
            var (_, n) = One("std.tree.mappaths", t, L("{A}(i)", "{B;A}(i)"), L("{i}(A)", "{B;i}(A)"));
            var r = n.Outputs[0].Data;
            Assert.Equal(new object[] { 1, 4 }, r.Branch(DataPath.Parse("{0}")).ToArray());
            Assert.Equal(new object[] { 3 }, r.Branch(DataPath.Parse("{2}")).ToArray());

            var t2 = new DataTree();
            t2.AddRange(new object[] { "a" }, DataPath.Parse("{3;7}"));
            t2.AddRange(new object[] { "b" }, DataPath.Parse("{3;9}"));
            var (_, n2) = One("std.tree.mappaths", t2, L("{A;B}"), L("{A;path_index}"));
            Assert.Equal(new[] { "{3;0}", "{3;1}" }, n2.Outputs[0].Data.Paths.Select(p => p.ToString()).ToArray());
            var (_, n3) = One("std.tree.mappaths", t2, L("{*;B}"), L("{B;1}"));
            Assert.Equal(new[] { "{7;1}", "{9;1}" }, n3.Outputs[0].Data.Paths.Select(p => p.ToString()).ToArray());
        }

        [Fact]
        public void PathMaskAlternatives()
        {
            Assert.True(new PathMask("{0,2;*}").Matches(DataPath.Parse("{2;5}")));
            Assert.False(new PathMask("{0,2;*}").Matches(DataPath.Parse("{1;5}")));
        }

        [Fact]
        public void NullCheckTreatsEmptyInputAsNull()
        {
            var (_, n) = One("std.logic.nullcheck", new DataTree());
            Assert.Equal(true, n.Outputs[0].Data.AllData().Single());
            Assert.Equal(true, n.Outputs[1].Data.AllData().Single());
        }

        [Fact]
        public void ReplaceValuesRemovesWithoutReplacement()
        {
            var (_, n) = One("std.list.replacevalues", L(1.0, null, 3.0), L(""), null);
            Assert.Equal(new object[] { 1.0, 3.0 }, n.Outputs[0].Data.AllData().ToArray());
            var (_, n2) = One("std.list.replacevalues", L("a", "b"), L("b"), L("x"));
            Assert.Equal(new object[] { "a", "x" }, n2.Outputs[0].Data.AllData().ToArray());
        }

        [Fact]
        public void PickAndRouteStreams()
        {
            var (_, p) = One("std.flow.pickstream", L(1), L("a"), L("b"));
            Assert.Equal("b", p.Outputs[0].Data.AllData().Single());
            var (_, r) = One("std.flow.routestream", L("x"), L(1));
            Assert.True(r.Outputs[0].Data.IsEmpty);
            Assert.Equal("x", r.Outputs[1].Data.AllData().Single());
        }

        [Fact]
        public void TotalAndDifferences()
        {
            var (_, t) = One("std.math.total", L(1.0, 2.0, 3.0));
            Assert.Equal(6.0, t.Outputs[0].Data.AllData().Single());
            Assert.Equal(new object[] { 1.0, 3.0, 6.0 }, t.Outputs[1].Data.AllData().ToArray());
            var (_, d) = One("std.math.differences", L(1.0, 4.0, 9.0));
            Assert.Equal(new object[] { 3.0, 5.0 }, d.Outputs[0].Data.AllData().ToArray());
        }

        [Fact]
        public void TextMatchesWildcards()
        {
            var (_, n) = One("std.text.matches", L("11*2030"), L("*#"));
            Assert.Equal(true, n.Outputs[0].Data.AllData().Single());
        }

        [Fact]
        public void PlaceholderKeepsPortsWhenSaved()
        {
            var g = new NodeGraph();
            var p = new PlaceholderNode();
            p.ReadState(new System.Collections.Generic.Dictionary<string, string> { ["original"] = "X", ["inputs"] = "A|B|C", ["outputs"] = "R|S" });
            g.Add(p);
            var g2 = GraphSerializer.Deserialize(GraphSerializer.Serialize(g)).Graph;
            var p2 = g2.Nodes.OfType<PlaceholderNode>().Single();
            Assert.Equal(3, p2.Inputs.Count);
            Assert.Equal(new[] { "R", "S" }, p2.Outputs.Select(o => o.Name).ToArray());
        }

        [Fact]
        public void ReceiverInsideComponentFindsOuterSenderAndOptionalInput()
        {
            // inner graph: optional input (unused) + receiver "K" -> output
            var inner = new NodeGraph();
            var cin = new ComponentInputNode { Label = "In", Optional = true };
            var rec = new RemoteReceiverNode { Key = "K", AutoKey = false };
            var cout = new ComponentOutputNode { Label = "Out" };
            inner.Add(cin); inner.Add(rec); inner.Add(cout);
            inner.Connect(rec.Outputs[0], cout.Inputs[0]);
            var def = new ComponentDefinition { Id = "custom.test-remote.000001", Name = "T", Graph = GraphSerializer.Serialize(inner) };
            ComponentLibrary.Register(def);

            var g = new NodeGraph();
            var tb = new PanelNode { Text = "42" };
            var snd = new RemoteSenderNode { Key = "K", AutoKey = false };
            var inst = NodeRegistry.Create(def.Id);
            g.Add(tb); g.Add(snd); g.Add(inst);
            g.Connect(tb.Outputs[0], snd.Inputs[0]);
            Assert.False(inst.Inputs[0].IsRequired);
            g.Solve();
            Assert.Equal("42", inst.Outputs[0].Data.AllData().Single());
        }

        [Fact]
        public void ValuePickerGivesVectors()
        {
            var g = new NodeGraph();
            var v = new ValuePickerNode { ItemsText = "+x={1,0,0}\n-z={0,0,-1}", SelectedIndex = 1 };
            g.Add(v);
            g.Solve();
            Assert.Equal(new Vector3(0, 0, -1), v.Outputs[0].Data.AllData().Single());
        }

        [Fact]
        public void MultiplyPointAndVectorIsComponentWise()
        {
            var (_, n) = One("std.math.multiply", DataTree.FromItem(new Point3(1, 2, 3)), DataTree.FromItem(new Vector3(4, 5, 6)));
            Assert.Equal(new Point3(4, 10, 18), n.Outputs[0].Data.AllData().Single());
            var (_, v) = One("std.math.multiply", DataTree.FromItem(new Vector3(0, -2750, 28600)), DataTree.FromItem(new Vector3(0, -1, 0)));
            Assert.Equal(2750.0, v.Outputs[0].Data.AllData().Single());
        }
    

        [Fact]
        public void ListOutputPerItemGetsSubBranchWhenSeveralBranches()
        {
            var t = new DataTree();
            t.Add("1 2", DataPath.Parse("{0}"));
            t.Add("3 4 5", DataPath.Parse("{1}"));
            var (_, n) = One("std.text.split", t, L(" "));
            Assert.Equal(new[] { "{0;0}", "{1;0}" }, n.Outputs[0].Data.Paths.Select(p => p.ToString()).ToArray());
            // a single branch with one item keeps its path
            var (_, n1) = One("std.text.split", L("1 2"), L(" "));
            Assert.Equal(new[] { "{0}" }, n1.Outputs[0].Data.Paths.Select(p => p.ToString()).ToArray());
        }

        [Fact]
        public void OutputPathsFollowDeeperInputOnTie()
        {
            var pattern = new DataTree(); pattern.Add(0, DataPath.Parse("{0;0}")); pattern.Add(0, DataPath.Parse("{0;1}"));
            var a = new DataTree(); a.Add("x", DataPath.Parse("{0;0;0}")); a.Add("y", DataPath.Parse("{0;1;0}"));
            var (_, n) = One("std.list.interleave", pattern, a);
            Assert.Equal(new[] { "{0;0;0}", "{0;1;0}" }, n.Outputs[0].Data.Paths.Select(p => p.ToString()).ToArray());
        }

        [Fact]
        public void SimplifyRemovesAllSharedIndices()
        {
            var t = new DataTree();
            for (int k = 0; k < 3; k++) t.Add(k, new DataPath(0, k, 0, 0));
            Assert.Equal(new[] { "{0}", "{1}", "{2}" }, t.Simplify().Paths.Select(p => p.ToString()).ToArray());
            Assert.Equal(new[] { "{0;0;0}", "{1;0;0}", "{2;0;0}" }, t.Simplify(true).Paths.Select(p => p.ToString()).ToArray());
        }

        [Fact]
        public void PathMaskRangesAndOr()
        {
            var m = new Parametrus.Nodes.Standard.PathMask("{?;?;(0to6)or(13,14);*}");
            Assert.True(m.Matches(DataPath.Parse("{0;0;6;3}")));
            Assert.True(m.Matches(DataPath.Parse("{0;0;13}")));
            Assert.False(m.Matches(DataPath.Parse("{0;0;7;1}")));
            Assert.True(new Parametrus.Nodes.Standard.PathMask("{1..3;!2}").Matches(DataPath.Parse("{2;5}")));
            Assert.False(new Parametrus.Nodes.Standard.PathMask("{1..3;!2}").Matches(DataPath.Parse("{2;2}")));
        }

        [Fact]
        public void DifferencesWithLeadingZero()
        {
            var (_, n) = One("std.math.differences", L(1.0, 3.0, 6.0), L(true));
            Assert.Equal(new object[] { 0.0, 2.0, 3.0 }, n.Outputs[0].Data.AllData().ToArray());
        }

        [Fact]
        public void SwapLastSimplifiesFirst()
        {
            string Show(DataTree t) => string.Join(" ", t.Paths.Select(p => p + string.Concat(t.Branch(p).Select(o => o.ToString()))));
            DataTree Tree(params (string p, string[] v)[] b) { var t = new DataTree(); foreach (var x in b) t.AddRange(x.v, DataPath.Parse(x.p)); return t; }
            Assert.Equal("{0}a {1}b {2}c", Show(One("std.tree.swaplast", Tree(("{0}", new[] { "a", "b", "c" }))).Item2.Outputs[0].Data));
            Assert.Equal("{0}ab", Show(One("std.tree.swaplast", Tree(("{0}", new[] { "a" }), ("{1}", new[] { "b" }))).Item2.Outputs[0].Data));
            Assert.Equal("{0}ac {1}bd", Show(One("std.tree.swaplast", Tree(("{0;0}", new[] { "a", "b" }), ("{1;0}", new[] { "c", "d" }))).Item2.Outputs[0].Data));
            Assert.Equal("{0;0}ac {0;1}bd {1;0}eg {1;1}fh", Show(One("std.tree.swaplast", Tree(("{0;0}", new[] { "a", "b" }), ("{0;1}", new[] { "c", "d" }), ("{1;0}", new[] { "e", "f" }), ("{1;1}", new[] { "g", "h" }))).Item2.Outputs[0].Data));
        }

        [Fact]
        public void ChunkWithZeroSizeGivesEmptyBranchBelowSourcePath()
        {
            var (_, n) = One("std.list.chunk", L("a", "b"), L(1, 0, 1));
            var t = n.Outputs[0].Data;
            Assert.Equal(new[] { "{0;0}", "{0;1}", "{0;2}" }, t.Paths.Select(p => p.ToString()).ToArray());
            Assert.Empty(t.Branch(DataPath.Parse("{0;1}")));
        }

        [Fact]
        public void TieKeepsEarlierInputUnlessDeeperExtendsIt()
        {
            var a = new DataTree(); a.Add(1.0, DataPath.Parse("{0}")); a.Add(2.0, DataPath.Parse("{1}"));
            var b = new DataTree(); b.Add(1.0, DataPath.Parse("{0;0}")); b.Add(2.0, DataPath.Parse("{1;0}"));
            var (_, n) = One("std.math.add", a, b);
            Assert.Equal(new[] { "{0;0}", "{1;0}" }, n.Outputs[0].Data.Paths.Select(p => p.ToString()).ToArray());
            var c = new DataTree(); c.Add(1.0, DataPath.Parse("{1}")); c.Add(2.0, DataPath.Parse("{2}"));
            var d = new DataTree(); d.Add(1.0, DataPath.Parse("{0;0}")); d.Add(2.0, DataPath.Parse("{0;1}"));
            var (_, m) = One("std.math.add", c, d);
            Assert.Equal(new[] { "{1}", "{2}" }, m.Outputs[0].Data.Paths.Select(p => p.ToString()).ToArray());
        }

        [Fact]
        public void PickByPatternFollowsPatternLength()
        {
            var (_, n) = One("std.flow.pickpattern", L(1, 1), L("a", "b", "c"), L("x", "y"));
            Assert.Equal(new object[] { "x", "y" }, n.Outputs[0].Data.AllData().ToArray());
        }

        [Fact]
        public void PathMaskAcceptsIntervalText()
        {
            var t = new DataTree(); for (int i = 0; i < 8; i++) t.Add((double)i, new DataPath(0, i));
            var (_, n) = One("std.tree.filterpaths", t, L("{?;[0 To 5]}"));
            Assert.Equal(6, n.Outputs[0].Data.BranchCount);
        }

        [Fact]
        public void ListOutputsOverSeveralBranchesGetSubBranch()
        {
            var t = new DataTree();
            t.AddRange(new object[] { 1.0, 2.0, 3.0 }, DataPath.Parse("{0;0}"));
            t.AddRange(new object[] { 4.0, 5.0 }, DataPath.Parse("{0;1}"));
            var (_, s) = One("std.list.splitat", t);
            Assert.Equal(new[] { "{0;0;0}", "{0;1;0}" }, s.Outputs[1].Data.Paths.Select(p => p.ToString()).ToArray());
            var (_, o) = One("std.list.sortitems", t);
            Assert.Equal(new[] { "{0;0}", "{0;1}" }, o.Outputs[0].Data.Paths.Select(p => p.ToString()).ToArray());
        }

        [Fact]
        public void DeleteConsecutiveAddsSubBranchPerCall()
        {
            var t = new DataTree();
            t.AddRange(new object[] { 1.0, 1.0, 2.0 }, DataPath.Parse("{0;0}"));
            t.AddRange(new object[] { 3.0 }, DataPath.Parse("{0;1}"));
            var (_, n) = One("std.list.removeconsecutive", t);
            Assert.Equal(new[] { "{0;0;0}", "{0;1;0}" }, n.Outputs[0].Data.Paths.Select(p => p.ToString()).ToArray());
        }

        [Fact]
        public void SimplifySingleBranchKeepsFirstIndex()
        {
            var t = new DataTree();
            t.AddRange(new object[] { 3160.0, 3160.0 }, DataPath.Parse("{1;0}"));
            Assert.Equal("{1}", t.Simplify().Paths.Single().ToString());
            // several branches: shared positions go, empty branches stay (GH)
            var u = new DataTree();
            u.AddRange(new object[] { 1.0 }, DataPath.Parse("{2;0;1}"));
            u.EnsureBranch(DataPath.Parse("{2;0;2}"));
            Assert.Equal(new[] { "{1}", "{2}" }, u.Simplify().Paths.Select(p => p.ToString()).ToArray());
        }

        [Fact]
        public void DivideByDistancesAndGroupByMaxSum()
        {
            var line = DataTree.FromItem(new Line3(new Point3(0, 0, 0), new Point3(0, 0, 28600)));
            var (_, n) = One("std.geo.dividedistances", line, L(10000.0, 10000.0, 8800.0));
            Assert.Equal(new[] { 0.0, 10000, 20000, 28600 }, n.Outputs[0].Data.AllData().Cast<Point3>().Select(p => p.Z).ToArray());
            // the sequence repeats until the end of the curve; points go into a sub-branch per curve (GH: {0;0})
            var l2 = DataTree.FromItem(new Line3(new Point3(-5680, 0, 28600), new Point3(-5680, -31400, 28600)));
            var (_, n2) = One("std.geo.dividedistances", l2, L(13800.0));
            Assert.Equal(new[] { 0.0, -13800, -27600, -31400 }, n2.Outputs[0].Data.AllData().Cast<Point3>().Select(p => System.Math.Round(p.Y, 6)).ToArray());
            Assert.Equal("{0;0}", n2.Outputs[0].Data.Paths.Single().ToString());
            var (_, g) = One("std.list.groupbysum", L(5.0, 5.0, 3.0, 9.0), L(10.0));
            Assert.Equal(new[] { "{0}", "{1}", "{2}" }, g.Outputs[0].Data.Paths.Select(p => p.ToString()).ToArray());
        }

        [Fact]
        public void CurveIntersectionsWithPolyline()
        {
            var a = DataTree.FromItem(new Line3(new Point3(0, -5, 0), new Point3(0, 5, 0)));
            var b = DataTree.FromItem(new Polyline3(new[] { new Point3(-5, 1, 0), new Point3(5, 1, 0), new Point3(5, 3, 0) }));
            var (_, n) = One("std.geo.curveintersect", a, b);
            Assert.Equal(new Point3(0, 1, 0), n.Outputs[0].Data.AllData().Single());
        }

        [Fact]
        public void AddWithEmptyOperandPassesTheOther()
        {
            var (_, n) = One("std.math.add", L(2.0), new DataTree());
            Assert.Equal(2.0, n.Outputs[0].Data.AllData().Single());
        }
    }
}
