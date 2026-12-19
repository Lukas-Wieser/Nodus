// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Parametrus.Core.Graph;
using Parametrus.Core.Nodes;
using Parametrus.Core.Serialization;
using Xunit;

namespace Parametrus.Core.Tests
{
    /// <summary>Nodes of a host program (or plugin) that is not loaded must never vanish when a file is loaded and saved.</summary>
    public class MissingNodeTests
    {
        public MissingNodeTests() => Fixture.Init();

        private const string Json = @"{
  ""format"": ""parametrus-graph"", ""version"": 1,
  ""nodes"": [
    { ""id"": ""11111111-1111-1111-1111-111111111111"", ""type"": ""std.math.add"", ""x"": 0, ""y"": 0,
      ""inputs"": [ { ""name"": ""A"", ""data"": { ""{0}"": [ 1.0 ] } }, { ""name"": ""B"", ""data"": { ""{0}"": [ 2.0 ] } } ] },
    { ""id"": ""22222222-2222-2222-2222-222222222222"", ""type"": ""someplugin.bolts"", ""x"": 300, ""y"": 40, ""lacing"": ""Truncate"",
      ""inputs"": [ { ""name"": ""Part"", ""data"": { ""{0}"": [ ""x"" ] } }, { ""name"": ""Size"", ""modifier"": ""Collapse"", ""data"": { ""{0}"": [ ""M16"" ] } } ],
      ""state"": { ""objects"": ""abc"" } },
    { ""id"": ""33333333-3333-3333-3333-333333333333"", ""type"": ""std.math.add"", ""x"": 600, ""y"": 0, ""inputs"": [ { ""name"": ""A"" }, { ""name"": ""B"" } ] }
  ],
  ""wires"": [
    { ""from"": ""11111111-1111-1111-1111-111111111111"", ""output"": 0, ""to"": ""22222222-2222-2222-2222-222222222222"", ""input"": 1 },
    { ""from"": ""22222222-2222-2222-2222-222222222222"", ""output"": 2, ""to"": ""33333333-3333-3333-3333-333333333333"", ""input"": 0 }
  ]
}";

        [Fact]
        public void UnknownNodeIsKeptWithItsWiresAndSavedUnchanged()
        {
            var res = GraphSerializer.Deserialize(Json);
            Assert.Equal(3, res.Graph.Nodes.Count);
            var ph = Assert.IsType<MissingNode>(res.Graph.Nodes.Single(n => n.Info.Id == "someplugin.bolts"));
            Assert.Contains(res.Warnings, w => w.Contains("someplugin.bolts") && w.Contains("placeholder"));
            Assert.Equal(new[] { "Part", "Size" }, ph.Inputs.Select(i => i.Name));
            Assert.Equal(3, ph.Outputs.Count);          // output 2 is used by a wire
            Assert.Equal(2, res.Graph.Wires.Count());

            res.Graph.Solve();
            Assert.Equal(NodeState.Error, ph.State);
            Assert.Contains("not available", ph.Messages.First().Text);

            ph.X = 350;
            var saved = JsonNode.Parse(GraphSerializer.Serialize(res.Graph))!;
            var node = saved["nodes"]!.AsArray().Single(n => (string)n!["type"]! == "someplugin.bolts")!;
            Assert.Equal(350.0, (double)node["x"]!);
            Assert.Equal("Truncate", (string)node["lacing"]!);
            Assert.Equal("abc", (string)node["state"]!["objects"]!);
            Assert.Equal("Collapse", (string)node["inputs"]![1]!["modifier"]!);
            Assert.Equal("M16", (string)node["inputs"]![1]!["data"]!["{0}"]![0]!);
            Assert.Equal(2, saved["wires"]!.AsArray().Count);

            // and again: still the same node
            var again = GraphSerializer.Deserialize(saved.ToJsonString());
            Assert.Single(again.Graph.Nodes.OfType<MissingNode>());
            Assert.Equal(2, again.Graph.Wires.Count());
        }

        [Fact]
        public void HostNodesOfTheStairTowerSurviveAHostWithoutThem()
        {
            // only Core + Standard are loaded here: every freecad.* node (bolts included) becomes a placeholder, none is lost
            var root = Path.GetFullPath(Path.Combine(System.AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            var file = Path.Combine(root, "examples", "stair-tower-frame-exc2.prmtrs");
            var json = JsonNode.Parse(File.ReadAllText(file))!;
            foreach (var comp in json["components"]!.AsArray())
            {
                var inner = comp!["graph"]!;
                var before = inner["nodes"]!.AsArray().Count;
                var loaded = GraphSerializer.Deserialize(inner.ToJsonString());
                Assert.Equal(before, loaded.Graph.Nodes.Count);
                Assert.Equal(inner["wires"]!.AsArray().Count, loaded.Graph.Wires.Count());
                var back = JsonNode.Parse(GraphSerializer.Serialize(loaded.Graph))!;
                Assert.Equal(inner["nodes"]!.AsArray().Select(n => (string)n!["type"]!).OrderBy(t => t),
                             back["nodes"]!.AsArray().Select(n => (string)n!["type"]!).OrderBy(t => t));
            }
        }
    }
}
