// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using Parametrus.Bridge;
using Parametrus.Core.Geometry;
using Parametrus.Core.Graph;
using static Parametrus.Bridge.BridgeJson;

namespace Parametrus.FreeCAD
{
    // Nodes that use the FreeCAD addon AET4FreeCAD (Advanced Engineering Tools, github.com/Lukas-Wieser/AET4FreeCAD)
    // together with the Fasteners workbench. Bridge commands "aet.*" in freecad/ParametrusBridge/parametrus_aet.py.

    [Node("freecad.aet.bolts", "Bolt Group", "FreeCAD", "Connections",
        Description = "Bolt assembly of AET4FreeCAD (bolt, washers, nuts from the Fasteners workbench) at a planar face: " +
                      "the bolt length follows from the clamped parts, holes are cut into the clamped parts. " +
                      "Point = centre of the bolt pattern on the head side face, Normal = out of that face. " +
                      "Simplified (default on) = AET's simplified display without chamfers and thread. Run = false deletes the bolt groups of this node (with their holes). Needs the FreeCAD addons AET4FreeCAD and Fasteners.",
        Keywords = "bolt screw nut washer assembly hole connection fastener end plate aet garnitur")]
    public sealed class FcBoltGroupNode : BridgeBakeNode<FcObject, FreeCadBinding>
    {
        protected override string Command => "aet.bolts";
        protected override string OutputName => "Bolts";
        // bolts are added once the model is correct and must go again when switched off (holes are removed with them)
        protected override bool DeleteWhenOff => true;

        protected override void DefineInputs()
        {
            AddInput<FcObject>("Part", "P", "Part whose face carries the bolt heads (e.g. the end plate)");
            AddInput<Point3>("Point", "Pt", "Centre of the bolt pattern on the head side face");
            AddInput<Vector3>("Normal", "N", "Direction out of the head side face (bolt heads on this side)", Access.Item, new Vector3(0, 0, 1));
            AddInput<Vector3>("X Direction", "X", "Direction of the pattern X axis on the face", Access.Item, new Vector3(1, 0, 0));
            AddInput<string>("Spacing X", "Sx", "Bolt distances along X, e.g. '120' (2 bolts), '2*70' (3 bolts), empty = one column", Access.Item, "", optional: true);
            AddInput<string>("Spacing Y", "Sy", "Bolt distances along Y (normal x X)", Access.Item, "", optional: true);
            AddInput<string>("Size", "D", "Bolt size, e.g. M16", Access.Item, "M16");
            AddInput<string>("Standard", "Std", "Bolt standard of the Fasteners workbench, e.g. ISO4014 (hexagon head bolt), ISO4017 (fully threaded)", Access.Item, "ISO4014", optional: true);
            AddInput<string>("Hole Clearance", "Cl", "Hole clearance in mm (EN 1090-2 normal round holes: 2 for M12–M24, 3 from M27) or fein / mittel / grob (ISO 273)", Access.Item, "2", optional: true);
            AddInput<bool>("Holes", "H", "Cut holes into the clamped parts", Access.Item, true, optional: true);
            AddInput<double>("Checking Distance", "Dist", "How far through the parts clamped material is searched", Access.Item, 100.0, optional: true);
            AddInput<bool>("Simplified", "S", SimplifiedHelp, Access.Item, true, optional: true);
        }

        internal const string SimplifiedHelp = "Simplified display: simple solids (hexagonal prisms, cylinders) instead of the detailed parts with chamfers and thread. " +
                                               "Same lengths and positions, much faster. Tekla: no effect.";

        protected override void DefineOutputs()
        {
            AddOutput<string>("Bolt Length", "L", "Bolt length chosen from the standard lengths");
            AddOutput<double>("Grip", "G", "Clamp length (thickness of the clamped parts)");
            AddOutput<int>("Count", "C", "Number of bolts");
            AddOutput<string>("Info", "I", "Status of the bolt group");
        }

        protected override object PreviewOf(SolveAccess da)
        {
            if (!da.TryGet<Point3>(1, out var p)) return null;
            var n = da.GetOrDefault(2, new Vector3(0, 0, 1));
            return new Line3(p, p + n.Unitize() * 40);
        }

        protected override JsonObject BuildArgs(SolveAccess da)
        {
            var part = da.Get<FcObject>(0) ?? throw new SkipIterationException("No part.");
            var a = new JsonObject
            {
                ["target"] = part.Key,
                ["point"] = J(da.Get<Point3>(1)),
                ["normal"] = J(da.GetOrDefault(2, new Vector3(0, 0, 1))),
                ["xdir"] = J(da.GetOrDefault(3, new Vector3(1, 0, 0))),
                ["pattern_x"] = da.GetOrDefault(4, ""),
                ["pattern_y"] = da.GetOrDefault(5, ""),
                ["diameter"] = da.GetOrDefault(6, "M16"),
                ["screw"] = da.GetOrDefault(7, "ISO4014"),
                ["clearance"] = da.GetOrDefault(8, "2"),
                ["holes"] = da.GetOrDefault(9, true),
                ["distance"] = da.GetOrDefault(10, 100.0),
                ["simplified"] = da.GetOrDefault(11, true),
                ["share"] = false,
            };
            return a;
        }

        protected override void Answered(SolveAccess da, JsonNode answer)
        {
            if (!(answer is JsonObject o)) return;
            da.Set(1, (string)o["screw_length"] ?? "");
            da.Set(2, o["clamp"]?.GetValue<double>() ?? 0.0);
            da.Set(3, o["count"]?.GetValue<int>() ?? 0);
            da.Set(4, (string)o["status"] ?? "");
            if (o["warnings"] is JsonArray w)
                foreach (var m in w) da.Warn((string)m);
            var clamp = o["clamp"]?.GetValue<double>() ?? 0.0;
            if (clamp < 1e-6) da.Warn("No clamped material found below the face – check Point and Normal.");
        }
    }
}
