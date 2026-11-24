using System;
using System.Linq;
using System.Text.Json.Nodes;
using Nodus.Core.Geometry;
using Nodus.Core.Graph;
using static Nodus.FreeCAD.FreeCadContext;

namespace Nodus.FreeCAD
{
    internal static class MemberInputs
    {
        public static void Define(Node n, Func<Type, string, string, string, Access, object, bool, InputPort> add, string profile)
        {
            add(typeof(string), "Profile", "Pr", "Catalogue profile (HEA200, IPE300, UPN200, ...) or parametric: R200x100, PL20*200, RHS200x100x8, CHS114.3x6, D60", Access.Item, profile, false);
            add(typeof(string), "Material", "Mat", "Material name (created in FreeCAD if missing)", Access.Item, "S355", true);
            add(typeof(double), "Rotation", "Rot", "Rotation of the profile around the member axis in degrees", Access.Item, 0.0, true);
            add(typeof(string), "Label", "L", "Label in the FreeCAD tree (empty = type and profile)", Access.Item, null, true);
        }

        public static void Apply(SolveAccess da, JsonObject a)
        {
            a["profile"] = da.Get<string>("Profile");
            if (da.TryGet<string>("Material", out var m) && !string.IsNullOrWhiteSpace(m)) a["material"] = m;
            a["rotation"] = da.GetOrDefault("Rotation", 0.0);
            if (da.TryGet<string>("Label", out var l) && !string.IsNullOrWhiteSpace(l)) a["label"] = l;
        }
    }

    [Node("freecad.bim.beam", "Beam", "FreeCAD", "BIM", Description = "Creates/updates a BIM beam (Arch Structure with profile) between two points.", Keywords = "part steel profile member structure create arch")]
    public sealed class FcBeamNode : FreeCadBakeNode
    {
        protected override string Command => "beam";
        protected override string OutputName => "Beam";
        protected override void DefineInputs()
        {
            AddInput<Point3>("Start", "S", "Start point");
            AddInput<Point3>("End", "E", "End point");
            MemberInputs.Define(this, AddInput, "HEA200");
        }

        protected override object PreviewOf(SolveAccess da) => da.TryGet<Point3>(0, out var a) && da.TryGet<Point3>(1, out var b) ? new Line3(a, b) : null;

        protected override JsonObject BuildArgs(SolveAccess da)
        {
            var a = new JsonObject { ["start"] = J(da.Get<Point3>(0)), ["end"] = J(da.Get<Point3>(1)) };
            MemberInputs.Apply(da, a);
            return a;
        }
    }

    [Node("freecad.bim.column", "Column", "FreeCAD", "BIM", Description = "Creates/updates a BIM column from a base point and height.", Keywords = "part steel post vertical structure create arch")]
    public sealed class FcColumnNode : FreeCadBakeNode
    {
        protected override string Command => "column";
        protected override string OutputName => "Column";
        protected override void DefineInputs()
        {
            AddInput<Point3>("Base", "B", "Base point");
            AddInput<double>("Height", "H", "Column height (along global Z)", Access.Item, 3000.0);
            MemberInputs.Define(this, AddInput, "HEB300");
        }

        protected override object PreviewOf(SolveAccess da) =>
            da.TryGet<Point3>(0, out var p) ? new Line3(p, new Point3(p.X, p.Y, p.Z + da.GetOrDefault(1, 3000.0))) : null;

        protected override JsonObject BuildArgs(SolveAccess da)
        {
            var p = da.Get<Point3>(0);
            var h = da.Get<double>(1);
            if (Math.Abs(h) < 1e-9) throw new SkipIterationException("Height is 0.");
            var a = new JsonObject { ["start"] = J(p), ["end"] = J(new Point3(p.X, p.Y, p.Z + h)) };
            MemberInputs.Apply(da, a);
            return a;
        }
    }

