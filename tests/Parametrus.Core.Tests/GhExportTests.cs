// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Parametrus.Core.Graph;
using Parametrus.Core.Serialization;
using Parametrus.GhImport;
using Parametrus.Nodes.Standard;
using Xunit;

namespace Parametrus.Core.Tests
{
    public class GhExportTests
    {
        static GhExportTests()
        {
            NodeRegistry.Register(typeof(Node).Assembly);
            NodeRegistry.Register(typeof(StandardLibrary).Assembly);
        }

        private static PortNames Ports(string type)
        {
            try
            {
                var n = NodeRegistry.Create(type);
                return new PortNames { Inputs = n.Inputs.Select(i => i.Name).ToArray(), Outputs = n.Outputs.Select(o => o.Name).ToArray(),
                    Defaults = n.Inputs.Select(i => i.IsSetting ? null : Parametrus.Core.Serialization.ValueSerializer.Write(i.DefaultValue)).ToArray() };
            }
            catch (Exception) { return null; }
        }

        // ------------------------------------------------------------ helpers
        private static JsonObject Node(string id, string type, double x = 0, double y = 0, string label = null, JsonObject state = null, params JsonObject[] inputs)
        {
            var n = new JsonObject { ["id"] = id, ["type"] = type, ["x"] = x, ["y"] = y };
            if (label != null) n["label"] = label;
            if (state != null) n["state"] = state;
            n["inputs"] = new JsonArray(inputs.Select(i => (JsonNode)i).ToArray());
            return n;
        }

        private static JsonObject In(params (string t, string v)[] values) =>
            new JsonObject { ["data"] = new JsonObject { ["{0}"] = new JsonArray(values.Select(v => (JsonNode)new JsonObject { ["t"] = v.t, ["v"] = v.v }).ToArray()) } };

        private static JsonObject Wire(string from, int o, string to, int i) => new JsonObject { ["from"] = from, ["output"] = o, ["to"] = to, ["input"] = i };

        private static string Graph(IEnumerable<JsonObject> nodes, IEnumerable<JsonObject> wires, JsonArray groups = null, JsonArray components = null)
        {
            var g = new JsonObject
            {
                ["format"] = "parametrus-graph", ["version"] = 1, ["meta"] = new JsonObject(),
                ["nodes"] = new JsonArray(nodes.Select(n => (JsonNode)n).ToArray()),
                ["wires"] = new JsonArray(wires.Select(w => (JsonNode)w).ToArray()),
            };
            if (groups != null) g["groups"] = groups;
            if (components != null) g["components"] = components;
            return g.ToJsonString();
        }

        private static string Id(int k) => $"00000000-0000-0000-0000-{k:D12}";

        /// <summary>Export, then import again.</summary>
        private static (ExportResult ex, JsonObject back) RoundTrip(string json)
        {
            var ex = Exporter.ExportFile(json, "test.gh", Ports);
            var r = new Converter().Convert(ex.Data, "test.gh");
            return (ex, (JsonObject)JsonNode.Parse(r.Json));
        }

        private static List<JsonObject> Nodes(JsonObject g) => ((JsonArray)g["nodes"]).OfType<JsonObject>().ToList();
        private static List<JsonObject> Wires(JsonObject g) => ((JsonArray)g["wires"]).OfType<JsonObject>().ToList();
        private static JsonObject OfType(JsonObject g, string type) => Nodes(g).Single(n => (string)n["type"] == type);

        private static List<ArchiveChunk> Objects(byte[] file)
        {
            var root = ArchiveReader.Read(file);
            return root.First("Definition").First("DefinitionObjects").Chunks;
        }

        private static string ObjName(ArchiveChunk o) => (string)o.Map()["Name"];

        // ------------------------------------------------------------ archive
        [Fact]
        public void ArchiveWriterIsReadBackUnchanged()
        {
            var g = Guid.NewGuid();
            var root = new ArchiveChunk { Name = "Root", Index = -1 };
            root.Set("b", true).Set("i", 42).Set("d", 1.5).Set("s", "Äpfel ü").Set("g", g, ArchiveType.Guid).Set("v", new[] { 0, 2, 2 })
                .Set("p", new[] { 1f, 2f }).Set("r", new[] { 1f, 2f, 3f, 4f }).Set("pt", new[] { 1.0, 2.0, 3.0 })
                .Set("iv", new[] { 0.5, 9.0 }, ArchiveType.Interval).Set("c", "#2940C5", ArchiveType.Colour).Set("raw", new byte[] { 1, 2, 3 })
                .Set("x", "idx", null, 3).Set("t", 638000000000000000L, ArchiveType.Date)
                .Set("f", 0.25f).Set("ip", new[] { 570, -222 }).Set("dec", 0.6m);
            root.Set("pl", new[] { 1.0, 2, 3, 1, 0, 0, 0, 1, 0 }, ArchiveType.Plane);
            root.Add("Child", 7).Set("n", new string('a', 300));
            var back = ArchiveReader.Read(ArchiveWriter.Write(root));
            var m = back.Map();
            Assert.Equal(true, m["b"]);
            Assert.Equal(42, m["i"]);
            Assert.Equal(1.5, m["d"]);
            Assert.Equal("Äpfel ü", m["s"]);
            Assert.Equal(g.ToString(), m["g"]);
            Assert.Equal(new[] { 0, 2, 2 }, (int[])m["v"]);
            Assert.Equal(new[] { 1.0, 2.0 }, (double[])m["p"]);
            Assert.Equal(new[] { 1.0, 2.0, 3.0, 4.0 }, (double[])m["r"]);
            Assert.Equal(new[] { 1.0, 2.0, 3.0 }, (double[])m["pt"]);
            Assert.Equal(new[] { 0.5, 9.0 }, (double[])m["iv"]);
            Assert.Equal("c54029ff", m["c"]);   // B, G, R, A
            Assert.Equal(new byte[] { 1, 2, 3 }, (byte[])m["raw"]);
            Assert.Equal("idx", m["x[3]"]);
            Assert.Equal(638000000000000000L, m["t"]);
            Assert.Equal(0.25, m["f"]);
            Assert.Equal(new[] { 570, -222 }, (int[])m["ip"]);
            Assert.Equal("decimal", m["dec"]);
            Assert.Equal(new[] { 1.0, 2, 3, 1, 0, 0, 0, 1, 0 }, (double[])m["pl"]);
            Assert.Equal("ip", back.Items[back.Items.FindIndex(i => i.Name == "dec") - 1].Name);   // 16 bytes read, next item intact
            var child = back.Chunks.Single();
            Assert.Equal(("Child", 7), (child.Name, child.Index));
            Assert.Equal(300, ((string)child.Map()["n"]).Length);
        }

