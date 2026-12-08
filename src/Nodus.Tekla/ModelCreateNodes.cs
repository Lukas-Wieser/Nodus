// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Nodus.Core.Data;
using Nodus.Core.Geometry;
using Nodus.Core.Graph;
using Tekla.Structures;
using T3D = Tekla.Structures.Geometry3d;
using TSM = Tekla.Structures.Model;

namespace Nodus.Tekla
{
    /// <summary>Shared part attribute inputs (profile, material, class, name, numbering, position).</summary>
    internal static class PartInputs
    {
        public static void Define(Node n, Func<Type, string, string, string, Access, object, bool, InputPort> add, string profile, bool position = true)
        {
            add(typeof(string), "Profile", "Pr", "Profile, e.g. HEA300, PL20*200", Access.Item, profile, false);
            add(typeof(string), "Material", "Mat", "Material grade", Access.Item, "S355JR", false);
            add(typeof(string), "Class", "Cl", "Class (color)", Access.Item, "3", true);
            add(typeof(string), "Name", "N", "Part name", Access.Item, null, true);
            add(typeof(string), "Part Prefix", "PP", "Part numbering prefix", Access.Item, null, true);
            add(typeof(string), "Assembly Prefix", "AP", "Assembly numbering prefix", Access.Item, null, true);
            add(typeof(string), "Finish", "F", "Finish", Access.Item, null, true);
            if (position)
            {
                add(typeof(TSM.Position.PlaneEnum), "Position Plane", "PlP", "LEFT, MIDDLE, RIGHT", Access.Item, "MIDDLE", true);
                add(typeof(double), "Plane Offset", "PlO", "Offset of the plane position", Access.Item, 0.0, true);
                add(typeof(TSM.Position.RotationEnum), "Rotation", "Rot", "FRONT, TOP, BACK, BELOW", Access.Item, "TOP", true);
                add(typeof(double), "Rotation Offset", "RotO", "Additional rotation in degrees", Access.Item, 0.0, true);
                add(typeof(TSM.Position.DepthEnum), "Position Depth", "DeP", "MIDDLE, FRONT, BEHIND", Access.Item, "MIDDLE", true);
                add(typeof(double), "Depth Offset", "DeO", "Offset of the depth position", Access.Item, 0.0, true);
            }
        }

        public static void Apply(SolveAccess da, TSM.Part p, bool position = true)
        {
            p.Profile.ProfileString = da.Get<string>("Profile");
            p.Material.MaterialString = da.Get<string>("Material");
            if (da.TryGet<string>("Class", out var c) && c != null) p.Class = c;
            if (da.TryGet<string>("Name", out var n) && n != null) p.Name = n;
            if (da.TryGet<string>("Part Prefix", out var pp) && pp != null) p.PartNumber.Prefix = pp;
            if (da.TryGet<string>("Assembly Prefix", out var ap) && ap != null) p.AssemblyNumber.Prefix = ap;
            if (da.TryGet<string>("Finish", out var f) && f != null) p.Finish = f;
            if (!position) return;
            if (da.TryGet<TSM.Position.PlaneEnum>("Position Plane", out var pl)) p.Position.Plane = pl;
            p.Position.PlaneOffset = da.GetOrDefault("Plane Offset", 0.0);
            if (da.TryGet<TSM.Position.RotationEnum>("Rotation", out var r)) p.Position.Rotation = r;
            p.Position.RotationOffset = da.GetOrDefault("Rotation Offset", 0.0);
            if (da.TryGet<TSM.Position.DepthEnum>("Position Depth", out var d)) p.Position.Depth = d;
            p.Position.DepthOffset = da.GetOrDefault("Depth Offset", 0.0);
        }
    }

    [Node("tekla.model.beam", "Beam", "Tekla Model", "Parts", Description = "Creates/updates a beam between two points.", Keywords = "part steel profile member create")]
    public sealed class BeamNode : TeklaBakeNode<TSM.Beam>
    {
        protected override object PreviewOf(SolveAccess da) =>
            da.TryGet<Point3>(0, out var a) && da.TryGet<Point3>(1, out var b) ? new Line3(a, b) : null;

        protected override string OutputName => "Beam";
        protected override void DefineInputs()
        {
            AddInput<Point3>("Start", "S", "Start point");
            AddInput<Point3>("End", "E", "End point");
            PartInputs.Define(this, AddInput, "HEA300");
        }

        protected override TSM.Beam Build(SolveAccess da, TSM.Beam existing)
        {
            var b = existing ?? new TSM.Beam(TSM.Beam.BeamTypeEnum.BEAM);
            b.StartPoint = TeklaLibrary.P(da.Get<Point3>(0));
            b.EndPoint = TeklaLibrary.P(da.Get<Point3>(1));
            PartInputs.Apply(da, b);
            return b;
        }
    }

