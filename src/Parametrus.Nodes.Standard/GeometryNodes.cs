// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using Parametrus.Core.Data;
using Parametrus.Core.Geometry;
using Parametrus.Core.Graph;

namespace Parametrus.Nodes.Standard
{
    internal static class Xform
    {
        public static object Move(object g, Vector3 v)
        {
            switch (g)
            {
                case Point3 p: return p + v;
                case Line3 l: return new Line3(l.Start + v, l.End + v);
                case Polyline3 pl: return new Polyline3(pl.Points.Select(p => p + v));
                case Plane3 pn: return new Plane3(pn.Origin + v, pn.XAxis, pn.YAxis);
                case Vector3 vec: return vec;
            }
            throw new InvalidOperationException($"Cannot move {ValueConverter.Describe(g)}.");
        }

        public static Point3 Rotate(Point3 p, Point3 c, Vector3 axis, double a) => c + (p - c).Rotate(a, axis);

        public static object Rotate(object g, Point3 c, Vector3 axis, double a)
        {
            switch (g)
            {
                case Point3 p: return Rotate(p, c, axis, a);
                case Line3 l: return new Line3(Rotate(l.Start, c, axis, a), Rotate(l.End, c, axis, a));
                case Polyline3 pl: return new Polyline3(pl.Points.Select(p => Rotate(p, c, axis, a)));
                case Plane3 pn: return new Plane3(Rotate(pn.Origin, c, axis, a), pn.XAxis.Rotate(a, axis), pn.YAxis.Rotate(a, axis));
                case Vector3 v: return v.Rotate(a, axis);
            }
            throw new InvalidOperationException($"Cannot rotate {ValueConverter.Describe(g)}.");
        }
    }