        // ------------------------------------------------------------ simple graphs
        [Fact]
        public void SliderAddAndTextBoxSurviveTheRoundTrip()
        {
            var json = Graph(new[]
            {
                Node(Id(1), "core.input.slider", 0, 0, "Width", new JsonObject { ["min"] = "0.0", ["max"] = "10.0", ["decimals"] = "1", ["value"] = "2.5" }),
                Node(Id(2), "std.math.add", 300, 0, null, null, new JsonObject(), In(("num", "4.0"))),
                Node(Id(3), "core.input.textbox", 600, 0, null, new JsonObject { ["text"] = "", ["multiline"] = "1", ["w"] = "140", ["h"] = "80" }, new JsonObject()),
            }, new[] { Wire(Id(1), 0, Id(2), 0), Wire(Id(2), 0, Id(3), 0) });
            var (ex, back) = RoundTrip(json);
            Assert.Equal(0, ex.DroppedWires);
            Assert.Equal(new[] { "Number Slider", "Addition", "Panel" }, Objects(ex.Data).Select(ObjName));
            var s = OfType(back, "core.input.slider");
            Assert.Equal("Width", (string)s["label"]);
            Assert.Equal("2.5", (string)s["state"]["value"]);
            Assert.Equal("10.0", (string)s["state"]["max"]);
            var add = OfType(back, "std.math.add");
            Assert.Equal("4.0", (string)add["inputs"][1]["data"]["{0}"][0]["v"]);
            Assert.Equal(2, Wires(back).Count);
            // positions are kept
            Assert.Equal(300.0, (double)add["x"], 0);
        }

        [Fact]
        public void StoredValuesKeepTheirType()
        {
            var json = Graph(new[]
            {
                Node(Id(1), "core.param.data", 0, 0, null, null,
                    In(("num", "1.5"), ("int", "7"), ("str", "abc"), ("bool", "1"), ("pt", "1.0;2.0;3.0"), ("vec", "0.0;0.0;1.0"), ("iv", "0.0;5.0"))),
            }, new JsonObject[0]);
            var (_, back) = RoundTrip(json);
            var vals = ((JsonArray)OfType(back, "core.param.data")["inputs"][0]["data"]["{0}"]).Select(v => ((string)v["t"], (string)v["v"])).ToList();
            Assert.Equal(new[] { ("num", "1.5"), ("int", "7"), ("str", "abc"), ("bool", "1"), ("pt", "1.0;2.0;3.0"), ("vec", "0.0;0.0;1.0"), ("iv", "0.0;5.0") }, vals);
        }

        [Fact]
        public void InputModifiersAndWireDisplayAreKept()
        {
            var inp = new JsonObject { ["modifier"] = "Collapse, Reverse", ["wires"] = "faint" };
            var json = Graph(new[]
            {
                Node(Id(1), "core.param.number", 0, 0, null, null, In(("num", "1.0"), ("num", "2.0"))),
                Node(Id(2), "std.list.count", 300, 0, null, null, inp),
            }, new[] { Wire(Id(1), 0, Id(2), 0) });
            var (_, back) = RoundTrip(json);
            var c = OfType(back, "std.list.count");
            Assert.Equal("Collapse, Reverse", (string)c["inputs"][0]["modifier"]);
            Assert.Equal("faint", (string)c["inputs"][0]["wires"]);
        }

        [Fact]
        public void PortExpressionsBecomeParameterExpressions()
        {
            var cnt = Node(Id(2), "std.list.count", 300, 0, null, null, new JsonObject { ["expression"] = "x+1" });
            cnt["outputs"] = new JsonArray(new JsonObject { ["name"] = "Count", ["expression"] = "x-2" });
            var json = Graph(new[] { Node(Id(1), "core.param.number", 0, 0, null, null, In(("num", "1.0"))), cnt }, new[] { Wire(Id(1), 0, Id(2), 0) });
            var (ex, back) = RoundTrip(json);
            var c = Objects(ex.Data).Single(o => ObjName(o) == "List Length").First("Container");
            Assert.Equal("x+1", c.First("param_input").Map()["InternalExpression"]);
            Assert.Equal("x-2", c.First("param_output").Map()["InternalExpression"]);
            var b = OfType(back, "std.list.count");
            Assert.Equal("x+1", (string)b["inputs"][0]["expression"]);
            Assert.Equal("x-2", (string)b["outputs"][0]["expression"]);
            Assert.DoesNotContain(Nodes(back), n => (string)n["type"] == "std.math.formula");
        }