    [Node("tekla.model.column", "Column", "Tekla Model", "Parts", Description = "Creates/updates a column from a base point and height.", Keywords = "part steel post vertical create")]
    public sealed class ColumnNode : TeklaBakeNode<TSM.Beam>
    {
        protected override object PreviewOf(SolveAccess da) =>
            da.TryGet<Point3>(0, out var a) ? new Line3(a, new Point3(a.X, a.Y, a.Z + da.GetOrDefault(1, 3000.0))) : null;

        protected override string OutputName => "Column";
        protected override void DefineInputs()
        {
            AddInput<Point3>("Base", "B", "Base point");
            AddInput<double>("Height", "H", "Column height (along global Z)", Access.Item, 3000.0);
            PartInputs.Define(this, AddInput, "HEB300");
        }

        protected override TSM.Beam Build(SolveAccess da, TSM.Beam existing)
        {
            var b = existing ?? new TSM.Beam(TSM.Beam.BeamTypeEnum.COLUMN);
            var p = da.Get<Point3>(0);
            b.StartPoint = TeklaLibrary.P(p);
            b.EndPoint = TeklaLibrary.P(new Point3(p.X, p.Y, p.Z + da.Get<double>(1)));
            PartInputs.Apply(da, b);
            return b;
        }
    }

    [Node("tekla.model.polybeam", "Poly Beam", "Tekla Model", "Parts", Description = "Creates/updates a polybeam through points.", Keywords = "part bent polyline create")]
    public sealed class PolyBeamNode : TeklaBakeNode<TSM.PolyBeam>
    {
        protected override object PreviewOf(SolveAccess da)
        {
            var pts = da.GetList<Point3>(0);
            return pts.Count > 1 ? new Polyline3(pts) : null;
        }

        protected override string OutputName => "PolyBeam";
        protected override void DefineInputs()
        {
            AddInput<Point3>("Points", "P", "Polybeam points", Access.List);
            AddInput<double>("Chamfer Radius", "R", "Arc radius at the inner points (0 = none)", Access.Item, 0.0, optional: true);
            PartInputs.Define(this, AddInput, "HEA300");
        }

        protected override TSM.PolyBeam Build(SolveAccess da, TSM.PolyBeam existing)
        {
            var pts = da.GetList<Point3>(0);
            if (pts.Count < 2) throw new SkipIterationException("At least 2 points required.");
            var b = existing ?? new TSM.PolyBeam();
            var r = da.GetOrDefault(1, 0.0);
            b.Contour = new TSM.Contour();
            for (int i = 0; i < pts.Count; i++)
            {
                var ch = r > 0 && i > 0 && i < pts.Count - 1
                    ? new TSM.Chamfer(r, 0, TSM.Chamfer.ChamferTypeEnum.CHAMFER_ROUNDING)
                    : new TSM.Chamfer();
                b.AddContourPoint(new TSM.ContourPoint(TeklaLibrary.P(pts[i]), ch));
            }
            PartInputs.Apply(da, b);
            return b;
        }
    }

    [Node("tekla.model.contourplate", "Contour Plate", "Tekla Model", "Parts", Description = "Creates/updates a plate from a closed outline.", Keywords = "part plate sheet polygon create")]
    public sealed class ContourPlateNode : TeklaBakeNode<TSM.ContourPlate>
    {
        protected override object PreviewOf(SolveAccess da)
        {
            var pts = da.GetList<Point3>(0).ToList();
            if (pts.Count < 3) return null;
            pts.Add(pts[0]);
            return new Polyline3(pts);
        }

        protected override string OutputName => "Plate";
        protected override void DefineInputs()
        {
            AddInput<Point3>("Outline", "P", "Corner points (or polyline vertices)", Access.List);
            AddInput<double>("Chamfer", "C", "Chamfer size per corner (list repeats, 0 = none)", Access.List, 0.0, optional: true);
            PartInputs.Define(this, AddInput, "PL20", position: false);
            AddInput<TSM.Position.DepthEnum>("Position Depth", "DeP", "MIDDLE, FRONT, BEHIND", Access.Item, "MIDDLE", true);
            AddInput<double>("Depth Offset", "DeO", "Offset of the depth position", Access.Item, 0.0, true);
        }

        protected override TSM.ContourPlate Build(SolveAccess da, TSM.ContourPlate existing)
        {
            var pts = da.GetList<Point3>(0);
            if (pts.Count > 3 && pts[0].EpsilonEquals(pts[pts.Count - 1])) pts.RemoveAt(pts.Count - 1);
            if (pts.Count < 3) throw new SkipIterationException("At least 3 points required.");
            var ch = da.GetList<double>(1);
            var p = existing ?? new TSM.ContourPlate();
            p.Contour = new TSM.Contour();
            for (int i = 0; i < pts.Count; i++)
            {
                var c = ch.Count == 0 ? 0 : ch[Math.Min(i, ch.Count - 1)];
                p.AddContourPoint(new TSM.ContourPoint(TeklaLibrary.P(pts[i]),
                    c > 0 ? new TSM.Chamfer(c, c, TSM.Chamfer.ChamferTypeEnum.CHAMFER_LINE) : new TSM.Chamfer()));
            }
            PartInputs.Apply(da, p, position: false);
            if (da.TryGet<TSM.Position.DepthEnum>("Position Depth", out var d)) p.Position.Depth = d;
            p.Position.DepthOffset = da.GetOrDefault("Depth Offset", 0.0);
            return p;
        }
    }

