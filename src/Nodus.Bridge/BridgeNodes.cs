using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using Nodus.Core.Geometry;
using Nodus.Core.Graph;
using static Nodus.Bridge.BridgeJson;

namespace Nodus.Bridge
{
    // Node logic shared by all bridge hosts (FreeCAD, Blender, ...). A host only declares sealed subclasses with
    // its [Node] attribute and binding, e.g. [Node("freecad.bim.beam", ...)] class FcBeamNode : BridgeBeamNode<FcObject, FreeCadBinding> { }.
    // Both Python bridges implement the same commands (beam, column, plate, solid, boolean, list, details, ...).

    internal static class CommonInputs
    {
        public static void Define(Node n, Func<Type, string, string, string, Access, object, bool, InputPort> add, string material)
        {
            add(typeof(string), "Material", "Mat", "Material name (created if missing)", Access.Item, material, true);
            add(typeof(string), "Color", "Col", "Colour as #RRGGBB or R,G,B (0-255)", Access.Item, null, true);
            add(typeof(string), "Label", "L", "Name in the host's object tree (empty = automatic)", Access.Item, null, true);
        }

        public static void Apply(SolveAccess da, JsonObject a)
        {
            if (da.TryGet<string>("Material", out var m) && !string.IsNullOrWhiteSpace(m)) a["material"] = m;
            if (da.TryGet<string>("Color", out var c) && !string.IsNullOrWhiteSpace(c))
            {
                var rgb = ParseColor(c) ?? throw new SkipIterationException($"Colour '{c}' not understood (#RRGGBB or R,G,B).");
                a["color"] = new JsonArray(rgb[0], rgb[1], rgb[2]);
            }
            if (da.TryGet<string>("Label", out var l) && !string.IsNullOrWhiteSpace(l)) a["label"] = l;
        }

