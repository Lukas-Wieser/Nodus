using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Nodus.Core.Data;
using Nodus.Core.Geometry;
using Nodus.Core.Graph;
using static Nodus.FreeCAD.FreeCadContext;

namespace Nodus.FreeCAD
{
    /// <summary>Base for nodes that only read from FreeCAD.</summary>
    public abstract class FreeCadReadNode : Node
    {
        protected static void Require() => EnsureConnected();
        protected static List<FcObject> Objects(JsonNode n) => (n as JsonArray)?.Select(FcObject.FromJson).Where(o => o != null).ToList() ?? new List<FcObject>();
    }

    [Node("freecad.doc.info", "Document", "FreeCAD", "Document", Description = "Connection state and the active FreeCAD document. Connect a Button to Refresh to re-read.", Keywords = "connection status file model info version")]
    public sealed class FcDocumentNode : FreeCadReadNode
    {
        protected override void DefinePorts()
        {
            AddInput<bool>("Refresh", "R", "Any change re-reads", Access.Item, null, optional: true);
            AddOutput<bool>("Connected", "C", "Bridge reachable");
            AddOutput<string>("Name", "N", "Internal name of the active document");
            AddOutput<string>("File", "F", "File path (empty if not saved)");
            AddOutput<int>("Objects", "O", "Number of objects");
            AddOutput<string>("Version", "V", "FreeCAD and bridge version");
        }

        protected override void Solve(SolveAccess da)
        {
            if (!IsConnected) { da.Set(0, false); da.Warn("Not connected: " + LastError); return; }
            var p = LastPing;
            da.Set(0, true);
            da.Set(4, $"FreeCAD {(string)p?["freecad"]}, bridge {(string)p?["bridge"]}{((bool?)p?["gui"] == false ? " (console)" : "")}");
            var d = p?["doc"] as JsonObject;
            if (d == null) { da.Remark("No document open – the first created object opens a new one."); return; }
            da.Set(1, (string)d["name"]);
            da.Set(2, (string)d["file"]);
            da.Set(3, (int)D(d["objects"]));
        }
    }