    public enum BoltKind { Site, Workshop }

    [Node("tekla.model.bolts", "Bolt Group", "Tekla Model", "Connections", Description = "Bolt array between parts along a line (first point -> second point).", Keywords = "bolt screw connect array")]
    public sealed class BoltGroupNode : TeklaBakeNode<TSM.BoltArray>
    {
        protected override string OutputName => "Bolts";
        protected override void DefineInputs()
        {
            AddInput<TSM.Part>("Main Part", "M", "Part to bolt to");
            AddInput<TSM.Part>("Secondary Parts", "S", "Parts to be bolted", Access.List, null, optional: true);
            AddInput<Point3>("First Point", "P1", "Start of the bolt group x-direction");
            AddInput<Point3>("Second Point", "P2", "Direction point");
            AddInput<double>("Size", "D", "Bolt diameter", Access.Item, 20.0);
            AddInput<string>("Standard", "Std", "Bolt standard (catalog)", Access.Item, "8.8XOX");
            AddInput<string>("Spacing X", "X", "Distances in x, Tekla syntax e.g. '50 2*80'", Access.Item, "0");
            AddInput<string>("Spacing Y", "Y", "Distances in y, e.g. '0' or '-60 120'", Access.Item, "0");
            AddInput<double>("Tolerance", "T", "Hole tolerance", Access.Item, 2.0, optional: true);
            AddInput<BoltKind>("Type", "Ty", "Site or Workshop", Access.Item, "Site", optional: true);
            AddInput<double>("Extra Length", "EL", "Extra bolt length", Access.Item, 0.0, optional: true);
        }

        protected override TSM.BoltArray Build(SolveAccess da, TSM.BoltArray existing)
        {
            var b = existing ?? new TSM.BoltArray();
            b.PartToBoltTo = da.Get<TSM.Part>(0);
            var sec = da.GetList<TSM.Part>(1).Where(p => p != null).ToList();
            b.PartToBeBolted = sec.Count > 0 ? sec[0] : b.PartToBoltTo;
            b.OtherPartsToBolt?.Clear();
            foreach (var p in sec.Skip(1)) b.AddOtherPartToBolt(p);
            b.FirstPosition = TeklaLibrary.P(da.Get<Point3>(2));
            b.SecondPosition = TeklaLibrary.P(da.Get<Point3>(3));
            b.BoltSize = da.Get<double>(4);
            b.BoltStandard = da.Get<string>(5);
            b.Tolerance = da.GetOrDefault(8, 2.0);
            b.BoltType = da.GetOrDefault(9, BoltKind.Site) == BoltKind.Site ? TSM.BoltGroup.BoltTypeEnum.BOLT_TYPE_SITE : TSM.BoltGroup.BoltTypeEnum.BOLT_TYPE_WORKSHOP;
            b.ExtraLength = da.GetOrDefault(10, 0.0);

            while (b.GetBoltDistXCount() > 0) b.RemoveBoltDistX(0);
            while (b.GetBoltDistYCount() > 0) b.RemoveBoltDistY(0);
            foreach (var x in TeklaContext.ParseDistanceList(da.Get<string>(6))) b.AddBoltDistX(x);
            foreach (var y in TeklaContext.ParseDistanceList(da.Get<string>(7))) b.AddBoltDistY(y);
            if (b.GetBoltDistXCount() == 0) b.AddBoltDistX(0);
            if (b.GetBoltDistYCount() == 0) b.AddBoltDistY(0);
            return b;
        }
    }

    /// <summary>
    /// Bolt group at a planar face with the same ports and result as the FreeCAD node 'Bolt Group' (freecad.aet.bolts,
    /// AET4FreeCAD), so one .nodus file gives the same bolts in both programs (see HostNodes). The clamped parts are
    /// searched along the bolt axes (Checking Distance), the pattern is centred at Point.
    /// </summary>
    [Node("tekla.model.facebolts", "Bolt Group at Face", "Tekla Model", "Connections",
        Description = "Bolt group at a planar face (same ports as the FreeCAD node 'Bolt Group'): Point = centre of the bolt pattern on the head side face, " +
                      "Normal = out of that face (bolt axis). The clamped parts are found along the bolt axes within the Checking Distance. " +
                      "Run = false deletes the bolt group.",
        Keywords = "bolt screw nut washer assembly hole connection fastener end plate face")]
    public sealed class FaceBoltGroupNode : TeklaBakeNode<TSM.BoltArray>
    {
        /// <summary>Tekla bolt standard used when 'Standard' names a bolt standard of the FreeCAD Fasteners workbench (ISO4014 …).</summary>
        public const string DefaultTeklaStandard = "8.8XOX";