        [Fact]
        public void StandardNodesHaveTheirCounterparts()
        {
            var types = new[] { ("std.geo.pointxyz", "Construct Point"), ("std.math.minimum", "Minimum"), ("std.math.sin", "Sine"),
                                ("std.list.reverseorder", "Reverse List"), ("std.list.rotate", "Shift List"), ("std.tree.itemat", "Tree Item"),
                                ("std.set.intersection", "Set Intersection"), ("std.text.substring", "Text Fragment") };
            var json = Graph(types.Select((t, k) => Node(Id(k + 1), t.Item1, 0, 100 * k)), new JsonObject[0]);
            var (ex, back) = RoundTrip(json);
            Assert.Equal(0, ex.Placeholders);
            Assert.Equal(types.Select(t => t.Item2).OrderBy(x => x), Objects(ex.Data).Select(ObjName).OrderBy(x => x));
            Assert.Equal(types.Select(t => t.Item1).OrderBy(x => x), Nodes(back).Select(n => (string)n["type"]).OrderBy(x => x));
        }

        private static readonly string[] PartPorts = { "Profile", "Material", "Class", "Name", "Part Prefix", "Assembly Prefix", "Finish",
            "Position Plane", "Plane Offset", "Rotation", "Rotation Offset", "Position Depth", "Depth Offset", "Run" };

        // the Tekla nodes are not registered in these tests: their ports as the Tekla host defines them
        private static PortNames TeklaPorts(string type) =>
            type == "tekla.model.beam" ? new PortNames { Inputs = new[] { "Start", "End" }.Concat(PartPorts).ToArray(), Outputs = new[] { "Beam" } }
            : type == "tekla.model.column" ? new PortNames { Inputs = new[] { "Base", "Height" }.Concat(PartPorts).ToArray(), Outputs = new[] { "Column" } }
            : Ports(type);

        private static List<string> InnerObjects(ArchiveChunk cluster) =>
            ArchiveReader.Read((byte[])cluster.First("Container").Map()["ClusterDocument"]).First("DefinitionObjects").Chunks.Select(ObjName).ToList();
        private static List<string> InnerIds(ArchiveChunk cluster) =>
            ArchiveReader.Read((byte[])cluster.First("Container").Map()["ClusterDocument"]).First("DefinitionObjects").Chunks.Select(o => o.Map()["GUID"].ToString()).ToList();
        private static ArchiveChunk ClusterNamed(List<ArchiveChunk> cl, string nick) => cl.Single(c => (string)c.First("Container").Map()["NickName"] == nick);

        [Fact]
        public void BeamAndColumnAreBuiltFromTeklaObjects()
        {
            var json = Graph(new[]
            {
                Node(Id(1), "core.param.point", 0, 0, null, null, In(("pt", "0;0;0"))),
                Node(Id(2), "tekla.model.beam", 300, 0),
                Node(Id(3), "tekla.model.column", 300, 300),
                Node(Id(4), "tekla.model.column", 300, 600, null, null, new JsonObject(), new JsonObject(), new JsonObject(), In(("str", "C30/37"))),
            }, new[] { Wire(Id(1), 0, Id(2), 0), Wire(Id(1), 0, Id(2), 1), Wire(Id(1), 0, Id(3), 0), Wire(Id(1), 0, Id(4), 0) });
            var ex = Exporter.ExportFile(json, "t.gh", TeklaPorts);
            Assert.Equal(0, ex.Placeholders);
            Assert.Equal(3, ex.Emulated);
            Assert.Equal(0, ex.DroppedWires);
            var cl = Objects(ex.Data).Where(o => ObjName(o) == "Cluster").ToList();
            var beam = InnerObjects(ClusterNamed(cl, "Beam"));
            Assert.Contains("Line", beam);
            Assert.Contains("Part Attributes", beam);
            Assert.Contains("Position", beam);
            Assert.Contains("Beam", beam);
            Assert.Equal(16 + 1 + 4 + 1, beam.Count);   // input hooks, output hook, line + attributes + position + beam, marker panel
            // the objects of the current Tekla link: steel beam, steel column, concrete column for a concrete grade
            Assert.Contains(Exporter.TeklaBeamSteel, InnerIds(ClusterNamed(cl, "Beam")));
            var columns = cl.Where(c => (string)c.First("Container").Map()["NickName"] == "Column").ToList();
            Assert.All(columns, c => Assert.Contains("Line SDL", InnerObjects(c)));
            Assert.Single(columns, c => InnerIds(c).Contains(Exporter.TeklaColumnSteel));
            Assert.Single(columns, c => InnerIds(c).Contains(Exporter.TeklaColumnConcrete));
            // the import gives the original nodes back
            var back = (JsonObject)JsonNode.Parse(new Converter().Convert(ex.Data, "t.gh").Json);
            Assert.Equal(new[] { "core.param.point", "tekla.model.beam", "tekla.model.column", "tekla.model.column" }, Nodes(back).Select(n => (string)n["type"]).OrderBy(x => x));
            Assert.Equal(4, Wires(back).Count);
        }

        [Fact]
        public void ConsecutivePairsAreBuiltFromListObjects()
        {
            var open = Node(Id(2), "std.list.pairs", 300, 0);
            var closed = Node(Id(3), "std.list.pairs", 300, 300, null, null, new JsonObject(), In(("bool", "1")));
            var json = Graph(new[] { Node(Id(1), "core.param.number", 0, 0, null, null, In(("num", "1.0"), ("num", "2.0"))), open, closed },
                             new[] { Wire(Id(1), 0, Id(2), 0), Wire(Id(1), 0, Id(3), 0) });
            var (ex, back) = RoundTrip(json);
            Assert.Equal(2, ex.Emulated);
            var cl = Objects(ex.Data).Where(o => ObjName(o) == "Cluster").Select(InnerObjects).ToList();
            Assert.Contains(cl, x => x.Count(o => o == "Shift List") == 2 && x.Contains("Reverse List"));   // open: both ends cut
            Assert.Contains(cl, x => x.Count(o => o == "Shift List") == 1 && !x.Contains("Reverse List"));  // closed: shifted around
            Assert.Equal(2, Nodes(back).Count(n => (string)n["type"] == "std.list.pairs"));
        }

