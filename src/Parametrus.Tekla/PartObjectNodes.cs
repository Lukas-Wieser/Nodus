// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using Parametrus.Core.Geometry;
using Parametrus.Core.Graph;
using TSM = Tekla.Structures.Model;

namespace Parametrus.Tekla
{
    /// <summary>Bundled part attributes, passed as one value (e.g. through components or remote links).</summary>
    public sealed class PartAttributes
    {
        public string Name, Profile, Material, Finish, Class;
        public int Phase;
        public List<string> UserAttributes = new List<string>();
        public override string ToString() => $"Part Attributes ({Name ?? "-"}, {Profile ?? "-"}, {Material ?? "-"}, Class {Class ?? "-"})";
    }

    /// <summary>Bundled part position (plane, rotation, depth and their offsets).</summary>
    public sealed class PartPositionValue
    {
        public TSM.Position.PlaneEnum Plane = TSM.Position.PlaneEnum.MIDDLE;
        public TSM.Position.RotationEnum Rotation = TSM.Position.RotationEnum.TOP;
        public TSM.Position.DepthEnum Depth = TSM.Position.DepthEnum.MIDDLE;
        public double PlaneOffset, RotationOffset, DepthOffset;
        public override string ToString() => $"Position ({Plane} {PlaneOffset:0.#}, {Rotation} {RotationOffset:0.#}°, {Depth} {DepthOffset:0.#})";
    }