        protected override string OutputName => "Bolts";
        protected override bool DeleteWhenOff => true;

        protected override void DefineInputs()
        {
            AddInput<TSM.Part>("Part", "P", "Part whose face carries the bolt heads (e.g. the end plate)");
            AddInput<Point3>("Point", "Pt", "Centre of the bolt pattern on the head side face");
            AddInput<Vector3>("Normal", "N", "Direction out of the head side face (bolt heads on this side)", Access.Item, new Vector3(0, 0, 1));
            AddInput<Vector3>("X Direction", "X", "Direction of the pattern X axis on the face", Access.Item, new Vector3(1, 0, 0));
            AddInput<string>("Spacing X", "Sx", "Bolt distances along X, e.g. '120' (2 bolts), '2*70' (3 bolts), empty = one column", Access.Item, "", optional: true);
            AddInput<string>("Spacing Y", "Sy", "Bolt distances along Y (normal x X)", Access.Item, "", optional: true);
            AddInput<string>("Size", "D", "Bolt size, e.g. M16", Access.Item, "M16");
            AddInput<string>("Standard", "Std", "Tekla bolt standard (catalog), e.g. 8.8XOX. FreeCAD names (ISO4014 …) use " + DefaultTeklaStandard, Access.Item, "ISO4014", optional: true);
            AddInput<string>("Hole Clearance", "Cl", "Hole clearance in mm (EN 1090-2 normal round holes: 2 for M12–M24, 3 from M27) or fein / mittel / grob (ISO 273)", Access.Item, "2", optional: true);
            AddInput<bool>("Holes", "H", "Cut holes into the clamped parts", Access.Item, true, optional: true);
            AddInput<double>("Checking Distance", "Dist", "How far through the parts clamped material is searched", Access.Item, 100.0, optional: true);
        }

        protected override void DefineExtraOutputs()
        {
            AddOutput<string>("Bolt Length", "L", "Bolt length chosen by Tekla");
            AddOutput<double>("Grip", "G", "Clamp length (thickness of the clamped parts)");
            AddOutput<int>("Count", "C", "Number of bolts");
            AddOutput<string>("Info", "I", "Status of the bolt group");
        }

        // set by WorkPlane (global coordinates) for Build / AfterWrite of the same iteration
        private List<TSM.Part> _clamped = new List<TSM.Part>();
        private double _grip;
        private List<double> _xs = new List<double>(), _ys = new List<double>();
        private Vector3 _n, _x, _y;

        protected override object PreviewOf(SolveAccess da)
        {
            if (!da.TryGet<Point3>(1, out var p)) return null;
            var n = da.GetOrDefault(2, new Vector3(0, 0, 1));
            return new Line3(p, p + n.Unitize() * 40);
        }

        /// <summary>Bolt positions along one axis, centred: '2*70' -> -70, 0, 70; '' -> 0.</summary>
        internal static List<double> Centred(string spacing)
        {
            var d = TeklaContext.ParseDistanceList(spacing ?? "");
            var res = new List<double> { 0 };
            foreach (var x in d) res.Add(res[res.Count - 1] + x);
            var mid = res[res.Count - 1] / 2;
            return res.Select(x => x - mid).ToList();
        }

        /// <summary>Bolt diameter from 'M16', '16', 'M 16'.</summary>
        internal static double Diameter(string size)
        {
            var t = (size ?? "").Trim().TrimStart('M', 'm').Trim().Replace(',', '.');
            return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d > 0 ? d : throw new FormatException($"Bolt size '{size}' is not valid (e.g. M16).");
        }

        /// <summary>Hole clearance in mm: a number, or fein / mittel / grob (ISO 273 for the given diameter).</summary>
        internal static double Clearance(string text, double d)
        {
            var t = (text ?? "").Trim().Replace(',', '.');
            if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var mm)) return Math.Max(0, mm);
            // ISO 273 clearance holes (fine, medium, coarse) for common sizes
            var table = new Dictionary<int, double[]>
            {
                [8] = new[] { 8.4, 9, 10 }, [10] = new[] { 10.5, 11, 12 }, [12] = new[] { 13, 13.5, 14.5 }, [14] = new[] { 15, 15.5, 16.5 },
                [16] = new double[] { 17, 17.5, 18.5 }, [18] = new double[] { 19, 20, 21 }, [20] = new double[] { 21, 22, 24 }, [22] = new double[] { 23, 24, 26 },
                [24] = new double[] { 25, 26, 28 }, [27] = new double[] { 28, 30, 32 }, [30] = new double[] { 31, 33, 35 }, [36] = new double[] { 37, 39, 42 },
            };
            int k = t.StartsWith("f", StringComparison.OrdinalIgnoreCase) ? 0 : t.StartsWith("g", StringComparison.OrdinalIgnoreCase) || t.StartsWith("c", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
            return table.TryGetValue((int)Math.Round(d), out var row) ? row[k] - d : new[] { 1.0, 2.0, 3.0 }[k];
        }