    [Node("freecad.bim.plate", "Plate", "FreeCAD", "BIM", Description = "Creates/updates a BIM plate (Arch Structure) from a closed outline and a thickness.", Keywords = "contour plate slab sheet structure create arch")]
    public sealed class FcPlateNode : FreeCadBakeNode
    {
        protected override string Command => "plate";
        protected override string OutputName => "Plate";
        protected override void DefineInputs()
        {
            AddInput<Point3>("Points", "P", "Outline points (planar, at least 3)", Access.List);
            AddInput<double>("Thickness", "T", "Plate thickness", Access.Item, 20.0);
            AddInput<bool>("Flip", "F", "Extrude to the other side", Access.Item, false, optional: true);
            AddInput<string>("Material", "Mat", "Material name", Access.Item, "S355", optional: true);
            AddInput<string>("Label", "L", "Label in the FreeCAD tree", Access.Item, null, optional: true);
        }

        protected override object PreviewOf(SolveAccess da)
        {
            var pts = da.GetList<Point3>(0);
            return pts.Count > 2 ? new Polyline3(pts.Concat(new[] { pts[0] })) : null;
        }

        protected override JsonObject BuildArgs(SolveAccess da)
        {
            var pts = da.GetList<Point3>(0);
            if (pts.Count < 3) throw new SkipIterationException("At least 3 points required.");
            var a = new JsonObject { ["points"] = J(pts), ["thickness"] = da.Get<double>(1), ["flip"] = da.GetOrDefault(2, false) };
            if (da.TryGet<string>(3, out var m) && !string.IsNullOrWhiteSpace(m)) a["material"] = m;
            if (da.TryGet<string>(4, out var l) && !string.IsNullOrWhiteSpace(l)) a["label"] = l;
            return a;
        }
    }

    /// <summary>Part workbench solids (plain OCCT shapes).</summary>
    public abstract class FcSolidNode : FreeCadBakeNode
    {
        protected override string Command => "solid";
        protected abstract string Kind { get; }
        protected abstract void Fill(SolveAccess da, JsonObject a);

        protected override JsonObject BuildArgs(SolveAccess da)
        {
            var a = new JsonObject { ["kind"] = Kind };
            Fill(da, a);
            if (da.TryGet<string>("Label", out var l) && !string.IsNullOrWhiteSpace(l)) a["label"] = l;
            return a;
        }

        protected void AddLabel() => AddInput<string>("Label", "L", "Label in the FreeCAD tree", Access.Item, null, optional: true);
    }

    [Node("freecad.part.box", "Box", "FreeCAD", "Part", Description = "Creates/updates a box; the plane is its corner and orientation.", Keywords = "cuboid block solid primitive")]
    public sealed class FcBoxNode : FcSolidNode
    {
        protected override string Kind => "box";
        protected override string OutputName => "Box";
        protected override void DefineInputs()
        {
            AddInput<Plane3>("Plane", "Pl", "Corner and orientation", Access.Item, Plane3.WorldXY);
            AddInput<double>("X", "X", "Size in plane X", Access.Item, 1000.0);
            AddInput<double>("Y", "Y", "Size in plane Y", Access.Item, 1000.0);
            AddInput<double>("Z", "Z", "Size in plane Z", Access.Item, 1000.0);
            AddLabel();
        }
        protected override void Fill(SolveAccess da, JsonObject a)
        {
            a["plane"] = J(da.Get<Plane3>(0)); a["x"] = da.Get<double>(1); a["y"] = da.Get<double>(2); a["z"] = da.Get<double>(3);
        }
    }

    [Node("freecad.part.cylinder", "Cylinder", "FreeCAD", "Part", Description = "Creates/updates a cylinder standing on the plane.", Keywords = "round rod tube solid primitive")]
    public sealed class FcCylinderNode : FcSolidNode
    {
        protected override string Kind => "cylinder";
        protected override string OutputName => "Cylinder";
        protected override void DefineInputs()
        {
            AddInput<Plane3>("Plane", "Pl", "Centre of the base and orientation (height along plane Z)", Access.Item, Plane3.WorldXY);
            AddInput<double>("Radius", "R", "Radius", Access.Item, 100.0);
            AddInput<double>("Height", "H", "Height", Access.Item, 1000.0);
            AddLabel();
        }
        protected override void Fill(SolveAccess da, JsonObject a)
        {
            a["plane"] = J(da.Get<Plane3>(0)); a["radius"] = da.Get<double>(1); a["height"] = da.Get<double>(2);
        }
    }