    [Node("std.geo.pointxyz", "Point XYZ", "Geometry", "Point", Description = "Point from X, Y, Z coordinates.", Keywords = "xyz create")]
    public sealed class ConstructPointNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<double>("X", "X", "X coordinate", Access.Item, 0.0);
            AddInput<double>("Y", "Y", "Y coordinate", Access.Item, 0.0);
            AddInput<double>("Z", "Z", "Z coordinate", Access.Item, 0.0);
            AddOutput<Point3>("Point", "P", "Point");
        }
        protected override void Solve(SolveAccess da) => da.Set(0, new Point3(da.Get<double>(0), da.Get<double>(1), da.Get<double>(2)));
    }

    [Node("std.geo.pointcoords", "Point Coordinates", "Geometry", "Point", Description = "X, Y, Z of a point.", Keywords = "coordinates xyz")]
    public sealed class DeconstructPointNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Point3>("Point", "P", "Point");
            AddOutput<double>("X", "X", "X");
            AddOutput<double>("Y", "Y", "Y");
            AddOutput<double>("Z", "Z", "Z");
        }
        protected override void Solve(SolveAccess da)
        {
            var p = da.Get<Point3>(0);
            da.Set(0, p.X); da.Set(1, p.Y); da.Set(2, p.Z);
        }
    }

    [Node("std.geo.vectorxyz", "Vector XYZ", "Geometry", "Vector", Description = "Vector from X, Y, Z.", Keywords = "direction xyz")]
    public sealed class ConstructVectorNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<double>("X", "X", "X component", Access.Item, 0.0);
            AddInput<double>("Y", "Y", "Y component", Access.Item, 0.0);
            AddInput<double>("Z", "Z", "Z component", Access.Item, 1.0);
            AddOutput<Vector3>("Vector", "V", "Vector");
            AddOutput<double>("Length", "L", "Vector length");
        }
        protected override void Solve(SolveAccess da)
        {
            var v = new Vector3(da.Get<double>(0), da.Get<double>(1), da.Get<double>(2));
            da.Set(0, v); da.Set(1, v.Length);
        }
    }

    [Node("std.geo.vectorbetween", "Vector Between Points", "Geometry", "Vector", Description = "Vector from A to B.", Keywords = "direction difference")]
    public sealed class Vector2PtNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Point3>("A", "A", "Start point");
            AddInput<Point3>("B", "B", "End point");
            AddInput<bool>("Unitize", "U", "Make unit length", Access.Item, false);
            AddOutput<Vector3>("Vector", "V", "Vector");
            AddOutput<double>("Length", "L", "Distance");
        }
        protected override void Solve(SolveAccess da)
        {
            var v = da.Get<Point3>(1) - da.Get<Point3>(0);
            da.Set(1, v.Length);
            da.Set(0, da.GetOrDefault(2, false) ? v.Unitize() : v);
        }
    }

    [Node("std.geo.vectorops", "Vector Operations", "Geometry", "Vector", Description = "Unit vector, length, dot and cross product, angle.", Keywords = "dot cross angle unitize amplitude")]
    public sealed class VectorOpsNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Vector3>("A", "A", "Vector A");
            AddInput<Vector3>("B", "B", "Vector B", Access.Item, new Vector3(1, 0, 0));
            AddOutput<Vector3>("Unit A", "U", "A with length 1");
            AddOutput<double>("Length A", "L", "|A|");
            AddOutput<double>("Dot", "D", "A·B");
            AddOutput<Vector3>("Cross", "X", "A×B");
            AddOutput<double>("Angle", "α", "Angle between A and B in degrees");
        }
        protected override void Solve(SolveAccess da)
        {
            var a = da.Get<Vector3>(0); var b = da.Get<Vector3>(1);
            da.Set(0, a.Unitize()); da.Set(1, a.Length); da.Set(2, Vector3.Dot(a, b)); da.Set(3, Vector3.Cross(a, b));
            da.Set(4, Vector3.Angle(a, b) * 180 / Math.PI);
        }
    }

    [Node("std.geo.scalevector", "Scale Vector", "Geometry", "Vector", Description = "Sets the length of a vector.", Keywords = "length resize magnitude")]
    public sealed class ScaleVectorNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Vector3>("Vector", "V", "Vector");
            AddInput<double>("Length", "L", "New length", Access.Item, 1.0);
            AddOutput<Vector3>("Vector", "V", "Scaled vector");
        }
        protected override void Solve(SolveAccess da) => da.Set(0, da.Get<Vector3>(0).Unitize() * da.Get<double>(1));
    }

    [Node("std.geo.distance", "Distance", "Geometry", "Point", Description = "Distance between two points.", Keywords = "length measure")]
    public sealed class DistanceNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Point3>("A", "A", "Point A");
            AddInput<Point3>("B", "B", "Point B");
            AddOutput<double>("Distance", "D", "Distance");
        }
        protected override void Solve(SolveAccess da) => da.Set(0, da.Get<Point3>(0).DistanceTo(da.Get<Point3>(1)));
    }

    [Node("std.geo.move", "Move", "Geometry", "Transform", Description = "Moves points, lines, polylines or planes by a vector.", Keywords = "translate offset")]
    public sealed class MoveNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("Geometry", "G", "Geometry");
            AddInput<Vector3>("Motion", "T", "Translation vector", Access.Item, new Vector3(0, 0, 1000));
            AddOutput<object>("Geometry", "G", "Moved geometry");
        }
        protected override void Solve(SolveAccess da)
        {
            var g = da.GetRaw(0);
            if (g is string s && Point3.TryParse(s, out var p)) g = p;
            da.Set(0, Xform.Move(g, da.Get<Vector3>(1)));
        }
    }

    [Node("std.geo.rotate", "Rotate", "Geometry", "Transform", Description = "Rotates geometry around an axis through a center point (angle in degrees).", Keywords = "turn spin")]
    public sealed class RotateNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("Geometry", "G", "Geometry");
            AddInput<double>("Angle", "A", "Angle in degrees", Access.Item, 90.0);
            AddInput<Vector3>("Axis", "X", "Rotation axis", Access.Item, Vector3.ZAxis);
            AddInput<Point3>("Center", "C", "Rotation center", Access.Item, Point3.Origin);
            AddOutput<object>("Geometry", "G", "Rotated geometry");
        }
        protected override void Solve(SolveAccess da)
        {
            da.Set(0, Xform.Rotate(da.GetRaw(0), da.Get<Point3>(3), da.Get<Vector3>(2), da.Get<double>(1) * Math.PI / 180));
        }
    }

    [Node("std.geo.line", "Line", "Geometry", "Curve", Description = "Line between two points.", Keywords = "segment 2pt")]
    public sealed class LineNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Point3>("Start", "A", "Start point", Access.Item, Point3.Origin);
            AddInput<Point3>("End", "B", "End point", Access.Item, new Point3(1000, 0, 0));
            AddOutput<Line3>("Line", "L", "Line");
        }
        protected override void Solve(SolveAccess da) => da.Set(0, new Line3(da.Get<Point3>(0), da.Get<Point3>(1)));
    }

    [Node("std.geo.linedir", "Line By Direction", "Geometry", "Curve", Description = "Line from start, direction and length.", Keywords = "direction length")]
    public sealed class LineSdlNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Point3>("Start", "S", "Start point", Access.Item, Point3.Origin);
            AddInput<Vector3>("Direction", "D", "Direction", Access.Item, Vector3.XAxis);
            AddInput<double>("Length", "L", "Length", Access.Item, 1000.0);
            AddOutput<Line3>("Line", "L", "Line");
        }
        protected override void Solve(SolveAccess da)
        {
            var s = da.Get<Point3>(0);
            da.Set(0, new Line3(s, s + da.Get<Vector3>(1).Unitize() * da.Get<double>(2)));
        }
    }

    [Node("std.geo.lineprops", "Line Properties", "Geometry", "Curve", Description = "Start, end, direction, length and midpoint of a line.", Keywords = "endpoints")]
    public sealed class DeconstructLineNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Line3>("Line", "L", "Line");
            AddOutput<Point3>("Start", "S", "Start point");
            AddOutput<Point3>("End", "E", "End point");
            AddOutput<Vector3>("Direction", "D", "End - Start");
            AddOutput<double>("Length", "L", "Length");
            AddOutput<Point3>("Mid", "M", "Mid point");
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.Get<Line3>(0);
            da.Set(0, l.Start); da.Set(1, l.End); da.Set(2, l.Direction); da.Set(3, l.Length); da.Set(4, l.MidPoint);
        }
    }

    [Node("std.geo.dividecount", "Divide Into Segments", "Geometry", "Curve", Description = "Points dividing a line or polyline into N equal segments.", Keywords = "split points segments")]
    public sealed class DivideLineNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("Curve", "C", "Line or polyline");
            AddInput<int>("Count", "N", "Number of segments", Access.Item, 4);
            AddOutput<Point3>("Points", "P", "Division points", Access.List);
            AddOutput<double>("Parameters", "t", "Normalized parameters", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var c = da.GetRaw(0); var n = da.Get<int>(1);
            if (n < 1) throw new SkipIterationException("Count must be >= 1.");
            var ts = Enumerable.Range(0, n + 1).Select(i => (double)i / n).ToList();
            if (c is Line3 l) da.SetList(0, ts.Select(l.PointAt));
            else if (c is Polyline3 pl) da.SetList(0, ts.Select(t => PolyPoint(pl, t)));
            else throw new SkipIterationException("Curve must be a line or polyline.");
            da.SetList(1, ts);
        }

        internal static Point3 PolyPoint(Polyline3 pl, double t)
        {
            var total = pl.Length; var target = total * t; double acc = 0;
            foreach (var s in pl.Segments())
            {
                if (acc + s.Length >= target - 1e-12) return s.PointAt(s.Length < 1e-12 ? 0 : (target - acc) / s.Length);
                acc += s.Length;
            }
            return pl.Points[pl.Points.Count - 1];
        }
    }

    [Node("std.geo.divideLength", "Divide By Length", "Geometry", "Curve", Description = "Points along a line at a fixed spacing (remainder at the end).", Keywords = "spacing distance measure")]
    public sealed class DivideByLengthNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Line3>("Line", "L", "Line");
            AddInput<double>("Spacing", "S", "Distance between points", Access.Item, 500.0);
            AddInput<bool>("Include End", "E", "Add the end point", Access.Item, true);
            AddOutput<Point3>("Points", "P", "Points", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.Get<Line3>(0); var s = da.Get<double>(1);
            if (s <= 0) throw new SkipIterationException("Spacing must be positive.");
            var pts = new List<Point3>();
            for (double d = 0; d <= l.Length + 1e-9; d += s) pts.Add(l.PointAt(d / l.Length));
            if (da.GetOrDefault(2, true) && pts[pts.Count - 1].DistanceTo(l.End) > 1e-6) pts.Add(l.End);
            da.SetList(0, pts);
        }
    }

    [Node("std.geo.pointonline", "Point On Line", "Geometry", "Curve", Description = "Point at a normalized parameter (0..1) or at a distance from the start.", Keywords = "point at parameter")]
    public sealed class EvaluateLineNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Line3>("Line", "L", "Line");
            AddInput<double>("Parameter", "t", "Parameter", Access.Item, 0.5);
            AddInput<bool>("By Length", "D", "Interpret parameter as distance", Access.Item, false);
            AddOutput<Point3>("Point", "P", "Point");
            AddOutput<Vector3>("Tangent", "T", "Unit direction");
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.Get<Line3>(0); var t = da.Get<double>(1);
            if (da.GetOrDefault(2, false)) t = l.Length < 1e-12 ? 0 : t / l.Length;
            da.Set(0, l.PointAt(t)); da.Set(1, l.Direction.Unitize());
        }
    }

    [Node("std.geo.closestpoint", "Closest Point On Line", "Geometry", "Curve", Description = "Closest point on a line segment.", Keywords = "project nearest")]
    public sealed class ClosestPointOnLineNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Point3>("Point", "P", "Point");
            AddInput<Line3>("Line", "L", "Line");
            AddOutput<Point3>("Point", "P", "Closest point");
            AddOutput<double>("Parameter", "t", "Normalized parameter");
            AddOutput<double>("Distance", "D", "Distance");
        }
        protected override void Solve(SolveAccess da)
        {
            var p = da.Get<Point3>(0); var l = da.Get<Line3>(1);
            var cp = l.ClosestPoint(p);
            da.Set(0, cp); da.Set(1, l.ClosestParameter(cp)); da.Set(2, cp.DistanceTo(p));
        }
    }

    [Node("std.geo.lineline", "Line Line Intersection", "Geometry", "Intersect", Description = "Closest points between two (infinite) lines.", Keywords = "intersect crossing")]
    public sealed class LineLineNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Line3>("A", "A", "Line A");
            AddInput<Line3>("B", "B", "Line B");
            AddOutput<Point3>("Point A", "Pa", "Closest point on A");
            AddOutput<Point3>("Point B", "Pb", "Closest point on B");
            AddOutput<double>("Distance", "D", "Distance between the points");
            AddOutput<bool>("Intersect", "X", "Lines intersect (within tolerance) inside both segments");
        }
        protected override void Solve(SolveAccess da)
        {
            var a = da.Get<Line3>(0); var b = da.Get<Line3>(1);
            var d1 = a.Direction; var d2 = b.Direction; var r = a.Start - b.Start;
            double aa = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r), c = Vector3.Dot(d1, r), bb = Vector3.Dot(d1, d2);
            double den = aa * e - bb * bb;
            if (Math.Abs(den) < 1e-12) throw new SkipIterationException("Lines are parallel.", MessageLevel.Remark);
            double s = (bb * f - c * e) / den, t = (aa * f - bb * c) / den;
            var pa = a.PointAt(s); var pb = b.PointAt(t);
            var dist = pa.DistanceTo(pb);
            da.Set(0, pa); da.Set(1, pb); da.Set(2, dist);
            da.Set(3, dist < 1e-3 && s >= -1e-9 && s <= 1 + 1e-9 && t >= -1e-9 && t <= 1 + 1e-9);
        }
    }

    [Node("std.geo.polyline", "Polyline", "Geometry", "Curve", Description = "Polyline through points.", Keywords = "polygon contour path")]
    public sealed class PolylineNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Point3>("Points", "P", "Vertices", Access.List);
            AddInput<bool>("Closed", "C", "Close the polyline", Access.Item, false);
            AddOutput<Polyline3>("Polyline", "PL", "Polyline");
            AddOutput<double>("Length", "L", "Length");
        }
        protected override void Solve(SolveAccess da)
        {
            var pts = da.GetList<Point3>(0);
            if (pts.Count < 2) throw new SkipIterationException("At least 2 points required.");
            if (da.GetOrDefault(1, false) && !pts[0].EpsilonEquals(pts[pts.Count - 1])) pts.Add(pts[0]);
            var pl = new Polyline3(pts);
            da.Set(0, pl); da.Set(1, pl.Length);
        }
    }

    [Node("std.geo.polylineparts", "Polyline Parts", "Geometry", "Curve", Description = "Vertices and segments of a polyline.", Keywords = "vertices segments")]
    public sealed class ExplodePolylineNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Polyline3>("Polyline", "PL", "Polyline");
            AddOutput<Point3>("Vertices", "V", "Vertices", Access.List);
            AddOutput<Line3>("Segments", "S", "Segments", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var pl = da.Get<Polyline3>(0);
            da.SetList(0, pl.Points); da.SetList(1, pl.Segments());
        }
    }

    [Node("std.geo.planeaxes", "Plane From Axes", "Geometry", "Plane", Description = "Plane from origin, X and Y axis.", Keywords = "coordinate system cs")]
    public sealed class ConstructPlaneNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Point3>("Origin", "O", "Origin", Access.Item, Point3.Origin);
            AddInput<Vector3>("X Axis", "X", "X direction", Access.Item, Vector3.XAxis);
            AddInput<Vector3>("Y Axis", "Y", "Y direction (orthogonalized)", Access.Item, Vector3.YAxis);
            AddOutput<Plane3>("Plane", "P", "Plane");
        }
        protected override void Solve(SolveAccess da) => da.Set(0, new Plane3(da.Get<Point3>(0), da.Get<Vector3>(1), da.Get<Vector3>(2)));
    }

    public enum WorldPlane { XY, XZ, YZ }

    [Node("std.geo.worldplane", "World Plane", "Geometry", "Plane", Description = "World XY, XZ or YZ plane at an origin.", Keywords = "xy xz yz")]
    public sealed class WorldPlaneNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<WorldPlane>("Type", "T", "XY, XZ, YZ", Access.Item, "XY");
            AddInput<Point3>("Origin", "O", "Origin", Access.Item, Point3.Origin);
            AddOutput<Plane3>("Plane", "P", "Plane");
        }
        protected override void Solve(SolveAccess da)
        {
            var o = da.Get<Point3>(1);
            switch (da.GetOrDefault(0, WorldPlane.XY))
            {
                case WorldPlane.XZ: da.Set(0, new Plane3(o, Vector3.XAxis, Vector3.ZAxis)); break;
                case WorldPlane.YZ: da.Set(0, new Plane3(o, Vector3.YAxis, Vector3.ZAxis)); break;
                default: da.Set(0, new Plane3(o, Vector3.XAxis, Vector3.YAxis)); break;
            }
        }
    }

    [Node("std.geo.planeprops", "Plane Properties", "Geometry", "Plane", Description = "Origin and axes of a plane.", Keywords = "axes")]
    public sealed class DeconstructPlaneNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Plane3>("Plane", "P", "Plane");
            AddOutput<Point3>("Origin", "O", "Origin");
            AddOutput<Vector3>("X Axis", "X", "X axis");
            AddOutput<Vector3>("Y Axis", "Y", "Y axis");
            AddOutput<Vector3>("Z Axis", "Z", "Normal");
        }
        protected override void Solve(SolveAccess da)
        {
            var p = da.Get<Plane3>(0);
            da.Set(0, p.Origin); da.Set(1, p.XAxis); da.Set(2, p.YAxis); da.Set(3, p.ZAxis);
        }
    }

    [Node("std.geo.planepoint", "Point In Plane", "Geometry", "Plane", Description = "Converts local plane coordinates (u, v, w) to a world point and back.", Keywords = "local global coordinates transform")]
    public sealed class PointInPlaneNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Plane3>("Plane", "P", "Plane", Access.Item, Plane3.WorldXY);
            AddInput<Point3>("Local", "L", "Local coordinates (u, v, w)");
            AddOutput<Point3>("World", "W", "World point");
        }
        protected override void Solve(SolveAccess da)
        {
            var p = da.Get<Plane3>(0); var l = da.Get<Point3>(1);
            da.Set(0, p.PointAt(l.X, l.Y, l.Z));
        }
    }

    [Node("std.geo.grid", "Point Grid", "Geometry", "Point", Description = "Rectangular grid of points in a plane, one branch per column.", Keywords = "array matrix raster")]
    public sealed class PointGridNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Plane3>("Plane", "P", "Base plane", Access.Item, Plane3.WorldXY);
            AddInput<double>("Spacing X", "Sx", "Spacing in X (list = individual spacings)", Access.List, 6000.0);
            AddInput<double>("Spacing Y", "Sy", "Spacing in Y (list = individual spacings)", Access.List, 6000.0);
            AddInput<int>("Count X", "Nx", "Number of bays in X (ignored when Sx is a list)", Access.Item, 3);
            AddInput<int>("Count Y", "Ny", "Number of bays in Y (ignored when Sy is a list)", Access.Item, 2);
            AddOutput<Point3>("Points", "P", "Grid points", Access.Tree);
        }

        private static List<double> Coords(List<double> spacing, int count)
        {
            var s = spacing.Count == 1 ? Enumerable.Repeat(spacing[0], Math.Max(0, count)).ToList() : spacing;
            var res = new List<double> { 0 };
            foreach (var d in s) res.Add(res[res.Count - 1] + d);
            return res;
        }

        protected override void Solve(SolveAccess da)
        {
            var pl = da.Get<Plane3>(0);
            var xs = Coords(da.GetList<double>(1), da.Get<int>(3));
            var ys = Coords(da.GetList<double>(2), da.Get<int>(4));
            var t = new DataTree();
            for (int i = 0; i < xs.Count; i++)
                foreach (var y in ys) t.Add(pl.PointAt(xs[i], y), new DataPath(i));
            da.SetTree(0, t);
        }
    }

    [Node("std.geo.bounds", "Bounding Box", "Geometry", "Point", Description = "Axis aligned bounds and center of points.", Keywords = "extents min max center")]
    public sealed class BoundingBoxNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Point3>("Points", "P", "Points", Access.List);
            AddOutput<Point3>("Min", "Min", "Minimum corner");
            AddOutput<Point3>("Max", "Max", "Maximum corner");
            AddOutput<Point3>("Center", "C", "Center of the box");
            AddOutput<Point3>("Average", "A", "Average of the points");
        }
        protected override void Solve(SolveAccess da)
        {
            var p = da.GetList<Point3>(0);
            if (p.Count == 0) return;
            var min = new Point3(p.Min(q => q.X), p.Min(q => q.Y), p.Min(q => q.Z));
            var max = new Point3(p.Max(q => q.X), p.Max(q => q.Y), p.Max(q => q.Z));
            da.Set(0, min); da.Set(1, max); da.Set(2, Point3.Lerp(min, max, 0.5)); da.Set(3, Point3.Average(p));
        }
    }

    [Node("std.geo.sortalong", "Sort Points Along", "Geometry", "Point", Description = "Sorts points by their projection on a direction.", Keywords = "order sort direction")]
    public sealed class SortPointsAlongNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Point3>("Points", "P", "Points", Access.List);
            AddInput<Vector3>("Direction", "D", "Sort direction", Access.Item, Vector3.XAxis);
            AddOutput<Point3>("Points", "P", "Sorted points", Access.List);
            AddOutput<int>("Indices", "I", "Original indices", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var p = da.GetList<Point3>(0); var d = da.Get<Vector3>(1);
            var idx = Enumerable.Range(0, p.Count).OrderBy(i => Vector3.Dot(p[i] - Point3.Origin, d)).ToList();
            da.SetList(0, idx.Select(i => p[i])); da.SetList(1, idx);
        }
    }

    [Node("std.geo.uniquepoints", "Remove Duplicate Points", "Geometry", "Point", Description = "Removes points closer than a tolerance.", Keywords = "unique merge weld")]
    public sealed class UniquePointsNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Point3>("Points", "P", "Points", Access.List);
            AddInput<double>("Tolerance", "T", "Distance tolerance", Access.Item, 1.0);
            AddOutput<Point3>("Points", "P", "Unique points", Access.List);
            AddOutput<int>("Indices", "I", "Index of the kept point for each input", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var p = da.GetList<Point3>(0); var t = da.Get<double>(1);
            var res = new List<Point3>(); var map = new List<int>();
            foreach (var q in p)
            {
                var i = res.FindIndex(r => r.DistanceTo(q) <= t);
                if (i < 0) { i = res.Count; res.Add(q); }
                map.Add(i);
            }
            da.SetList(0, res); da.SetList(1, map);
        }
    }
}