        [Fact]
        public void TwoTypesWithOneNameStayApart()
        {
            // geometry rotation (another id than the vector one) is kept as import placeholder and written as itself again
            var ph = Node(Id(1), "core.import.placeholder", 0, 0, "Rotate", new JsonObject { ["original"] = "Rotate", ["inputs"] = "Geometry|Angle|Plane", ["outputs"] = "Geometry|Transform" });
            var ex = Exporter.ExportFile(Graph(new[] { ph }, new JsonObject[0]), "t.gh", Ports);
            var o = Objects(ex.Data).Single();
            Assert.Equal("b7798b74-037e-4f0c-8ac7-dc1043d093e0", o.Map()["GUID"]);
            Assert.Equal("Rotate", ObjName(o));
            var back = (JsonObject)JsonNode.Parse(new Converter().Convert(ex.Data, "t.gh").Json);
            Assert.Equal("core.import.placeholder", (string)Nodes(back).Single()["type"]);
        }

        [Fact]
        public void DisabledAndHiddenNodesStaySo()
        {
            var n = Node(Id(1), "std.math.negate", 0, 0, "Neg", null, new JsonObject());
            n["enabled"] = false;
            n["preview"] = false;
            var (_, back) = RoundTrip(Graph(new[] { n }, new JsonObject[0]));
            var b = OfType(back, "std.math.negate");
            Assert.False((bool)b["enabled"]);
            Assert.False((bool)b["preview"]);
            Assert.Equal("Neg", (string)b["label"]);
        }

        // ------------------------------------------------------------ structure the reader of the format needs
        private static void AssertDocument(ArchiveChunk d, bool fixedDate)
        {
            var p = d.First("DefinitionProperties");
            Assert.NotNull(p);
            var date = (long)p.Map()["Date"];
            if (fixedDate) Assert.Equal(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks, date);
            var pr = p.First("Projection");
            Assert.NotNull(pr);
            Assert.Equal(2, ((int[])pr.Map()["Target"]).Length);
            Assert.IsType<double>(pr.Map()["Zoom"]);
            Assert.NotNull(p.First("Revisions"));
            Assert.NotNull(p.First("Views"));
            var a = d.First("Author");
            Assert.NotNull(a);
            foreach (var k in new[] { "Company", "Copyright", "EMail", "Name", "Website" }) Assert.True(a.Map().ContainsKey(k), k);
            foreach (var k in new[] { "DocumentHeader", "RcpLayout", "GHALibraries", "DefinitionObjects" }) Assert.NotNull(d.First(k));
        }

        private static IEnumerable<ArchiveChunk> Params(ArchiveChunk container) =>
            container.Chunks.Where(c => c.Name == "param_input" || c.Name == "param_output")
                .Concat(container.First("ParameterData")?.Chunks ?? new List<ArchiveChunk>());

        [Fact]
        public void DocumentsCarryEverySectionTheReaderNeeds()
        {
            var json = Graph(new[]
            {
                Node(Id(1), "core.param.number", 0, 0, "N", null, In(("num", "3.0"))),
                Node(Id(2), "custom.times.1", 300, 0, null, null, new JsonObject(), In(("num", "2.0"))),
            }, new[] { Wire(Id(1), 0, Id(2), 0) }, components: new JsonArray(Definition()));
            var ex = Exporter.ExportFile(json, "t.gh", Ports);
            var root = ArchiveReader.Read(ex.Data);
            AssertDocument(root.First("Definition"), false);
            var cluster = Objects(ex.Data).Single(o => ObjName(o) == "Cluster").First("Container");
            Assert.NotNull(cluster.First("Author"));
            AssertDocument(ArchiveReader.Read((byte[])cluster.Map()["ClusterDocument"]), true);
        }

        [Fact]
        public void ParametersCarryAccessAndVariableOnesMutable()
        {
            var m = Node(Id(2), "std.tree.combine", 300, 0, null, null, new JsonObject(), new JsonObject(), new JsonObject(), new JsonObject(), new JsonObject());
            m["inputCount"] = 5;   // more inputs than the catalog knows: the added ones copy the settings
            var json = Graph(new[] { Node(Id(1), "core.param.number", 0, 0, null, null, In(("num", "1.0"))), m,
                                     Node(Id(3), "std.list.getitem", 600, 0, null, null, new JsonObject(), In(("int", "0")), new JsonObject()) },
                             Enumerable.Range(0, 5).Select(k => Wire(Id(1), 0, Id(2), k)).Append(Wire(Id(2), 0, Id(3), 0)));
            var ex = Exporter.ExportFile(json, "t.gh", Ports);
            var merge = Objects(ex.Data).Single(o => ObjName(o) == "Merge").First("Container");
            var ins = merge.First("ParameterData").Chunks.Where(c => c.Name == "InputParam").ToList();
            Assert.Equal(5, ins.Count);
            foreach (var p in ins)
            {
                Assert.Equal(2, p.Map()["Access"]);
                Assert.Equal(false, p.Map()["Mutable"]);
            }
            Assert.Equal(2, merge.First("ParameterData").First("OutputParam").Map()["Access"]);
            var item = Objects(ex.Data).Single(o => ObjName(o) == "List Item").First("Container");
            // as in the files the catalog was built from: list input with Access, output with Mutable, index and wrap without
            var ps = Params(item).ToList();
            Assert.Equal(1, ps[0].Map()["Access"]);
            Assert.False(ps[1].Map().ContainsKey("Access"));
            Assert.Equal(false, ps.Single(p => p.Name == "OutputParam").Map()["Mutable"]);
            // every item appears once
            Assert.All(Objects(ex.Data), o => Assert.Equal(o.First("Container").Items.Count, o.First("Container").Items.Select(i => (i.Name, i.Index)).Distinct().Count()));
        }