    [Node("freecad.model.objects", "Objects", "FreeCAD", "Query", Description = "Objects of the active document filtered by type (TypeId such as Part::Box or IFC type such as Beam, wildcards allowed) and label.", Keywords = "filter find list by type select query")]
    public sealed class FcObjectsNode : FreeCadReadNode
    {
        protected override void DefinePorts()
        {
            AddInput<string>("Type", "T", "TypeId (Part::*, Part::FeaturePython) or IFC type (Beam, Column, Plate); empty = all", Access.Item, null, optional: true);
            AddInput<string>("Label", "L", "Label filter with wildcards (*, ?)", Access.Item, null, optional: true);
            AddInput<bool>("Refresh", "R", "Any change re-reads", Access.Item, null, optional: true);
            AddOutput<FcObject>("Objects", "O", "Matching objects", Access.List);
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

    [Node("freecad.model.selected", "Selected Objects", "FreeCAD", "Query", Description = "Objects currently selected in FreeCAD. Connect a Button to Refresh to re-read.", Keywords = "selection get pick current")]
    public sealed class FcSelectedNode : FreeCadReadNode
    {
        protected override void DefinePorts()
        {
            AddInput<bool>("Refresh", "R", "Any change re-reads the selection", Access.Item, null, optional: true);
            AddOutput<FcObject>("Objects", "O", "Selected objects", Access.List);
        }

        protected override void Solve(SolveAccess da)
        {
            Require();
            da.SetList(0, Objects(Call("selection")));
        }
    }

    [Node("freecad.model.info", "Object Info", "FreeCAD", "Query", Description = "Name, label, type, placement, bounding box, volume and BIM data of FreeCAD objects.", Keywords = "properties placement bounding box volume length profile material")]
    public sealed class FcObjectInfoNode : FreeCadReadNode
    {
        protected override void DefinePorts()
        {
            AddInput<FcObject>("Object", "O", "FreeCAD object", Access.List);
            AddOutput<string>("Name", "N", "Internal name", Access.List);
            AddOutput<string>("Label", "L", "Label", Access.List);
            AddOutput<string>("Type", "T", "TypeId", Access.List);
            AddOutput<string>("IFC Type", "IFC", "IFC type (BIM objects)", Access.List);
            AddOutput<Plane3>("Placement", "Pl", "Placement as plane", Access.List);
            AddOutput<Point3>("Min", "Min", "Bounding box min", Access.List);
            AddOutput<Point3>("Max", "Max", "Bounding box max", Access.List);
            AddOutput<double>("Volume", "V", "Volume (mm³)", Access.List);
            AddOutput<string>("Profile", "Pr", "Profile (BIM members)", Access.List);
            AddOutput<string>("Material", "Mat", "Material", Access.List);
        }

        protected override void Solve(SolveAccess da)
        {
            Require();
            var objs = da.GetList<FcObject>(0).Where(o => o != null).ToList();
            var res = Call("details", new JsonObject { ["names"] = new JsonArray(objs.Select(o => (JsonNode)o.Key).ToArray()) }) as JsonArray ?? new JsonArray();
            var cols = Enumerable.Range(0, 10).Select(_ => new List<object>()).ToArray();
            foreach (var n in res)
            {
                if (!(n is JsonObject r)) { foreach (var c in cols) c.Add(null); continue; }
                var bb = r["bbox"] as JsonArray;
                cols[0].Add((string)r["name"]); cols[1].Add((string)r["label"]); cols[2].Add((string)r["type"]); cols[3].Add((string)r["ifc"]);
                cols[4].Add(r["placement"] != null ? Pl(r["placement"]) : null);
                cols[5].Add(bb != null ? (object)new Point3(D(bb[0]), D(bb[1]), D(bb[2])) : null);
                cols[6].Add(bb != null ? (object)new Point3(D(bb[3]), D(bb[4]), D(bb[5])) : null);
                cols[7].Add(r["volume"] != null ? (object)D(r["volume"]) : null);
                cols[8].Add((string)r["profile"]); cols[9].Add((string)r["material"]);
            }
            for (int i = 0; i < cols.Length; i++) da.SetList(i, cols[i]);
        }
    }

    [Node("freecad.model.getprop", "Get Property", "FreeCAD", "Query", Description = "Reads a property of FreeCAD objects (Label, Height, Placement, Length, ...).", Keywords = "attribute read value parameter")]
    public sealed class FcGetPropertyNode : FreeCadReadNode
    {
        protected override void DefinePorts()
        {
            AddInput<FcObject>("Object", "O", "FreeCAD object");
            AddInput<string>("Property", "P", "Property name (case sensitive, as in the FreeCAD property view)", Access.Item, "Label");
            AddOutput<object>("Value", "V", "Value (numbers in mm/deg, placements as plane, vectors as point)");
        }

        protected override void Solve(SolveAccess da)
        {
            Require();
            var o = da.Get<FcObject>(0);
            var p = da.Get<string>(1);
            var r = Call("props.get", new JsonObject { ["name"] = o.Key, ["props"] = new JsonArray(p) }) as JsonObject;
            var v = r?[p];
            if (v == null) { da.Warn($"'{o.Label}' has no property '{p}' or it is empty."); return; }
            da.Set(0, FromJson(v));
        }
    }

    [Node("freecad.model.setprop", "Set Property", "FreeCAD", "Modify", Description = "Writes a property of FreeCAD objects. Missing properties can be created as text (Create = true).", Keywords = "attribute write value parameter user field")]
    public sealed class FcSetPropertyNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<FcObject>("Object", "O", "FreeCAD object");
            AddInput<string>("Property", "P", "Property name", Access.Item, "Label");
            AddInput<object>("Value", "V", "New value");
            AddInput<bool>("Create", "C", "Add a text property if it does not exist", Access.Item, false, optional: true);
            AddInput<bool>("Run", "Run", "Write to FreeCAD", Access.Item, true);
            AddOutput<FcObject>("Object", "O", "Changed object");
        }

        protected override void Solve(SolveAccess da)
        {
            var o = da.Get<FcObject>(0);
            if (!da.GetOrDefault(4, true)) { da.Set(0, o); return; }
            EnsureConnected();
            var a = new JsonObject { ["name"] = o.Key, ["prop"] = da.Get<string>(1), ["value"] = ToJson(da.GetRaw(2)), ["create"] = da.GetOrDefault(3, false) };
            try { da.Set(0, FcObject.FromJson(Call("props.set", a))); }
            catch (FreeCadException ex) { da.Error("FreeCAD: " + ex.Message); }
        }

