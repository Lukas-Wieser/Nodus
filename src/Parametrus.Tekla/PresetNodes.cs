// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Globalization;
using System.Linq;
using Parametrus.Core.Graph;
using Parametrus.Core.Nodes;
using TSM = Tekla.Structures.Model;

namespace Parametrus.Tekla
{
    /// <summary>Drop-down pickers with the fixed Tekla values. Connect them to the matching inputs of Beam, Column, Bolt Group, Weld …</summary>
    public abstract class TeklaPresetNode : ValuePickerNode
    {
        public override bool FixedItems => true;

        /// <summary>Items from an enum: "Nice Name=ENUM_VALUE", optionally without a common prefix.</summary>
        protected void FromEnum<T>(string defaultValue, string prefix = null) where T : struct
        {
            var names = Enum.GetNames(typeof(T));
            SetItems(names.Select(n => Nice(n, prefix) + "=" + n).ToArray());
            SelectedIndex = Math.Max(0, Array.IndexOf(names, defaultValue));
        }

        internal static string Nice(string n, string prefix)
        {
            if (prefix != null && n.StartsWith(prefix, StringComparison.Ordinal)) n = n.Substring(prefix.Length);
            var t = n.Replace('_', ' ').ToLowerInvariant();
            return t.Length == 0 ? n : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(t);
        }
    }

    [Node("tekla.preset.plane", "Position Plane", "Tekla Model", "Position",
        Description = "On plane position of a part: Left, Middle, Right. Connect to 'Position Plane'.", Keywords = "position plane left middle right on plane")]
    public sealed class PositionPlaneNode : TeklaPresetNode
    {
        public PositionPlaneNode() => FromEnum<TSM.Position.PlaneEnum>("MIDDLE");
    }

    [Node("tekla.preset.rotation", "Rotation", "Tekla Model", "Position",
        Description = "Rotation of a part: Front, Top, Back, Below. Connect to 'Rotation'.", Keywords = "position rotation front top back below")]
    public sealed class RotationNode : TeklaPresetNode
    {
        public RotationNode() => FromEnum<TSM.Position.RotationEnum>("TOP");
    }

    [Node("tekla.preset.depth", "Position Depth", "Tekla Model", "Position",
        Description = "At depth position of a part: Middle, Front, Behind. Connect to 'Position Depth'.", Keywords = "position depth middle front behind at depth")]
    public sealed class PositionDepthNode : TeklaPresetNode
    {
        public PositionDepthNode() => FromEnum<TSM.Position.DepthEnum>("MIDDLE");
    }

    [Node("tekla.preset.class", "Class", "Tekla Model", "Position",
        Description = "Part class (controls the color in the model view with the default object representation). Connect to 'Class'.", Keywords = "class color colour number")]
    public sealed class ClassNode : TeklaPresetNode
    {
        public ClassNode()
        {
            SetItems("1 Grey=1", "2 Red=2", "3 Green=3", "4 Blue=4", "5 Cyan=5", "6 Yellow=6", "7 Magenta=7",
                     "8 Brown=8", "9 Dark green=9", "10 Dark blue=10", "11 Forest green=11", "12 Orange=12", "13 Light grey=13", "14 Dark grey=14",
                     "99 Invisible=99");
            SelectedIndex = 2;
        }
    }

    [Node("tekla.preset.weldtype", "Weld Type", "Tekla Model", "Position",
        Description = "Weld types of Tekla (fillet, bevel, …). Connect to 'Type' of the Weld node.", Keywords = "weld type fillet bevel butt")]
    public sealed class WeldTypeNode : TeklaPresetNode
    {
        public WeldTypeNode() => FromEnum<TSM.BaseWeld.WeldTypeEnum>("WELD_TYPE_FILLET", "WELD_TYPE_");
    }

    [Node("tekla.preset.bolttype", "Bolt Type", "Tekla Model", "Position",
        Description = "Site or workshop bolt. Connect to 'Type' of the Bolt Group node.", Keywords = "bolt site workshop")]
    public sealed class BoltTypeNode : TeklaPresetNode
    {
        public BoltTypeNode() => FromEnum<BoltKind>("Site");
    }

    [Node("tekla.preset.position", "Part Position", "Tekla Model", "Position",
        Description = "Plane, rotation and depth with offsets in one node. The outputs go to the matching inputs of Beam, Column, Poly Beam.",
        Keywords = "position plane rotation depth offset placement")]
    public sealed class PartPositionNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<TSM.Position.PlaneEnum>("Plane", "Pl", "LEFT, MIDDLE, RIGHT", Access.Item, "MIDDLE", true);
            AddInput<double>("Plane Offset", "PlO", "Offset in mm", Access.Item, 0.0, true);
            AddInput<TSM.Position.RotationEnum>("Rotation", "Rot", "FRONT, TOP, BACK, BELOW", Access.Item, "TOP", true);
            AddInput<double>("Rotation Offset", "RotO", "Additional rotation in degrees", Access.Item, 0.0, true);
            AddInput<TSM.Position.DepthEnum>("Depth", "De", "MIDDLE, FRONT, BEHIND", Access.Item, "MIDDLE", true);
            AddInput<double>("Depth Offset", "DeO", "Offset in mm", Access.Item, 0.0, true);
            AddOutput<TSM.Position.PlaneEnum>("Position Plane", "PlP", "To 'Position Plane'");
            AddOutput<double>("Plane Offset", "PlO", "To 'Plane Offset'");
            AddOutput<TSM.Position.RotationEnum>("Rotation", "Rot", "To 'Rotation'");
            AddOutput<double>("Rotation Offset", "RotO", "To 'Rotation Offset'");
            AddOutput<TSM.Position.DepthEnum>("Position Depth", "DeP", "To 'Position Depth'");
            AddOutput<double>("Depth Offset", "DeO", "To 'Depth Offset'");
        }

        protected override void Solve(SolveAccess da)
        {
            da.Set(0, da.Get<TSM.Position.PlaneEnum>(0));
            da.Set(1, da.Get<double>(1));
            da.Set(2, da.Get<TSM.Position.RotationEnum>(2));
            da.Set(3, da.Get<double>(3));
            da.Set(4, da.Get<TSM.Position.DepthEnum>(4));
            da.Set(5, da.Get<double>(5));
        }
    }
}