        [Fact]
        public void DefaultsOfUnwiredInputsAreWrittenAsValues()
        {
            var json = Graph(new[]
            {
                Node(Id(1), "core.param.number", 0, 0, null, null, In(("num", "5.0"))),
                Node(Id(2), "std.geo.vectorxyz", 300, 0),
            }, new[] { Wire(Id(1), 0, Id(2), 2) });
            var ex = Exporter.ExportFile(json, "t.gh", Ports);
            var v = Objects(ex.Data).Single(o => ObjName(o) == "Vector XYZ").First("Container");
            var ins = v.Chunks.Where(c => c.Name == "param_input").ToList();
            double? Val(ArchiveChunk p) => p.First("PersistentData")?.First("Branch")?.First("Item")?.Map()["number"] as double?;
            Assert.Equal(0.0, Val(ins[0]));
            Assert.Equal(0.0, Val(ins[1]));
            Assert.Null(ins[2].First("PersistentData"));   // wired: no value
        }

        [Fact]
        public void VariableInputsKeepTheirCount()
        {
            var m = Node(Id(2), "std.tree.combine", 300, 0, null, null, new JsonObject(), new JsonObject(), new JsonObject(), new JsonObject());
            m["inputCount"] = 4;
            var json = Graph(new[] { Node(Id(1), "core.param.number", 0, 0, null, null, In(("num", "1.0"))), m },
                             Enumerable.Range(0, 4).Select(k => Wire(Id(1), 0, Id(2), k)));
            var (ex, back) = RoundTrip(json);
            var merge = Objects(ex.Data).Single(o => ObjName(o) == "Merge");
            Assert.Equal(4, (int)merge.First("Container").First("ParameterData").Map()["InputCount"]);
            Assert.Equal(4, (int)OfType(back, "std.tree.combine")["inputCount"]);
            Assert.Equal(4, Wires(back).Count);
        }

        [Fact]
        public void OperatorChainBecomesOneObjectWithMoreInputs()
        {
            var json = Graph(new[]
            {
                Node(Id(1), "core.param.number", 0, 0, null, null, In(("num", "1.0"))),
                Node(Id(2), "std.math.add", 200, 0, "+", null, new JsonObject(), new JsonObject()),
                Node(Id(3), "std.math.add", 400, 0, "Sum", null, new JsonObject(), In(("num", "3.0"))),
            }, new[] { Wire(Id(1), 0, Id(2), 0), Wire(Id(1), 0, Id(2), 1), Wire(Id(2), 0, Id(3), 0) });
            var (ex, back) = RoundTrip(json);
            var add = Objects(ex.Data).Single(o => ObjName(o) == "Addition");
            Assert.Equal(3, (int)add.First("Container").First("ParameterData").Map()["InputCount"]);
            // the import splits it again: same nodes, same wires
            Assert.Equal(2, Nodes(back).Count(n => (string)n["type"] == "std.math.add"));
            Assert.Equal(3, Wires(back).Count);
        }

        [Fact]
        public void ExpressionGetsItsText()
        {
            var json = Graph(new[]
            {
                Node(Id(1), "core.param.number", 0, 0, null, null, In(("num", "2.0"))),
                Node(Id(2), "std.math.formula", 300, 0, "x*2", null, In(("str", "x*2")), new JsonObject(), new JsonObject()),
            }, new[] { Wire(Id(1), 0, Id(2), 1) });
            var (ex, back) = RoundTrip(json);
            var e = Objects(ex.Data).Single(o => ObjName(o) == "Expression");
            Assert.Equal("x*2", e.First("Container").Map()["Expression"]);
            var f = OfType(back, "std.math.formula");
            Assert.Equal("x*2", (string)f["inputs"][0]["data"]["{0}"][0]["v"]);
            Assert.Equal(1, (int)Wires(back).Single()["input"]);
        }

        [Fact]
        public void RotationInRadiansBecomesOneRotateObject()
        {
            // as the import writes a rotation: degree conversion feeding the angle of Rotate
            var json = Graph(new[]
            {
                Node(Id(1), "core.param.number", 0, 0, null, null, In(("num", "1.5"))),
                Node(Id(2), "std.math.todegrees", 200, 80, "rad → °", null, new JsonObject()),
                Node(Id(3), "std.geo.rotate", 400, 0, null, null, In(("vec", "1.0;0.0;0.0")), new JsonObject(), In(("vec", "0.0;0.0;1.0"))),
            }, new[] { Wire(Id(1), 0, Id(2), 0), Wire(Id(2), 0, Id(3), 1) });
            var (ex, back) = RoundTrip(json);
            Assert.Equal("Rotate", ObjName(Objects(ex.Data).Single(o => ObjName(o) != "Number")));
            Assert.Equal(0, ex.Placeholders);
            Assert.Equal(new[] { "core.param.number", "std.geo.rotate", "std.math.todegrees" }, Nodes(back).Select(n => (string)n["type"]).OrderBy(x => x));
            Assert.Equal(2, Wires(back).Count);
        }

        [Fact]
        public void TextContainsBecomesAnExpression()
        {
            var json = Graph(new[]
            {
                Node(Id(1), "core.param.text", 0, 0, null, null, In(("str", "a*b"))),
                Node(Id(2), "std.text.info", 300, 0, null, null, new JsonObject(), In(("str", "*"))),
                Node(Id(3), "core.param.boolean", 600, 0, null, null, new JsonObject()),
            }, new[] { Wire(Id(1), 0, Id(2), 0), Wire(Id(2), 1, Id(3), 0) });
            var (ex, back) = RoundTrip(json);
            var e = Objects(ex.Data).Single(o => ObjName(o) == "Expression");
            Assert.Equal("Contains(x, \"*\")", e.First("Container").Map()["Expression"]);
            var n = OfType(back, "std.text.info");
            Assert.Equal("*", (string)n["inputs"][1]["data"]["{0}"][0]["v"]);
            Assert.Contains(Wires(back), w => (string)w["from"] == (string)n["id"] && (int)w["output"] == 1);
        }

