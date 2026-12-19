// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Parametrus.Cli;
using Xunit;

namespace Parametrus.Cli.Tests
{
    public class CliTests
    {
        private static string Root
        {
            get
            {
                for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                    if (File.Exists(Path.Combine(d.FullName, "Parametrus.sln"))) return d.FullName;
                throw new InvalidOperationException("Repository root not found.");
            }
        }

        private static ValidationResult Check(string json, ValidationOptions o = null) => GraphValidator.Validate(json, o);

        private static string Graph(string nodes, string wires = "") =>
            "{\"format\": \"parametrus-graph\", \"version\": 1, \"nodes\": [" + nodes + "], \"wires\": [" + wires + "]}";

        private static string Id(int n) => $"00000000-0000-0000-0000-{n:x12}";

        private static string NodeJson(int n, string type, string extra = "") =>
            $"{{\"id\": \"{Id(n)}\", \"type\": \"{type}\", \"x\": {n * 300}, \"y\": 0{(extra.Length > 0 ? ", " + extra : "")}}}";

        private static string Wire(int from, int o, int to, int i) =>
            $"{{\"from\": \"{Id(from)}\", \"output\": {o}, \"to\": \"{Id(to)}\", \"input\": {i}}}";

        private static void HasError(ValidationResult r, string text) =>
            Assert.True(r.Issues.Any(i => i.Level == IssueLevel.Error && i.Message.Contains(text)), "expected error '" + text + "', got:\n" + string.Join("\n", r.Issues));

        private static void HasWarning(ValidationResult r, string text) =>
            Assert.True(r.Issues.Any(i => i.Level == IssueLevel.Warning && i.Message.Contains(text)), "expected warning '" + text + "', got:\n" + string.Join("\n", r.Issues));

        [Fact]
        public void CatalogFileIsUpToDate()
        {
            var file = Path.Combine(Root, "docs", "node-catalog.json");
            var expected = NodeCatalog.BuildJson();
            Assert.Empty(NodeLibraries.Problems);
            var actual = File.Exists(file) ? File.ReadAllText(file).Replace("\r\n", "\n") : "";
            Assert.True(expected == actual,
                "docs/node-catalog.json is out of date. Run: dotnet run --project src/Parametrus.Cli -- catalog -o docs/node-catalog.json");
        }

        [Fact]
        public void CatalogHasEveryHostAndPortDetails()
        {
            var cat = NodeCatalog.Build();
            var nodes = ((JsonArray)cat["nodes"]).OfType<JsonObject>().ToList();
            foreach (var h in NodeLibraries.Hosts) Assert.Contains(nodes, n => (string)n["host"] == h);
            Assert.DoesNotContain(nodes, n => n["error"] != null);
            var beam = nodes.Single(n => (string)n["id"] == "tekla.model.beam");
            Assert.Contains("freecad.bim.beam", ((JsonArray)beam["sameNodeInOtherHosts"]).Select(x => (string)x));
            var start = (JsonObject)((JsonArray)beam["inputs"])[0];
            Assert.Equal("Start", (string)start["name"]);
            Assert.Equal("pt", (string)start["tag"]);
            Assert.True((bool)start["required"]);
            var slider = nodes.Single(n => (string)n["id"] == "core.input.slider");
            Assert.Equal("10", (string)slider["state"]["value"]);
        }

        [Fact]
        public void AllExamplesAreValid()
        {
            var files = Directory.GetFiles(Path.Combine(Root, "examples"), "*.prmtrs", SearchOption.AllDirectories);
            Assert.Contains(files, f => f.Contains("agents"));
            foreach (var f in files)
            {
                var r = Check(File.ReadAllText(f));
                // the examples for agents must also solve without any message
                if (f.Contains("agents")) GraphValidator.SolveWithoutHost(r);
                var bad = r.Issues.Where(i => i.Level != IssueLevel.Info).ToList();
                Assert.True(bad.Count == 0, Path.GetFileName(f) + ":\n" + string.Join("\n", bad));
            }
        }

