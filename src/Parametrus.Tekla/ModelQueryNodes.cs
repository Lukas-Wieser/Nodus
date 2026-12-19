// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Parametrus.Core.Data;
using Parametrus.Core.Geometry;
using Parametrus.Core.Graph;
using Tekla.Structures;
using T3D = Tekla.Structures.Geometry3d;
using TSM = Tekla.Structures.Model;
using TSMUI = Tekla.Structures.Model.UI;
using PropertyKind = Parametrus.Core.Hosting.PropertyKind;

namespace Parametrus.Tekla
{
    public abstract class TeklaReadNode : Node
    {
        protected static void Require()
        {
            if (!TeklaContext.IsConnected) throw new InvalidOperationException("Not connected to Tekla Structures.");
        }

        private IDisposable _cs;
        protected override void BeforeSolve() { if (TeklaContext.IsConnected) _cs = TeklaContext.GlobalCoordinates(); }
        protected override void AfterSolve() { _cs?.Dispose(); _cs = null; }
    }

    [Node("tekla.model.info", "Model Info", "Tekla Model", "Model", Description = "Connection state and information about the open model.", Keywords = "connection status path name")]
    public sealed class ModelInfoNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<bool>("Refresh", "R", "Any change re-reads the model", Access.Item, null, optional: true);
            AddOutput<bool>("Connected", "C", "Tekla is running with an open model");
            AddOutput<string>("Model Name", "N", "Model name");
            AddOutput<string>("Model Path", "P", "Model folder");
            AddOutput<bool>("Shared", "S", "Model is a shared model");
        }

        protected override void Solve(SolveAccess da)
        {
            var c = TeklaContext.IsConnected;
            da.Set(0, c);
            if (!c) { da.Warn("Tekla Structures is not running or no model is open."); return; }
            var info = TeklaContext.Model.GetInfo();
            da.Set(1, info.ModelName); da.Set(2, info.ModelPath); da.Set(3, info.SharedModel);
        }
    }

    public enum TeklaObjectType { Part, Beam, PolyBeam, ContourPlate, Bolt, Weld, Component, Connection, Detail, Assembly, Grid, Rebar, Any }

    internal static class ObjectTypes
    {
        public static TSM.ModelObject.ModelObjectEnum[] Enums(TeklaObjectType t)
        {
            switch (t)
            {
                case TeklaObjectType.Beam: return new[] { TSM.ModelObject.ModelObjectEnum.BEAM };
                case TeklaObjectType.PolyBeam: return new[] { TSM.ModelObject.ModelObjectEnum.POLYBEAM };
                case TeklaObjectType.ContourPlate: return new[] { TSM.ModelObject.ModelObjectEnum.CONTOURPLATE };
                case TeklaObjectType.Part: return new[] { TSM.ModelObject.ModelObjectEnum.BEAM, TSM.ModelObject.ModelObjectEnum.POLYBEAM, TSM.ModelObject.ModelObjectEnum.CONTOURPLATE };
                case TeklaObjectType.Bolt: return new[] { TSM.ModelObject.ModelObjectEnum.BOLT_ARRAY, TSM.ModelObject.ModelObjectEnum.BOLT_XYLIST, TSM.ModelObject.ModelObjectEnum.BOLT_CIRCLE };
                case TeklaObjectType.Weld: return new[] { TSM.ModelObject.ModelObjectEnum.WELD, TSM.ModelObject.ModelObjectEnum.POLYGON_WELD };
                case TeklaObjectType.Component: return new[] { TSM.ModelObject.ModelObjectEnum.COMPONENT };
                case TeklaObjectType.Connection: return new[] { TSM.ModelObject.ModelObjectEnum.CONNECTION };
                case TeklaObjectType.Detail: return new[] { TSM.ModelObject.ModelObjectEnum.DETAIL };
                case TeklaObjectType.Assembly: return new[] { TSM.ModelObject.ModelObjectEnum.ASSEMBLY };
                case TeklaObjectType.Grid: return new[] { TSM.ModelObject.ModelObjectEnum.GRID };
                case TeklaObjectType.Rebar: return new[] { TSM.ModelObject.ModelObjectEnum.SINGLEREBAR, TSM.ModelObject.ModelObjectEnum.REBARGROUP, TSM.ModelObject.ModelObjectEnum.REBARMESH, TSM.ModelObject.ModelObjectEnum.REBARSTRAND };
                default: return null;
            }
        }

        public static bool Is(TSM.ModelObject o, TeklaObjectType t)
        {
            switch (t)
            {
                case TeklaObjectType.Any: return true;
                case TeklaObjectType.Part: return o is TSM.Part;
                case TeklaObjectType.Beam: return o is TSM.Beam;
                case TeklaObjectType.PolyBeam: return o is TSM.PolyBeam;
                case TeklaObjectType.ContourPlate: return o is TSM.ContourPlate;
                case TeklaObjectType.Bolt: return o is TSM.BoltGroup;
                case TeklaObjectType.Weld: return o is TSM.BaseWeld;
                case TeklaObjectType.Component: return o is TSM.Component;
                case TeklaObjectType.Connection: return o is TSM.Connection;
                case TeklaObjectType.Detail: return o is TSM.Detail;
                case TeklaObjectType.Assembly: return o is TSM.Assembly;
                case TeklaObjectType.Grid: return o is TSM.Grid;
                case TeklaObjectType.Rebar: return o is TSM.Reinforcement;
            }
            return false;
        }
    }

    [Node("tekla.model.objectsbytype", "Objects By Type", "Tekla Model", "Select", Description = "All model objects of a type, optionally restricted by a selection filter name.", Keywords = "get all query collect filter")]
    public sealed class ObjectsByTypeNode : TeklaReadNode
    {
        protected override void DefinePorts()
        {
            AddInput<TeklaObjectType>("Type", "T", "Part, Beam, PolyBeam, ContourPlate, Bolt, Weld, Component, Connection, Detail, Assembly, Grid, Rebar, Any", Access.Item, "Part");
            AddInput<string>("Filter", "F", "Name of a saved selection filter (optional)", Access.Item, null, optional: true);
            AddInput<bool>("Refresh", "R", "Any change re-reads the model", Access.Item, null, optional: true);
            AddOutput<TSM.ModelObject>("Objects", "O", "Model objects", Access.List);
        }

        protected override void Solve(SolveAccess da)
        {
            Require();
            var type = da.Get<TeklaObjectType>(0);
            var sel = TeklaContext.Model.GetModelObjectSelector();
            IEnumerable<TSM.ModelObject> objs;
            if (da.TryGet<string>(1, out var filter) && !string.IsNullOrWhiteSpace(filter))
                objs = TeklaContext.Enumerate<TSM.ModelObject>(sel.GetObjectsByFilterName(filter)).Where(o => ObjectTypes.Is(o, type));
            else
            {
                var e = ObjectTypes.Enums(type);
                objs = e == null
                    ? TeklaContext.Enumerate<TSM.ModelObject>(sel.GetAllObjects())
                    : e.SelectMany(en => TeklaContext.Enumerate<TSM.ModelObject>(sel.GetAllObjectsWithType(en))).Where(o => ObjectTypes.Is(o, type));
            }
            da.SetList(0, objs.ToList());
        }
    }

    [Node("tekla.model.selected", "Selected Objects", "Tekla Model", "Select", Description = "Objects currently selected in Tekla. Connect a Button to Refresh to re-read.", Keywords = "selection get pick current")]
    public sealed class SelectedObjectsNode : TeklaReadNode
    {
        protected override void DefinePorts()
        {
            AddInput<bool>("Refresh", "R", "Any change re-reads the selection", Access.Item, null, optional: true);
            AddInput<TeklaObjectType>("Type", "T", "Only objects of this type", Access.Item, "Any", optional: true);
            AddOutput<TSM.ModelObject>("Objects", "O", "Selected objects", Access.List);
        }

        protected override void Solve(SolveAccess da)
        {
            Require();
            var t = da.GetOrDefault(1, TeklaObjectType.Any);
            var e = new TSMUI.ModelObjectSelector().GetSelectedObjects();
            da.SetList(0, TeklaContext.Enumerate<TSM.ModelObject>(e).Where(o => ObjectTypes.Is(o, t)).ToList());
        }
    }

    [Node("tekla.model.pickpoint", "Pick Point", "Tekla Model", "Select", Description = "Lets the user pick one point in Tekla when Pick is True (use a Button). The point is kept and saved with the file.", Keywords = "picker interactive point click insertion")]
    public sealed class PickPointNode : TeklaReadNode
    {
        private Point3? _point;

        protected override void DefinePorts()
        {
            AddInput<bool>("Pick", "P", "Starts picking when true", Access.Item, false);
            AddInput<string>("Prompt", "Msg", "Prompt shown in Tekla", Access.Item, "Pick point", optional: true);
            AddOutput<Point3>("Point", "Pt", "Picked point (global coordinates)");
        }

        protected override void Solve(SolveAccess da)
        {
            if (da.GetOrDefault(0, false))
            {
                Require();
                try
                {
                    var p = new TSMUI.Picker().PickPoint(da.GetOrDefault(1, "Pick point"));
                    if (p != null) _point = TeklaLibrary.P(p);
                }
                catch (ApplicationException) { da.Remark("Picking cancelled."); }
            }
            if (_point.HasValue) da.Set(0, _point.Value);
            else da.Warn("No point picked yet. Press the button connected to Pick.");
        }

        public override void WriteState(IDictionary<string, string> s)
        {
            if (!_point.HasValue) return;
            var p = _point.Value;
            s["point"] = string.Join(";", new[] { p.X, p.Y, p.Z }.Select(v => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
        }

        public override void ReadState(IReadOnlyDictionary<string, string> s)
        {
            if (s.TryGetValue("point", out var v) && Point3.TryParse(v, out var p)) _point = p;
        }
    }

    [Node("tekla.model.pick", "Pick Objects", "Tekla Model", "Select", Description = "Lets the user pick objects or points in Tekla when Pick is set to True (use a Button).", Keywords = "picker interactive select point")]
    public sealed class PickNode : TeklaReadNode
    {
        private readonly List<object> _picked = new List<object>();

        protected override void DefinePorts()
        {
            AddInput<bool>("Pick", "P", "Starts picking when true", Access.Item, false);
            AddInput<bool>("Points", "Pt", "Pick points instead of objects", Access.Item, false, optional: true);
            AddInput<string>("Prompt", "Msg", "Prompt shown in Tekla", Access.Item, "Pick objects", optional: true);
            AddOutput<object>("Picked", "O", "Picked objects or points", Access.List);
        }

        protected override void Solve(SolveAccess da)
        {
            if (da.GetOrDefault(0, false))
            {
                Require();
                _picked.Clear();
                var picker = new TSMUI.Picker();
                var prompt = da.GetOrDefault(2, "Pick");
                try
                {
                    if (da.GetOrDefault(1, false))
                    {
                        foreach (var p in TeklaContext.Enumerate<T3D.Point>(picker.PickPoints(TSMUI.Picker.PickPointEnum.PICK_POLYGON, prompt).GetEnumerator()))
                            _picked.Add(TeklaLibrary.P(p));
                    }
                    else
                    {
                        foreach (var o in TeklaContext.Enumerate<TSM.ModelObject>(picker.PickObjects(TSMUI.Picker.PickObjectsEnum.PICK_N_OBJECTS, prompt)))
                            _picked.Add(o);
                    }
                }
                catch (ApplicationException)
                {
                    da.Remark("Picking cancelled.");
                }
            }
            da.SetList(0, _picked);
        }

        public override void WriteState(IDictionary<string, string> s)
        {
            s["picked"] = string.Join(";", _picked.OfType<TSM.ModelObject>().Select(o => o.Identifier.GUID.ToString())
                .Concat(_picked.OfType<Point3>().Select(p => "pt:" + p.X.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "," + p.Y.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "," + p.Z.ToString("R", System.Globalization.CultureInfo.InvariantCulture))));
        }

        public override void ReadState(IReadOnlyDictionary<string, string> s)
        {
            _picked.Clear();
            if (!s.TryGetValue("picked", out var v) || string.IsNullOrEmpty(v)) return;
            foreach (var tok in v.Split(';'))
            {
                if (tok.StartsWith("pt:") && Point3.TryParse(tok.Substring(3), out var p)) _picked.Add(p);
                else _picked.Add(tok); // GUID, converted to the object when used
            }
        }
    }

    [Node("tekla.model.byguid", "Objects By GUID", "Tekla Model", "Select", Description = "Finds model objects by GUID.", Keywords = "identifier id find")]
    public sealed class ObjectsByGuidNode : TeklaReadNode
    {
        protected override void DefinePorts()
        {
            AddInput<string>("GUID", "G", "GUID text");
            AddOutput<TSM.ModelObject>("Object", "O", "Model object");
        }

        protected override void Solve(SolveAccess da)
        {
            Require();
            if (!Guid.TryParse(da.Get<string>(0), out var g)) throw new SkipIterationException("Invalid GUID.");
            var o = TeklaContext.Select(g);
            if (o == null) da.Warn($"Object {g} not found.");
            else da.Set(0, o);
        }
    }

    [Node("tekla.model.highlight", "Select In Tekla", "Tekla Model", "Select", Description = "Selects (highlights) objects in the Tekla model view.", Keywords = "highlight show zoom selection")]
    public sealed class SelectInTeklaNode : TeklaReadNode
    {
        protected override void DefinePorts()
        {
            AddInput<TSM.ModelObject>("Objects", "O", "Objects to select", Access.Tree);
            AddInput<bool>("Run", "Run", "Select when true", Access.Tree, true);
        }

        protected override void Solve(SolveAccess da)
        {
            if (!(da.GetTree(1).FirstItem is bool run) || !run) return;
            Require();
            var list = new ArrayList();
            foreach (var o in da.GetTree(0).AllData())
                if (ValueConverter.TryConvert<TSM.ModelObject>(o, out var mo) && mo != null) list.Add(mo);
            new TSMUI.ModelObjectSelector().Select(list);
        }
    }

    [Node("tekla.model.deconstructpart", "Deconstruct Part", "Tekla Model", "Properties", Description = "Main properties and geometry of a part.", Keywords = "properties profile material info explode")]
    public sealed class DeconstructPartNode : TeklaReadNode
    {
        protected override void DefinePorts()
        {
            AddInput<TSM.Part>("Part", "P", "Part");
            AddOutput<string>("GUID", "G", "GUID");
            AddOutput<string>("Type", "T", "Object type");
            AddOutput<string>("Profile", "Pr", "Profile");
            AddOutput<string>("Material", "Mat", "Material");
            AddOutput<string>("Class", "Cl", "Class");
            AddOutput<string>("Name", "N", "Name");
            AddOutput<string>("Part Prefix", "PP", "Part prefix");
            AddOutput<string>("Assembly Prefix", "AP", "Assembly prefix");
            AddOutput<Point3>("Start", "S", "Start point (beams)");
            AddOutput<Point3>("End", "E", "End point (beams)");
            AddOutput<Point3>("Contour", "C", "Contour points (plates, polybeams)", Access.List);
            AddOutput<Plane3>("Coordinate System", "CS", "Part coordinate system");
            AddOutput<Line3>("Center Line", "CL", "Center line (first to last point)");
            AddOutput<Point3>("Box Min", "Min", "Solid bounding box minimum");
            AddOutput<Point3>("Box Max", "Max", "Solid bounding box maximum");
        }

        protected override void Solve(SolveAccess da)
        {
            Require();
            var p = da.Get<TSM.Part>(0);
            da.Set(0, p.Identifier.GUID.ToString());
            da.Set(1, p.GetType().Name);
            da.Set(2, p.Profile.ProfileString);
            da.Set(3, p.Material.MaterialString);
            da.Set(4, p.Class);
            da.Set(5, p.Name);
            da.Set(6, p.PartNumber.Prefix);
            da.Set(7, p.AssemblyNumber.Prefix);
            if (p is TSM.Beam b) { da.Set(8, TeklaLibrary.P(b.StartPoint)); da.Set(9, TeklaLibrary.P(b.EndPoint)); }
            if (p is TSM.ContourPlate cp) da.SetList(10, TeklaContext.Enumerate<T3D.Point>(cp.Contour.ContourPoints.GetEnumerator()).Select(TeklaLibrary.P).ToList());
            if (p is TSM.PolyBeam pb) da.SetList(10, TeklaContext.Enumerate<T3D.Point>(pb.Contour.ContourPoints.GetEnumerator()).Select(TeklaLibrary.P).ToList());
            da.Set(11, TeklaLibrary.Cs(p.GetCoordinateSystem()));
            var cl = p.GetCenterLine(false);
            if (cl != null && cl.Count >= 2) da.Set(12, new Line3(TeklaLibrary.P((T3D.Point)cl[0]), TeklaLibrary.P((T3D.Point)cl[cl.Count - 1])));
            var solid = p.GetSolid();
            if (solid != null) { da.Set(13, TeklaLibrary.P(solid.MinimumPoint)); da.Set(14, TeklaLibrary.P(solid.MaximumPoint)); }
        }
    }


    [Node("tekla.model.reportproperty", "Report Property", "Tekla Model", "Properties", Description = "Reads a report property (template attribute) such as LENGTH, WEIGHT, ASSEMBLY_POS.", Keywords = "template attribute length weight position read")]
    public sealed class ReportPropertyNode : TeklaReadNode
    {
        protected override void DefinePorts()
        {
            AddInput<TSM.ModelObject>("Object", "O", "Model object");
            AddInput<string>("Property", "P", "Report property name", Access.Item, "LENGTH");
            AddInput<PropertyKind>("Kind", "K", "Text, Number, Integer", Access.Item, "Number");
            AddOutput<object>("Value", "V", "Property value");
            AddOutput<bool>("Found", "F", "Property exists");
        }

        protected override void Solve(SolveAccess da)
        {
            Require();
            var o = da.Get<TSM.ModelObject>(0);
            var name = da.Get<string>(1);
            bool ok;
            switch (da.Get<PropertyKind>(2))
            {
                case PropertyKind.Text: { string v = ""; ok = o.GetReportProperty(name, ref v); if (ok) da.Set(0, v); break; }
                case PropertyKind.Integer: { int v = 0; ok = o.GetReportProperty(name, ref v); if (ok) da.Set(0, v); break; }
                default: { double v = 0; ok = o.GetReportProperty(name, ref v); if (ok) da.Set(0, v); break; }
            }
            da.Set(1, ok);
        }
    }

    [Node("tekla.model.getuda", "Get User Attribute", "Tekla Model", "Properties", Description = "Reads a user-defined attribute (UDA).", Keywords = "uda user property read")]
    public sealed class GetUserAttributeNode : TeklaReadNode, Parametrus.Core.Hosting.IHostBakeNode, Parametrus.Core.Hosting.IHostReadsFirst
    {
        protected override void DefinePorts()
        {
            AddInput<TSM.ModelObject>("Object", "O", "Model object");
            AddInput<string>("Name", "N", "Attribute name", Access.Item, "comment");
            AddInput<PropertyKind>("Kind", "K", "Text, Number, Integer", Access.Item, "Text");
            AddOutput<object>("Value", "V", "Value");
            AddOutput<bool>("Found", "F", "Attribute has a value");
        }

        protected override void Solve(SolveAccess da)
        {
            Require();
            var o = da.Get<TSM.ModelObject>(0);
            var name = da.Get<string>(1);
            bool ok;
            switch (da.Get<PropertyKind>(2))
            {
                case PropertyKind.Integer: { int v = 0; ok = o.GetUserProperty(name, ref v); if (ok) da.Set(0, v); break; }
                case PropertyKind.Number: { double v = 0; ok = o.GetUserProperty(name, ref v); if (ok) da.Set(0, v); break; }
                default: { string v = ""; ok = o.GetUserProperty(name, ref v); if (ok) da.Set(0, v); break; }
            }
            da.Set(1, ok);
        }
    }

    [Node("tekla.model.setuda", "Set User Attribute", "Tekla Model", "Properties", Description = "Writes a user-defined attribute (UDA).", Keywords = "uda user property write")]
    public sealed class SetUserAttributeNode : TeklaReadNode, Parametrus.Core.Hosting.IHostBakeNode
    {
        private bool _changed;

        protected override void DefinePorts()
        {
            AddInput<TSM.ModelObject>("Object", "O", "Model object");
            AddInput<string>("Name", "N", "Attribute name", Access.Item, "comment");
            AddInput<object>("Value", "V", "Value (int, number or text)");
            AddInput<bool>("Run", "Run", "Write when true", Access.Item, false);
            AddOutput<TSM.ModelObject>("Object", "O", "Model object");
            AddOutput<bool>("Success", "S", "Value written");
        }

        protected override void BeforeSolve() { base.BeforeSolve(); _changed = false; }

        protected override void Solve(SolveAccess da)
        {
            var o = da.Get<TSM.ModelObject>(0);
            da.Set(0, o);
            if (!da.GetOrDefault(3, false)) return;
            Require();
            var name = da.Get<string>(1);
            var v = da.GetRaw(2);
            bool ok;
            switch (v)
            {
                case int i: ok = o.SetUserProperty(name, i); break;
                case double d: ok = o.SetUserProperty(name, d); break;
                case bool b: ok = o.SetUserProperty(name, b ? 1 : 0); break;
                default: ok = o.SetUserProperty(name, DisplayFormatter.Format(v)); break;
            }
            _changed |= ok;
            da.Set(1, ok);
        }

        protected override void AfterSolve()
        {
            if (_changed) TeklaContext.Model.CommitChanges();
            base.AfterSolve();
        }
    }

    [Node("tekla.model.modifypart", "Modify Part", "Tekla Model", "Properties", Description = "Changes properties of existing parts (only connected/set inputs are applied).", Keywords = "change edit update profile material class")]
    public sealed class ModifyPartNode : TeklaReadNode
    {
        private bool _changed;

        protected override void DefinePorts()
        {
            AddInput<TSM.Part>("Part", "P", "Part");
            AddInput<string>("Profile", "Pr", "New profile", Access.Item, null, optional: true);
            AddInput<string>("Material", "Mat", "New material", Access.Item, null, optional: true);
            AddInput<string>("Class", "Cl", "New class", Access.Item, null, optional: true);
            AddInput<string>("Name", "N", "New name", Access.Item, null, optional: true);
            AddInput<string>("Part Prefix", "PP", "New part prefix", Access.Item, null, optional: true);
            AddInput<string>("Assembly Prefix", "AP", "New assembly prefix", Access.Item, null, optional: true);
            AddInput<bool>("Run", "Run", "Apply when true", Access.Item, false);
            AddOutput<TSM.Part>("Part", "P", "Part");
        }

        protected override void BeforeSolve() { base.BeforeSolve(); _changed = false; }

        protected override void Solve(SolveAccess da)
        {
            var p = da.Get<TSM.Part>(0);
            da.Set(0, p);
            if (!da.GetOrDefault(7, false)) return;
            Require();
            if (da.TryGet<string>(1, out var pr) && pr != null) p.Profile.ProfileString = pr;
            if (da.TryGet<string>(2, out var m) && m != null) p.Material.MaterialString = m;
            if (da.TryGet<string>(3, out var c) && c != null) p.Class = c;
            if (da.TryGet<string>(4, out var n) && n != null) p.Name = n;
            if (da.TryGet<string>(5, out var pp) && pp != null) p.PartNumber.Prefix = pp;
            if (da.TryGet<string>(6, out var ap) && ap != null) p.AssemblyNumber.Prefix = ap;
            if (!p.Modify()) da.Error("Modify failed.");
            else _changed = true;
        }

        protected override void AfterSolve()
        {
            if (_changed) TeklaContext.Model.CommitChanges();
            base.AfterSolve();
        }
    }

    [Node("tekla.model.delete", "Delete Objects", "Tekla Model", "Model", Description = "Deletes model objects when Run is true.", Keywords = "remove erase")]
    public sealed class DeleteObjectsNode : TeklaReadNode
    {
        protected override void DefinePorts()
        {
            AddInput<TSM.ModelObject>("Objects", "O", "Objects to delete", Access.List);
            AddInput<bool>("Run", "Run", "Delete when true (use a Button)", Access.Item, false);
            AddOutput<int>("Deleted", "N", "Number of deleted objects");
        }

        protected override void Solve(SolveAccess da)
        {
            if (!da.GetOrDefault(1, false)) { da.Set(0, 0); return; }
            Require();
            int n = 0;
            foreach (var o in da.GetList<TSM.ModelObject>(0)) if (o != null && o.Delete()) n++;
            TeklaContext.Model.CommitChanges();
            da.Set(0, n);
        }
    }

    [Node("tekla.model.assembly", "Assembly Info", "Tekla Model", "Assemblies", Description = "Assembly, main part and secondaries of a part or assembly.", Keywords = "assembly main secondary members")]
    public sealed class AssemblyInfoNode : TeklaReadNode
    {
        protected override void DefinePorts()
        {
            AddInput<TSM.ModelObject>("Object", "O", "Part or assembly");
            AddOutput<TSM.Assembly>("Assembly", "A", "Assembly");
            AddOutput<TSM.ModelObject>("Main Part", "M", "Main part");
            AddOutput<TSM.ModelObject>("Secondaries", "S", "Secondary parts", Access.List);
            AddOutput<string>("Position", "Pos", "Assembly position (ASSEMBLY_POS)");
        }

        protected override void Solve(SolveAccess da)
        {
            Require();
            var o = da.Get<TSM.ModelObject>(0);
            var a = o as TSM.Assembly ?? (o as TSM.Part)?.GetAssembly();
            if (a == null) throw new SkipIterationException("Object has no assembly.");
            da.Set(0, a);
            da.Set(1, a.GetMainPart());
            da.SetList(2, TeklaContext.Enumerate<TSM.ModelObject>(a.GetSecondaries().GetEnumerator()).ToList());
            string pos = "";
            a.GetReportProperty("ASSEMBLY_POS", ref pos);
            da.Set(3, pos);
        }
    }

    [Node("tekla.model.addtoassembly", "Add To Assembly", "Tekla Model", "Assemblies", Description = "Adds parts as secondaries to the assembly of a main part (Run = true).", Keywords = "assembly weld attach combine")]
    public sealed class AddToAssemblyNode : TeklaReadNode
    {
        protected override void DefinePorts()
        {
            AddInput<TSM.Part>("Main Part", "M", "Part whose assembly is extended");
            AddInput<TSM.Part>("Parts", "P", "Parts to add", Access.List);
            AddInput<bool>("Run", "Run", "Apply when true", Access.Item, false);
            AddOutput<TSM.Assembly>("Assembly", "A", "Assembly");
        }

        protected override void Solve(SolveAccess da)
        {
            var main = da.Get<TSM.Part>(0);
            var asm = main.GetAssembly();
            if (da.GetOrDefault(2, false))
            {
                Require();
                foreach (var p in da.GetList<TSM.Part>(1)) if (p != null) asm.Add(p);
                if (!asm.Modify()) da.Error("Assembly could not be modified.");
                TeklaContext.Model.CommitChanges();
            }
            da.Set(0, asm);
        }
    }

    [Node("tekla.model.gridinfo", "Deconstruct Grid", "Tekla Model", "Reference", Description = "Coordinates, labels and intersection points of a grid.", Keywords = "grid axes levels points intersections")]
    public sealed class DeconstructGridNode : TeklaReadNode
    {
        protected override void DefinePorts()
        {
            AddInput<TSM.Grid>("Grid", "G", "Grid object");
            AddOutput<double>("X", "X", "Absolute X coordinates", Access.List);
            AddOutput<double>("Y", "Y", "Absolute Y coordinates", Access.List);
            AddOutput<double>("Z", "Z", "Absolute Z levels", Access.List);
            AddOutput<string>("Labels X", "LX", "Labels X", Access.List);
            AddOutput<string>("Labels Y", "LY", "Labels Y", Access.List);
            AddOutput<string>("Labels Z", "LZ", "Labels Z", Access.List);
            AddOutput<Point3>("Intersections", "P", "Points per level {z}{x}(y)", Access.Tree);
        }

        protected override void Solve(SolveAccess da)
        {
            Require();
            var g = da.Get<TSM.Grid>(0);
            var o = TeklaLibrary.P(g.Origin);
            var xs = TeklaContext.ParseCoordinateList(g.CoordinateX);
            var ys = TeklaContext.ParseCoordinateList(g.CoordinateY);
            var zs = TeklaContext.ParseCoordinateList(g.CoordinateZ);
            da.SetList(0, xs.Select(x => x + o.X)); da.SetList(1, ys.Select(y => y + o.Y)); da.SetList(2, zs.Select(z => z + o.Z));
            var split = new[] { ' ' };
            da.SetList(3, (g.LabelX ?? "").Split(split, StringSplitOptions.RemoveEmptyEntries));
            da.SetList(4, (g.LabelY ?? "").Split(split, StringSplitOptions.RemoveEmptyEntries));
            da.SetList(5, (g.LabelZ ?? "").Split(split, StringSplitOptions.RemoveEmptyEntries));
            var t = new DataTree();
            for (int k = 0; k < zs.Count; k++)
                for (int i = 0; i < xs.Count; i++)
                    foreach (var y in ys) t.Add(new Point3(o.X + xs[i], o.Y + y, o.Z + zs[k]), new DataPath(k, i));
            da.SetTree(6, t);
        }
    }

    [Node("tekla.model.workplane", "Work Plane", "Tekla Model", "Model", Description = "The current work plane of the model view as plane.", Keywords = "ucs transformation plane local coordinate")]
    public sealed class WorkPlaneNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<bool>("Refresh", "R", "Any change re-reads the work plane", Access.Item, null, optional: true);
            AddOutput<Plane3>("Plane", "P", "Work plane in global coordinates");
        }

        protected override void Solve(SolveAccess da)
        {
            if (!TeklaContext.IsConnected) throw new InvalidOperationException("Not connected to Tekla Structures.");
            var tp = TeklaContext.Model.GetWorkPlaneHandler().GetCurrentTransformationPlane();
            var m = tp.TransformationMatrixToGlobal;
            var o = m.Transform(new T3D.Point(0, 0, 0));
            var x = m.Transform(new T3D.Point(1, 0, 0));
            var y = m.Transform(new T3D.Point(0, 1, 0));
            da.Set(0, new Plane3(TeklaLibrary.P(o), TeklaLibrary.P(x) - TeklaLibrary.P(o), TeklaLibrary.P(y) - TeklaLibrary.P(o)));
        }
    }
}
