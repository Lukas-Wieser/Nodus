// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Linq;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Parametrus.Core.Geometry;
using Parametrus.Core.Graph;
using Parametrus.Core.Nodes;
using Parametrus.Core.Serialization;
using Parametrus.Editor.Avalonia;
using Parametrus.Nodes.Standard;
using Xunit;

namespace Parametrus.Editor.Avalonia.Tests
{
    /// <summary>3D preview colours: node colour wins over category, custom nodes hand down their content's colours unless set.</summary>
    public class PreviewColorTests
    {
        [AvaloniaFact]
        public void Custom_node_uses_inner_colours_until_its_own_colour_is_set()
        {
            var g = new NodeGraph();
            var a = g.Add(new LineNode(), 0, 0);
            var b = g.Add(new LineNode(), 0, 200);
            b.PreviewColor = "#112233";
            g.Solve();
            Assert.Equal(PreviewColors.Category("Geometry"), PreviewColors.GeometryOf(a).Single().Color);
            Assert.Equal(Color.Parse("#112233"), PreviewColors.GeometryOf(b).Single().Color);

            var sel = new Node[] { a, b };
            var def = ComponentLibrary.FromSelection(g, sel, "Two Lines Preview", out var srcs, out var dsts);
            ComponentLibrary.Register(def);
            var inst = ComponentLibrary.ReplaceSelection(g, sel, def, srcs, dsts);
            g.Solve();

            // automatic: colours of the nodes inside
            var auto = PreviewColors.GeometryOf(inst).ToList();
            Assert.Equal(2, auto.Count);
            Assert.All(auto, x => Assert.IsType<Line3>(x.Geometry));
            Assert.Contains(auto, x => x.Color == PreviewColors.Category("Geometry"));
            Assert.Contains(auto, x => x.Color == Color.Parse("#112233"));

            // colour on the custom node overrides everything inside
            inst.PreviewColor = "#FF0000";
            Assert.All(PreviewColors.GeometryOf(inst), x => Assert.Equal(Color.Parse("#FF0000"), x.Color));

            // the colour is saved with the graph
            var back = GraphSerializer.Deserialize(GraphSerializer.Serialize(g)).Graph.Nodes.Single(n => n is ComponentNode);
            Assert.Equal("#FF0000", back.PreviewColor);
        }

        [AvaloniaFact]
        public void Category_colour_comes_from_the_settings()
        {
            var old = PreviewColors.Snapshot();
            try
            {
                Assert.Equal(PreviewColors.Category("Tekla Model"), PreviewColors.Category("Blender"));
                PreviewColors.Preview(new System.Collections.Generic.Dictionary<string, string> { ["Geometry"] = "#ABCDEF", ["Selection"] = "#010203" });
                Assert.Equal(Color.Parse("#ABCDEF"), PreviewColors.Category("Geometry"));
                Assert.Equal(Color.Parse("#010203"), PreviewColors.Selection);
                Assert.Equal(Color.Parse(PreviewColors.DefaultHex("Math")), PreviewColors.Category("Math"));
            }
            finally { PreviewColors.Preview(old); }
        }
    }
}