        // ------------------------------------------------------------ output flags
        [Fact]
        public void ModifierNodeBehindAnOutputBecomesAnOutputFlag()
        {
            // as older imports wrote a flattened output: modifier node 230 to the right of its source, labelled "Flatten"
            var json = Graph(new[]
            {
                Node(Id(1), "core.param.number", -300, 0, null, null, In(("num", "1.0"))),
                Node(Id(2), "std.math.negate", 0, 0, null, null, new JsonObject()),
                Node(Id(3), "std.tree.collapse", 230, 0, "Flatten", null, new JsonObject(), new JsonObject()),
                Node(Id(4), "std.list.count", 500, 0, null, null, new JsonObject()),
            }, new[] { Wire(Id(1), 0, Id(2), 0), Wire(Id(2), 0, Id(3), 0), Wire(Id(3), 0, Id(4), 0) });
            var (ex, back) = RoundTrip(json);
            var objs = Objects(ex.Data);
            Assert.DoesNotContain(objs, o => ObjName(o) == "Flatten Tree");
            var neg = objs.Single(o => ObjName(o) == "Negative");
            Assert.Equal(1, (int)neg.First("Container").First("param_output").Map()["Mapping"]);
            // the import turns the flag into the output modifier of the node
            Assert.Equal(new[] { "core.param.number", "std.list.count", "std.math.negate" }, Nodes(back).Select(n => (string)n["type"]).OrderBy(x => x));
            Assert.Equal("Collapse", (string)OfType(back, "std.math.negate")["outputs"][0]["modifier"]);
            Assert.Equal(2, Wires(back).Count);
        }

        [Fact]
        public void OutputModifiersAreWrittenAsOutputFlags()
        {
            var neg = Node(Id(2), "std.math.negate", 0, 0, null, null, new JsonObject());
            neg["outputs"] = new JsonArray(new JsonObject { ["name"] = "Result", ["modifier"] = "Separate, Reverse" });
            var json = Graph(new[] { neg, Node(Id(3), "std.list.count", 300, 0, null, null, new JsonObject()) }, new[] { Wire(Id(2), 0, Id(3), 0) });
            var (ex, back) = RoundTrip(json);
            var p = Objects(ex.Data).Single(o => ObjName(o) == "Negative").First("Container").First("param_output").Map();
            Assert.Equal(2, p["Mapping"]);
            Assert.Equal(true, p["ReverseData"]);
            Assert.Equal("Separate, Reverse", (string)OfType(back, "std.math.negate")["outputs"][0]["modifier"]);
        }

        [Fact]
        public void CollapseNodeOfTheUserStaysAnObject()
        {
            var json = Graph(new[]
            {
                Node(Id(2), "std.math.negate", 0, 0, null, null, new JsonObject()),
                Node(Id(3), "std.tree.collapse", 400, 80, "Flatten", null, new JsonObject(), new JsonObject()),
            }, new[] { Wire(Id(2), 0, Id(3), 0) });
            var (ex, _) = RoundTrip(json);
            Assert.Contains(Objects(ex.Data), o => ObjName(o) == "Flatten Tree");
        }

        // ------------------------------------------------------------ clusters and placeholders
        private static JsonObject Definition()
        {
            var inner = Graph(new[]
            {
                Node("a", "core.component.input", 0, 0, "A", null, new JsonObject()),
                Node("b", "core.component.input", 0, 100, "B", null, new JsonObject()),
                Node("m", "std.math.multiply", 300, 50, null, null, new JsonObject(), new JsonObject()),
                Node("r", "core.component.output", 600, 50, "R", null, new JsonObject()),
            }, new[] { Wire("a", 0, "m", 0), Wire("b", 0, "m", 1), Wire("m", 0, "r", 0) });
            return new JsonObject
            {
                ["format"] = "parametrus-component", ["id"] = "custom.times.1", ["name"] = "Times", ["category"] = "Test", ["subcategory"] = "",
                ["description"] = "", ["keywords"] = "", ["symbol"] = "", ["revision"] = 1, ["kind"] = "component", ["graph"] = JsonNode.Parse(inner),
            };
        }

        [Fact]
        public void CustomComponentsBecomeClustersAndComeBack()
        {
            var json = Graph(new[]
            {
                Node(Id(1), "core.param.number", 0, 0, "N", null, In(("num", "3.0"))),
                Node(Id(2), "custom.times.1", 300, 0, null, null, new JsonObject(), In(("num", "2.0"))),
                Node(Id(3), "custom.times.1", 300, 200, "Second", null, new JsonObject(), new JsonObject()),
            }, new[] { Wire(Id(1), 0, Id(2), 0), Wire(Id(2), 0, Id(3), 0), Wire(Id(1), 0, Id(3), 1) },
               components: new JsonArray(Definition()));
            var (ex, back) = RoundTrip(json);
            Assert.Equal(2, ex.Clusters);
            var clusters = Objects(ex.Data).Where(o => ObjName(o) == "Cluster").ToList();
            Assert.Equal(2, clusters.Count);
            // every instance carries the same document
            var docs = clusters.Select(c => Convert.ToBase64String((byte[])c.First("Container").Map()["ClusterDocument"])).Distinct().ToList();
            Assert.Single(docs);
            var defs = ((JsonArray)back["components"]).OfType<JsonObject>().ToList();
            Assert.Single(defs);
            Assert.Equal("Times", (string)defs[0]["name"]);
            var inner = (JsonObject)defs[0]["graph"];
            Assert.Equal(new[] { "A", "B" }, Nodes(inner).Where(n => (string)n["type"] == "core.component.input").OrderBy(n => (double)n["y"]).Select(n => (string)n["label"]));
            Assert.Contains(Nodes(inner), n => (string)n["type"] == "std.math.multiply");
            Assert.Equal(3, Wires(inner).Count);
            var inst = Nodes(back).Where(n => ((string)n["type"]).StartsWith("custom.")).ToList();
            Assert.Equal(2, inst.Count);
            Assert.Equal(3, Wires(back).Count);
            // port order and stored value of the instance
            var first = inst.Single(n => (string)n["label"] != "Second");
            Assert.Equal("2.0", (string)first["inputs"][1]["data"]["{0}"][0]["v"]);
            Assert.Contains(Wires(back), w => (string)w["to"] == (string)first["id"] && (int)w["input"] == 0);
        }