        public static int[] ParseColor(string s)
        {
            s = s.Trim();
            if (s.StartsWith("#") && s.Length == 7 && int.TryParse(s.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex))
                return new[] { (hex >> 16) & 255, (hex >> 8) & 255, hex & 255 };
            var parts = s.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 3 && parts.All(p => int.TryParse(p, out _))) return parts.Select(p => Math.Max(0, Math.Min(255, int.Parse(p)))).ToArray();
            return null;
        }
    }

    // ------------------------------------------------------------------ members and plates

    public abstract class BridgeMemberNode<TObj, TB> : BridgeBakeNode<TObj, TB> where TObj : class where TB : IBridgeBinding<TObj>, new()
    {
        protected virtual string DefaultProfile => "HEA200";
        protected virtual string DefaultMaterial => "S355";

        protected void DefineMemberInputs()
        {
            AddInput<string>("Profile", "Pr", "Catalogue profile (HEA200, HEB300, IPE240, ...) or parametric: R200x100, PL20*200, RHS200x100x8, CHS114.3x6, D60", Access.Item, DefaultProfile);
            AddInput<double>("Rotation", "Rot", "Rotation of the profile around the member axis in degrees", Access.Item, 0.0, optional: true);
            CommonInputs.Define(this, AddInput, DefaultMaterial);
        }

        protected JsonObject MemberArgs(SolveAccess da, Point3 a, Point3 b)
        {
            var o = new JsonObject { ["start"] = J(a), ["end"] = J(b), ["profile"] = da.Get<string>("Profile"), ["rotation"] = da.GetOrDefault("Rotation", 0.0) };
            CommonInputs.Apply(da, o);
            return o;
        }
    }

    public abstract class BridgeBeamNode<TObj, TB> : BridgeMemberNode<TObj, TB> where TObj : class where TB : IBridgeBinding<TObj>, new()
    {
        protected override string Command => "beam";
        protected override string OutputName => "Beam";
        protected override void DefineInputs()
        {
            AddInput<Point3>("Start", "S", "Start point");
            AddInput<Point3>("End", "E", "End point");
            DefineMemberInputs();
        }
        protected override object PreviewOf(SolveAccess da) => da.TryGet<Point3>(0, out var a) && da.TryGet<Point3>(1, out var b) ? new Line3(a, b) : null;
        protected override JsonObject BuildArgs(SolveAccess da) => MemberArgs(da, da.Get<Point3>(0), da.Get<Point3>(1));
    }

    public abstract class BridgeColumnNode<TObj, TB> : BridgeMemberNode<TObj, TB> where TObj : class where TB : IBridgeBinding<TObj>, new()
    {
        protected override string Command => "column";
        protected override string OutputName => "Column";
        protected override string DefaultProfile => "HEB300";
        protected override void DefineInputs()
        {
            AddInput<Point3>("Base", "B", "Base point");
            AddInput<double>("Height", "H", "Column height (along global Z)", Access.Item, 3000.0);
            DefineMemberInputs();
        }
        protected override object PreviewOf(SolveAccess da) =>
            da.TryGet<Point3>(0, out var p) ? new Line3(p, new Point3(p.X, p.Y, p.Z + da.GetOrDefault(1, 3000.0))) : null;
        protected override JsonObject BuildArgs(SolveAccess da)
        {
            var p = da.Get<Point3>(0);
            var h = da.Get<double>(1);
            if (Math.Abs(h) < 1e-9) throw new SkipIterationException("Height is 0.");
            return MemberArgs(da, p, new Point3(p.X, p.Y, p.Z + h));
        }
    }

    public abstract class BridgePlateNode<TObj, TB> : BridgeBakeNode<TObj, TB> where TObj : class where TB : IBridgeBinding<TObj>, new()
    {
        protected override string Command => "plate";
        protected override string OutputName => "Plate";
        protected override void DefineInputs()
        {
            AddInput<Point3>("Points", "P", "Outline points (planar, at least 3)", Access.List);
            AddInput<double>("Thickness", "T", "Plate thickness", Access.Item, 20.0);
            AddInput<bool>("Flip", "F", "Extrude to the other side", Access.Item, false, optional: true);
            CommonInputs.Define(this, AddInput, "S355");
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
            CommonInputs.Apply(da, a);
            return a;
        }
    }

    // ------------------------------------------------------------------ solids

    public abstract class BridgeSolidNode<TObj, TB> : BridgeBakeNode<TObj, TB> where TObj : class where TB : IBridgeBinding<TObj>, new()
    {
        protected override string Command => "solid";
        protected abstract string Kind { get; }
        protected abstract void Fill(SolveAccess da, JsonObject a);
        protected void AddCommon() => CommonInputs.Define(this, AddInput, null);

        protected override JsonObject BuildArgs(SolveAccess da)
        {
            var a = new JsonObject { ["kind"] = Kind };
            Fill(da, a);
            CommonInputs.Apply(da, a);
            return a;
        }
    }

    public abstract class BridgeBoxNode<TObj, TB> : BridgeSolidNode<TObj, TB> where TObj : class where TB : IBridgeBinding<TObj>, new()
    {
        protected override string Kind => "box";
        protected override string OutputName => "Box";
        protected override void DefineInputs()
        {
            AddInput<Plane3>("Plane", "Pl", "Corner and orientation", Access.Item, Plane3.WorldXY);
            AddInput<double>("X", "X", "Size in plane X", Access.Item, 1000.0);
            AddInput<double>("Y", "Y", "Size in plane Y", Access.Item, 1000.0);
            AddInput<double>("Z", "Z", "Size in plane Z", Access.Item, 1000.0);
            AddCommon();
        }
        protected override void Fill(SolveAccess da, JsonObject a)
        {
            a["plane"] = J(da.Get<Plane3>(0)); a["x"] = da.Get<double>(1); a["y"] = da.Get<double>(2); a["z"] = da.Get<double>(3);
        }
    }

    public abstract class BridgeCylinderNode<TObj, TB> : BridgeSolidNode<TObj, TB> where TObj : class where TB : IBridgeBinding<TObj>, new()
    {
        protected override string Kind => "cylinder";
        protected override string OutputName => "Cylinder";
        protected override void DefineInputs()
        {
            AddInput<Plane3>("Plane", "Pl", "Centre of the base and orientation (height along plane Z)", Access.Item, Plane3.WorldXY);
            AddInput<double>("Radius", "R", "Radius", Access.Item, 100.0);
            AddInput<double>("Height", "H", "Height", Access.Item, 1000.0);
            AddCommon();
        }
        protected override void Fill(SolveAccess da, JsonObject a)
        {
            a["plane"] = J(da.Get<Plane3>(0)); a["radius"] = da.Get<double>(1); a["height"] = da.Get<double>(2);
        }
    }

    public abstract class BridgeSphereNode<TObj, TB> : BridgeSolidNode<TObj, TB> where TObj : class where TB : IBridgeBinding<TObj>, new()
    {
        protected override string Kind => "sphere";
        protected override string OutputName => "Sphere";
        protected override void DefineInputs()
        {
            AddInput<Point3>("Center", "C", "Centre", Access.Item, Point3.Origin);
            AddInput<double>("Radius", "R", "Radius", Access.Item, 100.0);
            AddCommon();
        }
        protected override void Fill(SolveAccess da, JsonObject a)
        {
            a["plane"] = J(new Plane3(da.Get<Point3>(0), Vector3.XAxis, Vector3.YAxis)); a["radius"] = da.Get<double>(1);
        }
    }

    public abstract class BridgeExtrudeNode<TObj, TB> : BridgeSolidNode<TObj, TB> where TObj : class where TB : IBridgeBinding<TObj>, new()
    {
        protected override string Kind => "extrude";
        protected override string OutputName => "Solid";
        protected override void DefineInputs()
        {
            AddInput<Point3>("Points", "P", "Outline points (planar, at least 3)", Access.List);
            AddInput<Vector3>("Direction", "D", "Extrusion vector (direction and length)", Access.Item, new Vector3(0, 0, 1000));
            AddCommon();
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

    public abstract class BridgePolylineNode<TObj, TB> : BridgeSolidNode<TObj, TB> where TObj : class where TB : IBridgeBinding<TObj>, new()
    {
        protected override string Kind => "polyline";
        protected override string OutputName => "Curve";
        protected override void DefineInputs()
        {
            AddInput<Point3>("Points", "P", "Points (at least 2)", Access.List);
            AddInput<string>("Label", "L", "Name in the host's object tree", Access.Item, null, optional: true);
        }
        protected override object PreviewOf(SolveAccess da) { var p = da.GetList<Point3>(0); return p.Count > 1 ? new Polyline3(p) : null; }
        protected override void Fill(SolveAccess da, JsonObject a)
        {
            var pts = da.GetList<Point3>(0);
            if (pts.Count < 2) throw new SkipIterationException("At least 2 points required.");
            a["points"] = J(pts);
        }
        protected override JsonObject BuildArgs(SolveAccess da)
        {
            var a = new JsonObject { ["kind"] = Kind };
            Fill(da, a);
            if (da.TryGet<string>(1, out var l) && !string.IsNullOrWhiteSpace(l)) a["label"] = l;
            return a;
        }
    }

    public enum BooleanOperation { Cut, Fuse, Common }

    public abstract class BridgeBooleanNode<TObj, TB> : BridgeBakeNode<TObj, TB> where TObj : class where TB : IBridgeBinding<TObj>, new()
    {
        protected override string Command => "boolean";
        protected override string OutputName => "Result";
        protected override void DefineInputs()
        {
            AddInput<TObj>("A", "A", "Base object");
            AddInput<TObj>("B", "B", "Tool object");
            AddInput<BooleanOperation>("Operation", "Op", "Cut (A minus B), Fuse, Common", Access.Item, "Cut");
            AddInput<string>("Label", "L", "Name in the host's object tree", Access.Item, null, optional: true);
        }
        protected override JsonObject BuildArgs(SolveAccess da)
        {
            var a = new JsonObject { ["a"] = KeyOf(da.Get<TObj>(0)), ["b"] = KeyOf(da.Get<TObj>(1)), ["op"] = da.GetOrDefault(2, BooleanOperation.Cut).ToString().ToLowerInvariant() };
            if (da.TryGet<string>(3, out var l) && !string.IsNullOrWhiteSpace(l)) a["label"] = l;
            return a;
        }
    }

    // ------------------------------------------------------------------ query / modify

    public abstract class BridgeNode<TObj, TB> : Node where TObj : class where TB : IBridgeBinding<TObj>, new()
    {
        protected static readonly TB Binding = new TB();
        protected static BridgeConnection Connection => Binding.Connection;
        protected static void Require() => Connection.EnsureConnected();
        protected static JsonNode Call(string cmd, JsonObject args = null) => Connection.Call(cmd, args);
        protected static List<TObj> Objects(JsonNode n) => (n as JsonArray)?.Select(Binding.Parse).Where(o => o != null).ToList() ?? new List<TObj>();
        protected static JsonArray Keys(IEnumerable<TObj> objs) => new JsonArray(objs.Where(o => o != null).Select(o => (JsonNode)Binding.KeyOf(o)).ToArray());
        protected static JsonNode ToJson(object v) => BridgeJson.ToJson(v, o => o is TObj t ? new JsonObject { ["$obj"] = new JsonObject { ["name"] = Binding.KeyOf(t) } } : null);
        protected static object FromJson(JsonNode n) => BridgeJson.FromJson(n, o => Binding.Parse(o));
    }

    public abstract class BridgeDocumentNode<TObj, TB> : BridgeNode<TObj, TB> where TObj : class where TB : IBridgeBinding<TObj>, new()
    {
        protected override void DefinePorts()
        {
            AddInput<bool>("Refresh", "R", "Any change re-reads", Access.Item, null, optional: true);
            AddOutput<bool>("Connected", "C", "Bridge reachable");
            AddOutput<string>("Name", "N", "Active document / scene");
            AddOutput<string>("File", "F", "File path (empty if not saved)");
            AddOutput<int>("Objects", "O", "Number of objects");
            AddOutput<string>("Version", "V", "Application and bridge version");
        }

        protected override void Solve(SolveAccess da)
        {
            if (!Connection.IsConnected) { da.Set(0, false); da.Warn("Not connected: " + Connection.LastError); return; }
            var p = Connection.LastPing;
            da.Set(0, true);
            da.Set(4, Binding.Describe(p));
            if (!(p?["doc"] is JsonObject d)) { da.Remark("No document open – the first created object opens a new one."); return; }
            da.Set(1, (string)d["label"] ?? (string)d["name"]);
            da.Set(2, (string)d["file"]);
            da.Set(3, (int)D(d["objects"]));
        }
    }

    public abstract class BridgeObjectsNode<TObj, TB> : BridgeNode<TObj, TB> where TObj : class where TB : IBridgeBinding<TObj>, new()
    {
        protected override void DefinePorts()
        {
            AddInput<string>("Type", "T", "Type or kind filter with wildcards (Beam, Column, Plate, Box, host types); empty = all", Access.Item, null, optional: true);
            AddInput<string>("Label", "L", "Name filter with wildcards (*, ?)", Access.Item, null, optional: true);
            AddInput<bool>("Refresh", "R", "Any change re-reads", Access.Item, null, optional: true);
            AddOutput<TObj>("Objects", "O", "Matching objects", Access.List);
        }

        protected override void Solve(SolveAccess da)
        {
            Require();
            var a = new JsonObject();
            if (da.TryGet<string>(0, out var t) && !string.IsNullOrWhiteSpace(t)) a["type"] = t;
            if (da.TryGet<string>(1, out var l) && !string.IsNullOrWhiteSpace(l)) a["label"] = l;
            da.SetList(0, Objects(Call("list", a)));
        }
    }

    public abstract class BridgeSelectedNode<TObj, TB> : BridgeNode<TObj, TB> where TObj : class where TB : IBridgeBinding<TObj>, new()
    {
        protected override void DefinePorts()
        {
            AddInput<bool>("Refresh", "R", "Any change re-reads the selection", Access.Item, null, optional: true);
            AddOutput<TObj>("Objects", "O", "Selected objects", Access.List);
        }

        protected override void Solve(SolveAccess da)
        {
            Require();
            da.SetList(0, Objects(Call("selection")));
        }
    }

    public abstract class BridgeObjectInfoNode<TObj, TB> : BridgeNode<TObj, TB> where TObj : class where TB : IBridgeBinding<TObj>, new()
    {
        protected override void DefinePorts()
        {
            AddInput<TObj>("Object", "O", "Objects", Access.List);
            AddOutput<string>("Name", "N", "Internal name", Access.List);
            AddOutput<string>("Label", "L", "Label", Access.List);
            AddOutput<string>("Type", "T", "Host type", Access.List);
            AddOutput<string>("Kind", "K", "Beam, Column, Plate, ... (IFC type in FreeCAD)", Access.List);
            AddOutput<Plane3>("Placement", "Pl", "Placement as plane", Access.List);
            AddOutput<Point3>("Min", "Min", "Bounding box min", Access.List);
            AddOutput<Point3>("Max", "Max", "Bounding box max", Access.List);
            AddOutput<double>("Volume", "V", "Volume (mm³)", Access.List);
            AddOutput<string>("Profile", "Pr", "Profile (members)", Access.List);
            AddOutput<string>("Material", "Mat", "Material", Access.List);
        }

        protected override void Solve(SolveAccess da)
        {
            Require();
            var objs = da.GetList<TObj>(0).Where(o => o != null).ToList();
            var res = Call("details", new JsonObject { ["names"] = Keys(objs) }) as JsonArray ?? new JsonArray();
            var cols = Enumerable.Range(0, 10).Select(_ => new List<object>()).ToArray();
            foreach (var n in res)
            {
                if (!(n is JsonObject r)) { foreach (var c in cols) c.Add(null); continue; }
                var bb = r["bbox"] as JsonArray;
                cols[0].Add((string)r["name"]); cols[1].Add((string)r["label"]); cols[2].Add((string)r["type"]); cols[3].Add((string)r["kind"]);
                cols[4].Add(r["placement"] != null ? Pl(r["placement"]) : null);
                cols[5].Add(bb != null ? (object)new Point3(D(bb[0]), D(bb[1]), D(bb[2])) : null);
                cols[6].Add(bb != null ? (object)new Point3(D(bb[3]), D(bb[4]), D(bb[5])) : null);
                cols[7].Add(r["volume"] != null ? (object)D(r["volume"]) : null);
                cols[8].Add((string)r["profile"]); cols[9].Add((string)r["material"]);
            }
            for (int i = 0; i < cols.Length; i++) da.SetList(i, cols[i]);
        }
    }

    public abstract class BridgeGetPropertyNode<TObj, TB> : BridgeNode<TObj, TB> where TObj : class where TB : IBridgeBinding<TObj>, new()
    {
        protected virtual string DefaultProperty => "Label";
        protected override void DefinePorts()
        {
            AddInput<TObj>("Object", "O", "Object");
            AddInput<string>("Property", "P", "Property name (case sensitive; Blender: also paths like data.name or custom properties)", Access.Item, DefaultProperty);
            AddOutput<object>("Value", "V", "Value (lengths in mm, placements as plane, vectors as point)");
        }

        protected override void Solve(SolveAccess da)
        {
            Require();
            var o = da.Get<TObj>(0);
            var p = da.Get<string>(1);
            var r = Call("props.get", new JsonObject { ["name"] = Binding.KeyOf(o), ["props"] = new JsonArray(p) }) as JsonObject;
            var v = r?[p];
            if (v == null) { da.Warn($"'{Binding.LabelOf(o)}' has no property '{p}' or it is empty."); return; }
            da.Set(0, FromJson(v));
        }
    }

    public abstract class BridgeSetPropertyNode<TObj, TB> : BridgeNode<TObj, TB> where TObj : class where TB : IBridgeBinding<TObj>, new()
    {
        protected virtual string DefaultProperty => "Label";
        protected override void DefinePorts()
        {
            AddInput<TObj>("Object", "O", "Object");
            AddInput<string>("Property", "P", "Property name", Access.Item, DefaultProperty);
            AddInput<object>("Value", "V", "New value");
            AddInput<bool>("Create", "C", "Add the property if it does not exist", Access.Item, false, optional: true);
            AddInput<bool>("Run", "Run", "Write to the host", Access.Item, true);
            AddOutput<TObj>("Object", "O", "Changed object");
        }

        protected override void Solve(SolveAccess da)
        {
            var o = da.Get<TObj>(0);
            if (!da.GetOrDefault(4, true)) { da.Set(0, o); return; }
            Require();
            var a = new JsonObject { ["name"] = Binding.KeyOf(o), ["prop"] = da.Get<string>(1), ["value"] = ToJson(da.GetRaw(2)), ["create"] = da.GetOrDefault(3, false) };
            try { da.Set(0, Binding.Parse(Call("props.set", a))); }
            catch (BridgeException ex) { da.Error(Connection.AppName + ": " + ex.Message); }
        }

        protected override void AfterSolve()
        {
            try { if (Connection.IsConnected) Call("doc.recompute"); } catch { }
        }
    }

    public abstract class BridgeDeleteNode<TObj, TB> : BridgeNode<TObj, TB> where TObj : class where TB : IBridgeBinding<TObj>, new()
    {
        protected override void DefinePorts()
        {
            AddInput<TObj>("Objects", "O", "Objects to delete", Access.List);
            AddInput<bool>("Run", "Run", "Deletes when true", Access.Item, false);
            AddOutput<int>("Deleted", "N", "Number of deleted objects");
        }

        protected override void Solve(SolveAccess da)
        {
            if (!da.GetOrDefault(1, false)) { da.Set(0, 0); return; }
            Require();
            var n = Call("delete", new JsonObject { ["names"] = Keys(da.GetList<TObj>(0)) });
            Call("doc.recompute");
            da.Set(0, (int)D(n));
        }
    }

    public abstract class BridgePythonNode<TObj, TB> : BridgeNode<TObj, TB> where TObj : class where TB : IBridgeBinding<TObj>, new()
    {
        protected override void DefinePorts()
        {
            AddInput<string>("Code", "C", "Python code", Access.Item, Binding.PythonTemplate);
            AddInput<object>("x", "x", "Variable x", Access.Item, null, optional: true);
            AddInput<object>("y", "y", "Variable y", Access.Item, null, optional: true);
            AddInput<bool>("Run", "Run", "Run the code", Access.Item, true);
            AddOutput<object>("Result", "R", "Value of 'result' (a Python list becomes a list)", Access.List);
        }

        protected override void Solve(SolveAccess da)
        {
            if (!da.GetOrDefault(3, true)) return;
            Require();
            var vars = new JsonObject { ["x"] = ToJson(da.GetRaw(1)), ["y"] = ToJson(da.GetRaw(2)) };
            try
            {
                var r = FromJson(Call("python", new JsonObject { ["code"] = da.Get<string>(0), ["vars"] = vars }));
                da.SetList(0, r is System.Collections.IList list ? list : r == null ? new object[0] : new[] { r });
            }
            catch (BridgeException ex) { da.Error("Python: " + ex.Message); }
        }
    }

    public abstract class BridgeRecomputeNode<TObj, TB> : BridgeNode<TObj, TB> where TObj : class where TB : IBridgeBinding<TObj>, new()
    {
        protected override void DefinePorts()
        {
            AddInput<object>("After", "A", "Runs after these values are computed (connect created objects)", Access.Tree, null, optional: true);
            AddInput<bool>("Fit", "F", "Zoom to all", Access.Item, false, optional: true);
            AddOutput<int>("Count", "N", "Recomputed / updated objects");
        }

        protected override void Solve(SolveAccess da)
        {
            Require();
            da.Set(0, (int)D(Call("doc.recompute", new JsonObject { ["fit"] = da.GetOrDefault(1, false) })));
        }
    }

    public abstract class BridgeSaveNode<TObj, TB> : BridgeNode<TObj, TB> where TObj : class where TB : IBridgeBinding<TObj>, new()
    {
        protected override void DefinePorts()
        {
            AddInput<string>("File", "F", "Target file (empty = current file)", Access.Item, null, optional: true);
            AddInput<bool>("Run", "Run", "Saves when true", Access.Item, false);
            AddOutput<string>("File", "F", "Saved file");
        }

        protected override void Solve(SolveAccess da)
        {
            if (!da.GetOrDefault(1, false)) return;
            Require();
            var a = new JsonObject();
            if (da.TryGet<string>(0, out var f) && !string.IsNullOrWhiteSpace(f)) a["file"] = f;
            try { da.Set(0, (string)(Call("doc.save", a) as JsonObject)?["file"]); }
            catch (BridgeException ex) { da.Error(Connection.AppName + ": " + ex.Message); }
        }
    }
}