        /// <summary>Tekla catalog standard: names of the FreeCAD Fasteners workbench (ISO4014, DIN933, EN14399 …) map to the default.</summary>
        internal static string TeklaStandard(string std)
        {
            var s = (std ?? "").Trim();
            if (s.Length == 0) return DefaultTeklaStandard;
            return System.Text.RegularExpressions.Regex.IsMatch(s, @"^(ISO|DIN|EN|ASME|ASTM)\s*-?\d", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ? DefaultTeklaStandard : s;
        }

        protected override TSM.TransformationPlane WorkPlane(SolveAccess da)
        {
            var part = da.Get<TSM.Part>(0) ?? throw new SkipIterationException("No part.");
            var p = da.Get<Point3>(1);
            _n = da.GetOrDefault(2, new Vector3(0, 0, 1)).Unitize();
            if (_n.IsZero) throw new ArgumentException("Normal is zero.");
            var x = da.GetOrDefault(3, new Vector3(1, 0, 0));
            x = x - _n * Vector3.Dot(x, _n);
            if (x.IsZero) x = Math.Abs(_n.Z) < 0.9 ? Vector3.Cross(new Vector3(0, 0, 1), _n) : new Vector3(1, 0, 0);
            _x = x.Unitize();
            _y = Vector3.Cross(_n, _x).Unitize();
            _xs = Centred(da.GetOrDefault(4, ""));
            _ys = Centred(da.GetOrDefault(5, ""));
            var dist = Math.Max(1.0, da.GetOrDefault(10, 100.0));

            // clamped parts: every part whose solid the bolt axis passes through below the face (global coordinates)
            var bolts = (from bx in _xs from yy in _ys select p + _x * bx + _y * yy).ToList();
            var all = bolts.SelectMany(b => new[] { b + _n * 1.0, b - _n * dist }).ToList();
            var min = new T3D.Point(all.Min(q => q.X) - 1, all.Min(q => q.Y) - 1, all.Min(q => q.Z) - 1);
            var max = new T3D.Point(all.Max(q => q.X) + 1, all.Max(q => q.Y) + 1, all.Max(q => q.Z) + 1);
            _clamped = new List<TSM.Part>();
            _grip = 0;
            var found = new Dictionary<Guid, TSM.Part> { [part.Identifier.GUID] = part };
            foreach (var o in TeklaContext.Enumerate<TSM.ModelObject>(TeklaContext.Model.GetModelObjectSelector().GetObjectsByBoundingBox(min, max)))
                if (o is TSM.Part q && !found.ContainsKey(q.Identifier.GUID)) found[q.Identifier.GUID] = q;
            foreach (var q in found.Values)
            {
                double deepest = -1;
                foreach (var b in bolts)
                {
                    var hits = q.GetSolid().Intersect(new T3D.LineSegment(TeklaLibrary.P(b + _n * 1.0), TeklaLibrary.P(b - _n * dist)));
                    foreach (var h in TeklaContext.Enumerate<T3D.Point>(hits?.GetEnumerator() ?? new ArrayList().GetEnumerator()))
                    {
                        var t = Vector3.Dot(new Point3(h.X, h.Y, h.Z) - b, _n * -1);
                        if (t > -1.0 && t <= dist) deepest = Math.Max(deepest, t);
                    }
                }
                if (deepest < 0) continue;
                if (q.Identifier.GUID != part.Identifier.GUID) _clamped.Add(q);
                _grip = Math.Max(_grip, deepest);
            }
            // bolt axis = z of the work plane = Normal
            return new TSM.TransformationPlane(TeklaLibrary.P(p), TeklaLibrary.V(_x), TeklaLibrary.V(_y));
        }

        protected override TSM.BoltArray Build(SolveAccess da, TSM.BoltArray existing)
        {
            var b = existing ?? new TSM.BoltArray();
            var part = da.Get<TSM.Part>(0);
            b.PartToBoltTo = part;
            b.PartToBeBolted = _clamped.Count > 0 ? _clamped[0] : part;
            b.OtherPartsToBolt?.Clear();
            foreach (var q in _clamped.Skip(1)) b.AddOtherPartToBolt(q);

            // local coordinates of the work plane: origin = Point, x = X Direction, z = Normal; the Y rows are centred by Tekla
            var x0 = _xs[0];
            var len = Math.Max(_xs[_xs.Count - 1] - x0, 100.0);
            b.FirstPosition = new T3D.Point(x0, 0, 0);
            b.SecondPosition = new T3D.Point(x0 + len, 0, 0);
            b.StartPointOffset.Dx = 0;
            b.StartPointOffset.Dy = 0;
            b.StartPointOffset.Dz = 0;
            b.EndPointOffset.Dx = 0;
            b.EndPointOffset.Dy = 0;
            b.EndPointOffset.Dz = 0;

            var d = Diameter(da.GetOrDefault(6, "M16"));
            b.BoltSize = d;
            b.BoltStandard = TeklaStandard(da.GetOrDefault(7, "ISO4014"));
            b.Tolerance = Clearance(da.GetOrDefault(8, "2"), d);
            var holes = da.GetOrDefault(9, true);
            b.Hole1 = b.Hole2 = b.Hole3 = b.Hole4 = b.Hole5 = holes;
            b.CutLength = Math.Max(1.0, da.GetOrDefault(10, 100.0)) * 2;
            b.BoltType = TSM.BoltGroup.BoltTypeEnum.BOLT_TYPE_SITE;

            while (b.GetBoltDistXCount() > 0) b.RemoveBoltDistX(0);
            while (b.GetBoltDistYCount() > 0) b.RemoveBoltDistY(0);
            for (int i = 1; i < _xs.Count; i++) b.AddBoltDistX(_xs[i] - _xs[i - 1]);
            for (int i = 1; i < _ys.Count; i++) b.AddBoltDistY(_ys[i] - _ys[i - 1]);
            if (b.GetBoltDistXCount() == 0) b.AddBoltDistX(0);
            if (b.GetBoltDistYCount() == 0) b.AddBoltDistY(0);
            return b;
        }

        protected override void AfterWrite(SolveAccess da, TSM.BoltArray obj)
        {
            double length = 0;
            obj.GetReportProperty("LENGTH", ref length);
            da.Set(1, length > 0 ? length.ToString("0.#", CultureInfo.InvariantCulture) : "");
            da.Set(2, _grip);
            da.Set(3, _xs.Count * _ys.Count);
            da.Set(4, _clamped.Count > 0 ? "ok" : "no clamped parts");
            if (_grip < 1e-6) da.Warn("No clamped material found below the face – check Point and Normal.");
            if (_clamped.Count == 0) da.Warn("No other part found along the bolt axes (Checking Distance).");
            var std = da.GetOrDefault(7, "");
            if (TeklaStandard(std) != (std ?? "").Trim()) da.Remark($"Standard '{std}' is a FreeCAD name: Tekla uses '{DefaultTeklaStandard}'.");
        }
    }