        [Fact]
        public void AgentExamplesGiveTheDocumentedResults()
        {
            string Out(string file, string label, int output = 0)
            {
                var r = Check(File.ReadAllText(Path.Combine(Root, "examples", "agents", file)));
                GraphValidator.SolveWithoutHost(r);
                var n = r.Graph.Nodes.Single(x => x.Label == label);
                return string.Join(", ", n.Outputs[output].Data.AllData().Select(Parametrus.Core.Data.DisplayFormatter.Format));
            }
            Assert.Equal("300", Out("01-formula.prmtrs", "Result"));
            Assert.Equal(12, Out("02-point-grid.prmtrs", "All points (collapsed)").Split("), (").Length);
            Assert.Equal("(0, 0, 4500), (6000, 0, 4500), (12000, 0, 4500)", Out("03-columns-and-beams.prmtrs", "Column heads"));
            Assert.Equal("15000", Out("04-script-nodes.prmtrs", "Sum of X"));
            Assert.Equal("190, 240, 300", Out("05-custom-node.prmtrs", "Depths"));
        }

        [Fact]
        public void StructuralMistakesAreErrors()
        {
            HasError(Check("{ \"format\": \"parametrus-graph\", "), "Invalid JSON");
            HasError(Check("{\"format\": \"other\", \"nodes\": []}"), "'format' must be");
            HasError(Check(Graph("{\"id\": \"1\", \"type\": \"std.math.add\", \"x\": 0, \"y\": 0}")), "GUID");
            HasError(Check(Graph(NodeJson(1, "std.math.add") + "," + NodeJson(1, "std.math.add"))), "Duplicate node id");
            HasError(Check(Graph("{\"id\": \"" + Id(1) + "\", \"type\": \"std.math.add\"}")), "'x' and 'y'");
            HasError(Check(Graph(NodeJson(1, "core.input.slider", "\"state\": {\"value\": 4}"))), "State values must be text");
            HasError(Check(Graph(NodeJson(1, "std.math.ad"))), "Did you mean: std.logic.and, std.math.add");
            HasError(Check(Graph(NodeJson(1, "std.math.add", "\"inputs\": [{\"name\": \"A\", \"data\": {\"{0}\": [{\"t\": \"number\", \"v\": \"2\"}]}}]"))), "Unknown value tag 'number'");
            HasError(Check(Graph(NodeJson(1, "std.math.add", "\"inputs\": [{\"name\": \"A\", \"data\": {\"{0}\": [{\"t\": \"num\", \"v\": \"2,5\"}]}}]"))), "'2,5' is not a valid 'num'");
            HasError(Check(Graph(NodeJson(1, "std.geo.pointxyz", "\"inputs\": [{\"name\": \"X\", \"data\": {\"0\": [{\"t\": \"pt\", \"v\": \"1;2\"}]}}]"))), "not a valid 'pt'");
            HasError(Check(Graph(NodeJson(1, "std.math.add") + "," + NodeJson(2, "std.math.add"),
                "{\"from\": \"" + Id(1) + "\", \"output\": \"Result\", \"to\": \"" + Id(2) + "\", \"input\": \"A\"}")), "port indices");
            HasError(Check(Graph(NodeJson(1, "std.math.add"), Wire(1, 0, 9, 0))), "no node with this id");
        }