        protected override void AfterSolve()
        {
            try { if (IsConnected) Call("doc.recompute"); } catch { }
        }
    }

    [Node("freecad.model.delete", "Delete Objects", "FreeCAD", "Modify", Description = "Deletes the given FreeCAD objects when Run is true (use a Button).", Keywords = "remove erase")]
    public sealed class FcDeleteNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<FcObject>("Objects", "O", "Objects to delete", Access.List);
            AddInput<bool>("Run", "Run", "Deletes when true", Access.Item, false);
            AddOutput<int>("Deleted", "N", "Number of deleted objects");
        }

        protected override void Solve(SolveAccess da)
        {
            if (!da.GetOrDefault(1, false)) { da.Set(0, 0); return; }
            EnsureConnected();
            var objs = da.GetList<FcObject>(0).Where(o => o != null).ToList();
            var n = Call("delete", new JsonObject { ["names"] = new JsonArray(objs.Select(o => (JsonNode)o.Key).ToArray()) });
            Call("doc.recompute");
            da.Set(0, (int)D(n));
        }
    }

    [Node("freecad.model.python", "FreeCAD Python", "FreeCAD", "Script", Description = "Runs Python code inside FreeCAD. Inputs x and y are available as variables (also doc, App, Part); assign the output to 'result'.", Keywords = "script code macro exec evaluate")]
    public sealed class FcPythonNode : Node
    {
        public const string DefaultCode = "# x, y: inputs; doc: active document\nresult = len(doc.Objects)";

        protected override void DefinePorts()
        {
            AddInput<string>("Code", "C", "Python code", Access.Item, DefaultCode);
            AddInput<object>("x", "x", "Variable x", Access.Item, null, optional: true);
            AddInput<object>("y", "y", "Variable y", Access.Item, null, optional: true);
            AddInput<bool>("Run", "Run", "Run the code in FreeCAD", Access.Item, true);
            AddOutput<object>("Result", "R", "Value of 'result' (a Python list becomes a list)", Access.List);
        }

        protected override void Solve(SolveAccess da)
        {
            if (!da.GetOrDefault(3, true)) return;
            EnsureConnected();
            var vars = new JsonObject { ["x"] = ToJson(da.GetRaw(1)), ["y"] = ToJson(da.GetRaw(2)) };
            try
            {
                var r = FromJson(Call("python", new JsonObject { ["code"] = da.Get<string>(0), ["vars"] = vars }));
                da.SetList(0, r is System.Collections.IList list ? list : r == null ? new object[0] : new[] { r });
            }
            catch (FreeCadException ex) { da.Error("Python: " + ex.Message); }
        }
    }

    [Node("freecad.doc.recompute", "Recompute", "FreeCAD", "Document", Description = "Recomputes the active document; Fit also zooms the 3D view to all objects.", Keywords = "update refresh regenerate fit view")]
    public sealed class FcRecomputeNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("After", "A", "Runs after these values are computed (connect created objects)", Access.Tree, null, optional: true);
            AddInput<bool>("Fit", "F", "Zoom to all", Access.Item, false, optional: true);
            AddOutput<int>("Recomputed", "N", "Number of recomputed objects");
        }

        protected override void Solve(SolveAccess da)
        {
            EnsureConnected();
            da.Set(0, (int)D(Call("doc.recompute", new JsonObject { ["fit"] = da.GetOrDefault(1, false) })));
        }
    }

    [Node("freecad.doc.save", "Save Document", "FreeCAD", "Document", Description = "Saves the active FreeCAD document (to File, if given) when Run is true.", Keywords = "store write fcstd file")]
    public sealed class FcSaveNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<string>("File", "F", "Target .FCStd file (empty = current file)", Access.Item, null, optional: true);
            AddInput<bool>("Run", "Run", "Saves when true", Access.Item, false);
            AddOutput<string>("File", "F", "Saved file");
        }

        protected override void Solve(SolveAccess da)
        {
            if (!da.GetOrDefault(1, false)) return;
            EnsureConnected();
            var a = new JsonObject();
            if (da.TryGet<string>(0, out var f) && !string.IsNullOrWhiteSpace(f)) a["file"] = f;
            try { da.Set(0, (string)(Call("doc.save", a) as JsonObject)?["file"]); }
            catch (FreeCadException ex) { da.Error("FreeCAD: " + ex.Message); }
        }
    }
}