    [Node("tekla.model.weld", "Weld", "Tekla Model", "Connections", Description = "Weld between a main and a secondary object.", Keywords = "welding fillet connect")]
    public sealed class WeldNode : TeklaBakeNode<TSM.Weld>
    {
        protected override void DefineInputs()
        {
            AddInput<TSM.ModelObject>("Main", "M", "Main part");
            AddInput<TSM.ModelObject>("Secondary", "S", "Secondary part");
            AddInput<double>("Size", "a", "Weld size above line", Access.Item, 4.0);
            AddInput<TSM.BaseWeld.WeldTypeEnum>("Type", "Ty", "Weld type above line (e.g. WELD_TYPE_FILLET)", Access.Item, "WELD_TYPE_FILLET");
            AddInput<double>("Size Below", "b", "Weld size below line (0 = none)", Access.Item, 0.0, optional: true);
            AddInput<bool>("Shop Weld", "Sh", "Workshop weld", Access.Item, true, optional: true);
            AddInput<bool>("Around", "Ar", "Weld all around", Access.Item, false, optional: true);
        }

        protected override TSM.Weld Build(SolveAccess da, TSM.Weld existing)
        {
            var w = existing ?? new TSM.Weld();
            w.MainObject = da.Get<TSM.ModelObject>(0);
            w.SecondaryObject = da.Get<TSM.ModelObject>(1);
            w.SizeAbove = da.Get<double>(2);
            w.TypeAbove = da.Get<TSM.BaseWeld.WeldTypeEnum>(3);
            var below = da.GetOrDefault(4, 0.0);
            if (below > 0) { w.SizeBelow = below; w.TypeBelow = w.TypeAbove; }
            w.ShopWeld = da.GetOrDefault(5, true);
            w.AroundWeld = da.GetOrDefault(6, false);
            return w;
        }
    }

    internal static class ComponentAttributes
    {
        public static void Apply(SolveAccess da, TSM.BaseComponent c, int fileIdx, int namesIdx, int valuesIdx)
        {
            if (da.TryGet<string>(fileIdx, out var file) && !string.IsNullOrWhiteSpace(file))
                if (!c.LoadAttributesFromFile(file)) da.Warn($"Attribute file '{file}' not found.");
            var names = da.GetList<string>(namesIdx);
            var values = da.GetRawList(valuesIdx);
            for (int i = 0; i < names.Count && values.Count > 0; i++)
            {
                var v = values[Math.Min(i, values.Count - 1)];
                switch (v)
                {
                    case int iv: c.SetAttribute(names[i], iv); break;
                    case double dv: c.SetAttribute(names[i], dv); break;
                    case bool bv: c.SetAttribute(names[i], bv ? 1 : 0); break;
                    default: c.SetAttribute(names[i], DisplayFormatter.Format(v)); break;
                }
            }
        }
    }