        [Fact]
        public void NodeWithoutCounterpartIsRestoredAfterTheRoundTrip()
        {
            var state = new JsonObject { ["text"] = "hello" };
            var json = Graph(new[]
            {
                Node(Id(1), "core.param.number", 0, 0, null, null, In(("num", "3.0"))),
                Node(Id(2), "test.unknown.node", 300, 0, "Mystery", state, new JsonObject(), In(("str", "x"))),
                Node(Id(3), "std.list.count", 600, 0, null, null, new JsonObject()),
            }, new[] { Wire(Id(1), 0, Id(2), 0), Wire(Id(2), 1, Id(3), 0) });
            var (ex, back) = RoundTrip(json);
            Assert.Equal(1, ex.Placeholders);
            var cl = Objects(ex.Data).Single(o => ObjName(o) == "Cluster");
            Assert.Equal("Mystery", cl.First("Container").Map()["NickName"]);
            var n = OfType(back, "test.unknown.node");
            Assert.Equal("Mystery", (string)n["label"]);
            Assert.Equal("hello", (string)n["state"]["text"]);
            Assert.Equal("x", (string)n["inputs"][1]["data"]["{0}"][0]["v"]);
            Assert.Contains(Wires(back), w => (string)w["from"] == (string)n["id"] && (int)w["output"] == 1);
            Assert.Contains(Wires(back), w => (string)w["to"] == (string)n["id"] && (int)w["input"] == 0);
        }

        [Fact]
        public void ImportPlaceholderOfAKnownTypeIsWrittenAsThatObject()
        {
            var state = new JsonObject { ["original"] = "Custom Preview", ["inputs"] = "Geometry|Material", ["outputs"] = "" };
            var (ex, back) = RoundTrip(Graph(new[] { Node(Id(1), "core.import.placeholder", 0, 0, "Preview", state, new JsonObject(), new JsonObject()) }, new JsonObject[0]));
            var o = Objects(ex.Data).Single();
            Assert.Equal("Custom Preview", ObjName(o));
            Assert.Equal("Custom Preview", (string)OfType(back, "core.import.placeholder")["state"]["original"]);
        }

        // ------------------------------------------------------------ groups, plugins, remote
        [Fact]
        public void GroupsKeepNameColourAndMembers()
        {
            var groups = new JsonArray(new JsonObject { ["id"] = Id(9), ["name"] = "Frame", ["color"] = "#2940C5", ["members"] = new JsonArray(Id(1), Id(2)) });
            var json = Graph(new[]
            {
                Node(Id(1), "std.math.negate", 0, 0, null, null, new JsonObject()),
                Node(Id(2), "std.math.abs", 300, 0, null, null, new JsonObject()),
            }, new[] { Wire(Id(1), 0, Id(2), 0) }, groups);
            var (_, back) = RoundTrip(json);
            var g = ((JsonArray)back["groups"]).OfType<JsonObject>().Single();
            Assert.Equal("Frame", (string)g["name"]);
            Assert.Equal("#2940C5", (string)g["color"]);
            Assert.Equal(2, ((JsonArray)g["members"]).Count);
        }

        [Fact]
        public void PluginObjectsNameTheirLibrary()
        {
            var json = Graph(new[] { Node(Id(1), "tekla.model.beamfromline", 0, 0, null, null, new JsonObject(), new JsonObject(), new JsonObject(), new JsonObject()) }, new JsonObject[0]);
            var ex = Exporter.ExportFile(json, "t.gh", Ports);
            var root = ArchiveReader.Read(ex.Data);
            var obj = Objects(ex.Data).Single();
            Assert.Equal("Beam", ObjName(obj));
            Assert.Equal(Exporter.TeklaBeamSteel, obj.Map()["GUID"].ToString());
            var lib = (string)obj.Map()["Lib"];
            Assert.NotNull(lib);
            var libs = root.First("Definition").First("GHALibraries");
            Assert.Contains(libs.Chunks, l => (string)l.Map()["Id"] == lib);
        }

        [Fact]
        public void RemoteReceiverListensToTheSenderWithItsKey()
        {
            var json = Graph(new[]
            {
                Node(Id(1), "core.remote.sender", 0, 0, "Width", new JsonObject { ["key"] = "Width", ["auto"] = "0" }, new JsonObject()),
                Node(Id(2), "core.remote.receiver", 300, 0, "Width", new JsonObject { ["key"] = "Width", ["auto"] = "0" }),
                Node(Id(3), "core.remote.receiver", 300, 100, "Other", new JsonObject { ["key"] = "Other", ["auto"] = "0" }),
            }, new JsonObject[0]);
            var ex = Exporter.ExportFile(json, "t.gh", Ports);
            var objs = Objects(ex.Data);
            var sender = objs.Single(o => ObjName(o) == "Remote Sender").First("Container").Map()["InstanceGuid"];
            var recv = objs.Where(o => ObjName(o) == "Remote Receiver").Select(o => o.First("Container").Map()).ToList();
            Assert.Equal(sender, recv.Single(r => (string)r["NickName"] == "Width")["Source[0]"]);
            Assert.Equal(0, recv.Single(r => (string)r["NickName"] == "Other")["SourceCount"]);
        }