    [Node("freecad.part.sphere", "Sphere", "FreeCAD", "Part", Description = "Creates/updates a sphere.", Keywords = "ball solid primitive")]
    public sealed class FcSphereNode : FcSolidNode
    {
        protected override string Kind => "sphere";
        protected override string OutputName => "Sphere";
        protected override void DefineInputs()
        {
            AddInput<Point3>("Center", "C", "Centre", Access.Item, Point3.Origin);
            AddInput<double>("Radius", "R", "Radius", Access.Item, 100.0);
            AddLabel();
        }
        protected override void Fill(SolveAccess da, JsonObject a)
        {
            var c = da.Get<Point3>(0);
            a["plane"] = J(new Plane3(c, Vector3.XAxis, Vector3.YAxis)); a["radius"] = da.Get<double>(1);
        }
    }

    [Node("freecad.part.extrude", "Extrude", "FreeCAD", "Part", Description = "Creates/updates a solid by extruding a closed planar outline along a vector.", Keywords = "extrusion prism pad solid")]
    public sealed class FcExtrudeNode : FcSolidNode
    {
        protected override string Kind => "extrude";
        protected override string OutputName => "Solid";
        protected override void DefineInputs()
        {
            AddInput<Point3>("Points", "P", "Outline points (planar, at least 3)", Access.List);
            AddInput<Vector3>("Direction", "D", "Extrusion vector (direction and length)", Access.Item, new Vector3(0, 0, 1000));
            AddLabel();
        }
        protected override object PreviewOf(SolveAccess da)
        {
            var pts = da.GetList<Point3>(0);
            return pts.Count > 2 ? new Polyline3(pts.Concat(new[] { pts[0] })) : null;
        }
        protected override void Fill(SolveAccess da, JsonObject a)
        {
            var pts = da.GetList<Point3>(0);
            if (pts.Count < 3) throw new SkipIterationException("At least 3 points required.");
            a["points"] = J(pts); a["direction"] = J(da.Get<Vector3>(1));
        }
    }

    [Node("freecad.part.polyline", "Polyline", "FreeCAD", "Part", Description = "Creates/updates a wire through points (e.g. axes, reference lines).", Keywords = "wire line curve axis")]
    public sealed class FcPolylineNode : FcSolidNode
    {
        protected override string Kind => "polyline";
        protected override string OutputName => "Wire";
        protected override void DefineInputs()
        {
            AddInput<Point3>("Points", "P", "Points (at least 2)", Access.List);
            AddLabel();
        }
        protected override object PreviewOf(SolveAccess da) { var p = da.GetList<Point3>(0); return p.Count > 1 ? new Polyline3(p) : null; }
        protected override void Fill(SolveAccess da, JsonObject a)
        {
            var pts = da.GetList<Point3>(0);
            if (pts.Count < 2) throw new SkipIterationException("At least 2 points required.");
            a["points"] = J(pts);
        }
    }

    public enum BooleanOperation { Cut, Fuse, Common }

    [Node("freecad.part.boolean", "Boolean", "FreeCAD", "Part", Description = "Cut, fuse or intersect two FreeCAD objects (parametric Part feature; the inputs are hidden).", Keywords = "difference union intersection subtract cut hole")]
    public sealed class FcBooleanNode : FreeCadBakeNode
    {
        protected override string Command => "boolean";
        protected override string OutputName => "Result";
        protected override void DefineInputs()
        {
            AddInput<FcObject>("A", "A", "Base object");
            AddInput<FcObject>("B", "B", "Tool object");
            AddInput<BooleanOperation>("Operation", "Op", "Cut (A minus B), Fuse, Common", Access.Item, "Cut");
            AddInput<string>("Label", "L", "Label in the FreeCAD tree", Access.Item, null, optional: true);
        }
        protected override JsonObject BuildArgs(SolveAccess da)
        {
            var a = new JsonObject { ["a"] = da.Get<FcObject>(0).Key, ["b"] = da.Get<FcObject>(1).Key, ["op"] = da.GetOrDefault(2, BooleanOperation.Cut).ToString().ToLowerInvariant() };
            if (da.TryGet<string>(3, out var l) && !string.IsNullOrWhiteSpace(l)) a["label"] = l;
            return a;
        }
    }
}