    [Node("tekla.model.component", "Component", "Tekla Model", "Connections", Description = "Inserts a custom/system component with input objects and/or points.", Keywords = "custom component plugin macro")]
    public sealed class ComponentNode : TeklaBakeNode<TSM.Component>
    {
        protected override void DefineInputs()
        {
            AddInput<string>("Name", "N", "Component name (e.g. a custom component name)");
            AddInput<int>("Number", "No", "Component number (-1 for custom/plugin components)", Access.Item, -1);
            AddInput<TSM.ModelObject>("Input Objects", "O", "Input objects in picking order", Access.List, null, optional: true);
            AddInput<Point3>("Input Points", "P", "Input points in picking order", Access.List, null, optional: true);
            AddInput<string>("Attribute File", "AF", "Saved attribute set to load", Access.Item, "standard", optional: true);
            AddInput<string>("Attribute Names", "AN", "Attribute names to set", Access.List, null, optional: true);
            AddInput<object>("Attribute Values", "AV", "Attribute values (number or text)", Access.List, null, optional: true);
        }

        protected override TSM.Component Build(SolveAccess da, TSM.Component existing)
        {
            var c = existing ?? new TSM.Component();
            c.Name = da.Get<string>(0);
            c.Number = da.Get<int>(1);
            var input = new TSM.ComponentInput();
            foreach (var o in da.GetList<TSM.ModelObject>(2).Where(o => o != null)) input.AddInputObject(o);
            var pts = da.GetList<Point3>(3);
            if (pts.Count == 1) input.AddOneInputPosition(TeklaLibrary.P(pts[0]));
            else if (pts.Count == 2) input.AddTwoInputPositions(TeklaLibrary.P(pts[0]), TeklaLibrary.P(pts[1]));
            else if (pts.Count > 2)
            {
                var pl = new TSM.Polygon();
                foreach (var p in pts) pl.Points.Add(TeklaLibrary.P(p));
                input.AddInputPolygon(pl);
            }
            c.SetComponentInput(input);
            ComponentAttributes.Apply(da, c, 4, 5, 6);
            return c;
        }
    }

    [Node("tekla.model.connection", "Connection", "Tekla Model", "Connections", Description = "Inserts a connection (system or custom) between a primary and secondary parts.", Keywords = "joint end plate base plate component")]
    public sealed class ConnectionNode : TeklaBakeNode<TSM.Connection>
    {
        protected override void DefineInputs()
        {
            AddInput<string>("Name", "N", "Connection name, e.g. 'End plate' or custom name", Access.Item, null, optional: true);
            AddInput<int>("Number", "No", "Connection number (e.g. 144 End plate, 1004 Base plate; -1 for custom)", Access.Item, 144);
            AddInput<TSM.ModelObject>("Primary", "Pr", "Primary part");
            AddInput<TSM.ModelObject>("Secondaries", "Sec", "Secondary parts", Access.List, null, optional: true);
            AddInput<string>("Attribute File", "AF", "Saved attribute set to load", Access.Item, "standard", optional: true);
            AddInput<string>("Attribute Names", "AN", "Attribute names to set", Access.List, null, optional: true);
            AddInput<object>("Attribute Values", "AV", "Attribute values (number or text)", Access.List, null, optional: true);
            AddInput<Vector3>("Up Direction", "Up", "Up vector of the connection", Access.Item, null, optional: true);
        }

        protected override TSM.Connection Build(SolveAccess da, TSM.Connection existing)
        {
            var c = existing ?? new TSM.Connection();
            if (da.TryGet<string>(0, out var name) && name != null) c.Name = name;
            c.Number = da.Get<int>(1);
            c.SetPrimaryObject(da.Get<TSM.ModelObject>(2));
            var sec = da.GetList<TSM.ModelObject>(3).Where(o => o != null).ToList();
            if (sec.Count == 1) c.SetSecondaryObject(sec[0]);
            else if (sec.Count > 1) c.SetSecondaryObjects(new ArrayList(sec));
            if (da.TryGet<Vector3>(7, out var up)) c.UpVector = TeklaLibrary.V(up);
            ComponentAttributes.Apply(da, c, 4, 5, 6);
            return c;
        }
    }

    [Node("tekla.model.fitting", "Fitting", "Tekla Model", "Cuts", Description = "Fits a part end to a plane.", Keywords = "cut end trim")]
    public sealed class FittingNode : TeklaBakeNode<TSM.Fitting>
    {
        protected override void DefineInputs()
        {
            AddInput<TSM.Part>("Part", "P", "Part to fit");
            AddInput<Plane3>("Plane", "Pl", "Fitting plane (origin + axes in the plane)");
        }