        [Fact]
        public void PortAndWireMistakesAreFound()
        {
            var add = NodeJson(1, "std.math.add");
            HasError(Check(Graph(add + "," + NodeJson(2, "std.math.add"), Wire(1, 1, 2, 0))), "Output 1 does not exist on 'Add'");
            HasError(Check(Graph(add + "," + NodeJson(2, "std.math.add"), Wire(1, 0, 2, 2))), "Input 2 does not exist on 'Add'");
            HasError(Check(Graph(add + "," + NodeJson(2, "std.math.add"), Wire(1, 0, 2, 0) + "," + Wire(2, 0, 1, 0))), "cycle");
            HasError(Check(Graph(add, Wire(1, 0, 1, 0))), "to itself");
            HasWarning(Check(Graph(NodeJson(1, "std.math.multiply", "\"inputs\": [{\"name\": \"A\"}, {\"name\": \"Factor\"}]"))), "Input 'Factor' does not exist; its value goes to input 1 'B'");
            HasError(Check(Graph(NodeJson(1, "std.math.multiply", "\"inputs\": [{\"name\": \"B\"}, {\"name\": \"C\"}, {\"name\": \"D\"}]"))), "does not exist (dropped)");
            HasWarning(Check(Graph(NodeJson(1, "core.input.slider", "\"state\": {\"value\": \"4\", \"step\": \"1\"}"))), "State key 'step' is not used");
            HasWarning(Check(Graph(NodeJson(1, "tekla.model.beam"))), "Required input 'Start' has no wire");
            HasWarning(Check(Graph(NodeJson(1, "std.tree.flatten"))), "old id: use 'std.tree.collapse'");
            HasWarning(Check(Graph(NodeJson(1, "std.math.add", "\"inputs\": [{\"name\": \"A\", \"data\": {\"{0}\": [5]}}]"))), "Bare value 5");
            HasWarning(Check(Graph(NodeJson(1, "std.math.add", "\"inputs\": [{\"name\": \"A\", \"modifier\": \"Flat\"}]"))), "Unknown modifier");
            HasWarning(Check(Graph(NodeJson(1, "core.input.toggle") + "," + NodeJson(2, "std.geo.line"), Wire(1, 0, 2, 0))), "the types do not fit");
            HasWarning(Check(Graph(NodeJson(1, "freecad.aet.bolts")), new ValidationOptions { Host = "blender" }), "without a blender counterpart");
        }

        [Fact]
        public void ScriptCodeIsCompiled()
        {
            var state = "\"state\": {\"code\": \"result = a * \", \"inputs\": \"[{\\\"name\\\":\\\"a\\\",\\\"type\\\":\\\"double\\\",\\\"access\\\":\\\"Item\\\"}]\", \"outputs\": \"[{\\\"name\\\":\\\"result\\\",\\\"type\\\":\\\"object\\\",\\\"access\\\":\\\"Item\\\"}]\"}";
            HasError(Check(Graph(NodeJson(1, "script.csharp", state))), "C# line 1");
            Assert.True(Check(Graph(NodeJson(1, "script.csharp", state.Replace("a * \\\"", "a * 2;\\\"").Replace("a * \"", "a * 2;\"")))).Ok);
        }

        [Fact]
        public void SolveReportsNodeErrorsButNotHostNodes()
        {
            var r = Check(Graph(NodeJson(1, "std.math.formula", "\"inputs\": [{\"name\": \"Expression\", \"data\": {\"{0}\": [{\"t\": \"str\", \"v\": \"x +* 2\"}]}}]")
                + "," + NodeJson(2, "tekla.model.beam")));
            GraphValidator.SolveWithoutHost(r);
            Assert.Contains(r.Issues, i => i.Level == IssueLevel.Error && i.Where.StartsWith("solve 'Formula'"));
            Assert.DoesNotContain(r.Issues, i => i.Where.StartsWith("solve 'Beam'"));
        }

        [Fact]
        public void CommandLineExitCodes()
        {
            var ok = Path.Combine(Root, "examples", "agents", "01-formula.prmtrs");
            var bad = Path.Combine(Path.GetTempPath(), "parametrus-cli-bad-" + Guid.NewGuid().ToString("N") + ".prmtrs");
            File.WriteAllText(bad, Graph(NodeJson(1, "std.nothing")));
            try
            {
                Assert.Equal(0, Program.Main(new[] { "validate", ok, "--solve" }));
                Assert.Equal(1, Program.Main(new[] { "validate", bad, "--json" }));
                Assert.Equal(0, Program.Main(new[] { "describe", "std.math.add" }));
                Assert.Equal(1, Program.Main(new[] { "describe", "std.nothing" }));
                Assert.Equal(2, Program.Main(new[] { "frobnicate" }));
            }
            finally { File.Delete(bad); }
        }
    }
}