        // ------------------------------------------------------------ editor graphs
        [Fact]
        public void GraphSavedByTheEditorExportsAndLoadsAgain()
        {
            var g = new NodeGraph();
            var a = NodeRegistry.Create("core.input.slider");
            var b = NodeRegistry.Create("std.math.multiply");
            var c = NodeRegistry.Create("std.list.getitem");
            var d = NodeRegistry.Create("std.math.round");
            b.X = 300; c.X = 600; d.X = 900;
            g.Add(a); g.Add(b); g.Add(c); g.Add(d);
            g.Connect(a.Outputs[0], b.Inputs[0]);
            g.Connect(b.Outputs[0], c.Inputs[0]);
            g.Connect(c.Outputs[0], d.Inputs[0]);
            var (ex, back) = RoundTrip(GraphSerializer.Serialize(g));
            Assert.Equal(0, ex.DroppedWires);
            Assert.Equal(0, ex.Placeholders);
            Assert.Equal(new[] { "Number Slider", "Multiplication", "List Item", "Round" }, Objects(ex.Data).Select(ObjName));
            var res = GraphSerializer.Deserialize(back.ToJsonString());
            Assert.Empty(res.Warnings);
            // the import writes all three results of the rounding object (nearest, down, up) as nodes
            Assert.Equal(6, res.Graph.Nodes.Count);
            Assert.Equal(5, res.Graph.Wires.Count());
        }

        // ------------------------------------------------------------ real file (not in the repository)
        private static string Sample => Environment.GetEnvironmentVariable("PARAMETRUS_GH_SAMPLE") ?? "/mnt/project-files/doppeltief/Vorlage-Kanalschienen.gh";

        // custom component ids end with a hash of their content (positions included): compared without it
        private static Dictionary<string, int> Types(JsonObject g) =>
            Nodes(g).GroupBy(n => ((string)n["type"]).StartsWith("custom.") ? ((string)n["type"]).Substring(0, ((string)n["type"]).LastIndexOf('.')) : (string)n["type"]).ToDictionary(x => x.Key, x => x.Count());

        [Fact]
        public void RealFileImportExportImportKeepsTheGraph()
        {
            if (!File.Exists(Sample)) return;   // the sample file is private and only on the project share
            var a = new Converter().Convert(File.ReadAllBytes(Sample), Path.GetFileName(Sample));
            var ga = (JsonObject)JsonNode.Parse(a.Json);
            var (ex, gc) = RoundTrip(a.Json);
            Assert.Equal(0, ex.DroppedWires);
            Assert.Equal(Types(ga), Types(gc));
            Assert.Equal(Wires(ga).Count, Wires(gc).Count);
            Assert.Equal(((JsonArray)ga["groups"]).Count, ((JsonArray)gc["groups"]).Count);
            var da = ((JsonArray)ga["components"]).OfType<JsonObject>().ToList();
            var dc = ((JsonArray)gc["components"]).OfType<JsonObject>().ToList();
            Assert.Equal(da.Count, dc.Count);
            foreach (var d in da)
            {
                var name = (string)d["name"];
                var other = dc.Where(x => (string)x["name"] == name).ToList();
                Assert.Contains(other, x => Wires((JsonObject)x["graph"]).Count == Wires((JsonObject)d["graph"]).Count
                                            && Types((JsonObject)x["graph"]).OrderBy(k => k.Key).SequenceEqual(Types((JsonObject)d["graph"]).OrderBy(k => k.Key)));
            }
            // every setting the original always writes for a parameter of a type is written by the export too
            Dictionary<string, HashSet<string>> Always(byte[] file)
            {
                var r = new Dictionary<string, HashSet<string>>();
                foreach (var o in Objects(file))
                    foreach (var p in Params(o.First("Container")))
                    {
                        var key = (string)o.Map()["GUID"] + "/" + p.Name + "/" + p.Map()["Name"];
                        var names = new HashSet<string>(p.Items.Where(i => i.Index < 0).Select(i => i.Name));
                        if (r.TryGetValue(key, out var h)) h.IntersectWith(names); else r[key] = names;
                    }
                return r;
            }
            var orig = Always(File.ReadAllBytes(Sample));
            var mine = Always(ex.Data);
            var optional = new HashSet<string> { "Hidden", "WireDisplay", "Mapping", "ReverseData", "SimplifyData", "InvertBooleans", "Locked" };
            foreach (var kv in mine.Where(kv => orig.ContainsKey(kv.Key) && !kv.Key.StartsWith(GhCatalog.ClusterGuid)))
                Assert.Empty(orig[kv.Key].Except(kv.Value).Except(optional).Select(x => kv.Key + ": " + x));
            // every plugin library of the original is used again
            var libsA = ArchiveReader.Read(File.ReadAllBytes(Sample)).First("Definition").First("GHALibraries").Chunks.Select(l => l.Map()["Id"] as string).ToList();
            var libsB = ArchiveReader.Read(ex.Data).First("Definition").First("GHALibraries").Chunks.Select(l => l.Map()["Id"] as string).ToList();
            foreach (var l in libsA.Where(l => l != "00000000-0000-0000-0000-000000000000" && l != "122ff9aa-1819-4d0d-8e8d-8ab721f4d588"))
                Assert.Contains(l, libsB);
        }
    }
}