        protected override TSM.Fitting Build(SolveAccess da, TSM.Fitting existing)
        {
            var f = existing ?? new TSM.Fitting();
            var pl = da.Get<Plane3>(1);
            f.Father = da.Get<TSM.Part>(0);
            f.Plane = new TSM.Plane { Origin = TeklaLibrary.P(pl.Origin), AxisX = TeklaLibrary.V(pl.XAxis), AxisY = TeklaLibrary.V(pl.YAxis) };
            return f;
        }
    }

    [Node("tekla.model.cutplane", "Cut Plane", "Tekla Model", "Cuts", Description = "Cuts a part with a plane (removes the side the plane normal points to).", Keywords = "cut trim plane")]
    public sealed class CutPlaneNode : TeklaBakeNode<TSM.CutPlane>
    {
        protected override void DefineInputs()
        {
            AddInput<TSM.Part>("Part", "P", "Part to cut");
            AddInput<Plane3>("Plane", "Pl", "Cutting plane");
        }

        protected override TSM.CutPlane Build(SolveAccess da, TSM.CutPlane existing)
        {
            var c = existing ?? new TSM.CutPlane();
            var pl = da.Get<Plane3>(1);
            c.Father = da.Get<TSM.Part>(0);
            c.Plane = new TSM.Plane { Origin = TeklaLibrary.P(pl.Origin), AxisX = TeklaLibrary.V(pl.XAxis), AxisY = TeklaLibrary.V(pl.YAxis) };
            return c;
        }
    }

    [Node("tekla.model.partcut", "Part Cut", "Tekla Model", "Cuts", Description = "Cuts a part with the shape of another part (the cutter becomes a cut body).", Keywords = "boolean cut void opening hole")]
    public sealed class PartCutNode : TeklaBakeNode<TSM.BooleanPart>
    {
        protected override string OutputName => "Cut";
        protected override void DefineInputs()
        {
            AddInput<TSM.Part>("Part", "P", "Part to cut");
            AddInput<TSM.Part>("Cutter", "C", "Cutting part (e.g. from a Beam/Plate node)");
            AddInput<bool>("Delete Cutter", "D", "Delete the cutter part after cutting", Access.Item, false, optional: true);
        }

        protected override TSM.BooleanPart Build(SolveAccess da, TSM.BooleanPart existing)
        {
            var cutter = da.Get<TSM.Part>(1);
            cutter.Class = TSM.BooleanPart.BooleanOperativeClassName;
            cutter.Modify();
            // operative part changes -> always rebuild
            existing?.Delete();
            var b = new TSM.BooleanPart { Father = da.Get<TSM.Part>(0), Type = TSM.BooleanPart.BooleanTypeEnum.BOOLEAN_CUT };
            b.SetOperativePart(cutter);
            return b;
        }

        protected override void AfterWrite(SolveAccess da, TSM.BooleanPart obj)
        {
            if (da.GetOrDefault(2, false)) da.Get<TSM.Part>(1).Delete();
        }
    }

    [Node("tekla.model.grid", "Grid", "Tekla Model", "Reference", Description = "Creates/updates a grid. Coordinates in Tekla syntax: '0 4*6000'.", Keywords = "axes grid lines levels")]
    public sealed class GridNode : TeklaBakeNode<TSM.Grid>
    {
        protected override void DefineInputs()
        {
            AddInput<string>("Coordinates X", "X", "X coordinates", Access.Item, "0 4*6000");
            AddInput<string>("Coordinates Y", "Y", "Y coordinates", Access.Item, "0 2*6000");
            AddInput<string>("Coordinates Z", "Z", "Z levels", Access.Item, "0 4000");
            AddInput<string>("Labels X", "LX", "Labels in X", Access.Item, "1 2 3 4 5");
            AddInput<string>("Labels Y", "LY", "Labels in Y", Access.Item, "A B C");
            AddInput<string>("Labels Z", "LZ", "Labels in Z", Access.Item, "+0 +4000");
            AddInput<Point3>("Origin", "O", "Grid origin", Access.Item, Point3.Origin);
        }

        protected override TSM.Grid Build(SolveAccess da, TSM.Grid existing)
        {
            var g = existing ?? new TSM.Grid();
            g.CoordinateX = da.Get<string>(0);
            g.CoordinateY = da.Get<string>(1);
            g.CoordinateZ = da.Get<string>(2);
            g.LabelX = da.GetOrDefault(3, "");
            g.LabelY = da.GetOrDefault(4, "");
            g.LabelZ = da.GetOrDefault(5, "");
            g.Origin = TeklaLibrary.P(da.Get<Point3>(6));
            return g;
        }
    }
}