    [Node("tekla.part.attributes", "Part Attributes", "Tekla Model", "Position",
        Description = "Bundles name, profile, material, finish, class, phase and user attributes into one value for 'Beam From Line'.",
        Keywords = "attributes properties bundle name profile material class phase uda")]
    public sealed class PartAttributesNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<string>("Name", "N", "Part name", Access.Item, null, optional: true);
            AddInput<string>("Profile", "Pr", "Profile", Access.Item, null, optional: true);
            AddInput<string>("Material", "Mat", "Material", Access.Item, null, optional: true);
            AddInput<string>("Finish", "F", "Finish", Access.Item, null, optional: true);
            AddInput<string>("Class", "Cl", "Class", Access.Item, null, optional: true);
            AddInput<int>("Phase", "Ph", "Phase number (0 = do not change)", Access.Item, 0, optional: true);
            AddInput<string>("User Attributes", "UDA", "NAME=VALUE per item", Access.List, null, optional: true);
            AddOutput<PartAttributes>("Attributes", "A", "Part attributes");
        }

        protected override void Solve(SolveAccess da)
        {
            var a = new PartAttributes();
            if (da.TryGet<string>(0, out var n)) a.Name = n;
            if (da.TryGet<string>(1, out var p)) a.Profile = p;
            if (da.TryGet<string>(2, out var m)) a.Material = m;
            if (da.TryGet<string>(3, out var f)) a.Finish = f;
            if (da.TryGet<string>(4, out var c)) a.Class = c;
            a.Phase = da.GetOrDefault(5, 0);
            foreach (var u in da.GetList<string>(6)) if (!string.IsNullOrWhiteSpace(u)) a.UserAttributes.Add(u);
            da.Set(0, a);
        }
    }

    [Node("tekla.part.positionsettings", "Position Settings", "Tekla Model", "Position",
        Description = "Bundles position plane, rotation, depth and offsets into one value for 'Beam From Line'.",
        Keywords = "position plane rotation depth offset bundle")]
    public sealed class PositionSettingsNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<TSM.Position.PlaneEnum>("Plane", "Pl", "LEFT, MIDDLE, RIGHT", Access.Item, "MIDDLE", true);
            AddInput<double>("Plane Offset", "PlO", "Offset in mm", Access.Item, 0.0, true);
            AddInput<TSM.Position.RotationEnum>("Rotation", "Rot", "FRONT, TOP, BACK, BELOW", Access.Item, "TOP", true);
            AddInput<double>("Rotation Offset", "RotO", "Additional rotation in degrees", Access.Item, 0.0, true);
            AddInput<TSM.Position.DepthEnum>("Depth", "De", "MIDDLE, FRONT, BEHIND", Access.Item, "MIDDLE", true);
            AddInput<double>("Depth Offset", "DeO", "Offset in mm", Access.Item, 0.0, true);
            AddOutput<PartPositionValue>("Position", "P", "Position settings");
        }

        protected override void Solve(SolveAccess da)
        {
            var p = new PartPositionValue();
            if (da.TryGet<TSM.Position.PlaneEnum>(0, out var pl)) p.Plane = pl;
            p.PlaneOffset = da.GetOrDefault(1, 0.0);
            if (da.TryGet<TSM.Position.RotationEnum>(2, out var r)) p.Rotation = r;
            p.RotationOffset = da.GetOrDefault(3, 0.0);
            if (da.TryGet<TSM.Position.DepthEnum>(4, out var d)) p.Depth = d;
            p.DepthOffset = da.GetOrDefault(5, 0.0);
            da.Set(0, p);
        }
    }

    [Node("tekla.model.beamfromline", "Beam From Line", "Tekla Model", "Parts",
        Description = "Creates/updates a beam along a line, with bundled 'Part Attributes' and 'Position Settings'. Profile overrides the profile of the attributes.",
        Keywords = "part beam line curve attributes position create")]
    public sealed class BeamFromLineNode : TeklaBakeNode<TSM.Beam>
    {
        protected override object PreviewOf(SolveAccess da) => da.TryGet<Line3>(0, out var l) ? l : null;
        protected override string OutputName => "Beam";

        protected override void DefineInputs()
        {
            AddInput<Line3>("Line", "L", "Beam axis (start → end)");
            AddInput<string>("Profile", "Pr", "Profile (overrides the attributes)", Access.Item, null, optional: true);
            AddInput<PartAttributes>("Attributes", "A", "From 'Part Attributes'", Access.Item, null, optional: true);
            AddInput<PartPositionValue>("Position", "P", "From 'Position Settings'", Access.Item, null, optional: true);
        }

        protected override TSM.Beam Build(SolveAccess da, TSM.Beam existing)
        {
            var l = da.Get<Line3>(0);
            var b = existing ?? new TSM.Beam(TSM.Beam.BeamTypeEnum.BEAM);
            b.StartPoint = TeklaLibrary.P(l.Start);
            b.EndPoint = TeklaLibrary.P(l.End);
            da.TryGet<PartAttributes>(2, out var a);
            var profile = da.TryGet<string>(1, out var pr) && !string.IsNullOrEmpty(pr) ? pr : a?.Profile;
            b.Profile.ProfileString = string.IsNullOrEmpty(profile) ? "HEA300" : profile;
            b.Material.MaterialString = string.IsNullOrEmpty(a?.Material) ? "S355JR" : a.Material;
            if (!string.IsNullOrEmpty(a?.Class)) b.Class = a.Class;
            if (!string.IsNullOrEmpty(a?.Name)) b.Name = a.Name;
            if (!string.IsNullOrEmpty(a?.Finish)) b.Finish = a.Finish;
            if (da.TryGet<PartPositionValue>(3, out var p) && p != null)
            {
                b.Position.Plane = p.Plane; b.Position.PlaneOffset = p.PlaneOffset;
                b.Position.Rotation = p.Rotation; b.Position.RotationOffset = p.RotationOffset;
                b.Position.Depth = p.Depth; b.Position.DepthOffset = p.DepthOffset;
            }
            return b;
        }

        protected override void AfterWrite(SolveAccess da, TSM.Beam obj)
        {
            if (!da.TryGet<PartAttributes>(2, out var a) || a == null) return;
            if (a.Phase > 0) obj.SetPhase(new TSM.Phase(a.Phase));
            foreach (var u in a.UserAttributes)
            {
                var i = u.IndexOf('=');
                if (i <= 0) continue;
                var name = u.Substring(0, i).Trim(); var val = u.Substring(i + 1).Trim();
                if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var iv)) obj.SetUserProperty(name, iv);
                else if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var dv)) obj.SetUserProperty(name, dv);
                else obj.SetUserProperty(name, val);
            }
        }
    }
}
