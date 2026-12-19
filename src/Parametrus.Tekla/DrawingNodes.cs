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
using Tekla.Structures;
using T3D = Tekla.Structures.Geometry3d;
using TSD = Tekla.Structures.Drawing;
using TSM = Tekla.Structures.Model;

namespace Parametrus.Tekla
{
    internal static class Dwg
    {
        public static void Require()
        {
            if (!TeklaContext.IsConnected) throw new InvalidOperationException("Not connected to Tekla Structures.");
            if (!TeklaContext.Drawings.GetConnectionStatus()) throw new InvalidOperationException("No connection to the Tekla drawing editor.");
        }

        public static IEnumerable<T> Enumerate<T>(TSD.DrawingObjectEnumerator e)
        {
            if (e == null) yield break;
            while (e.MoveNext()) if (e.Current is T t) yield return t;
        }

        public static TSD.Drawing DrawingOf(TSD.DrawingObject o) => o.GetDrawing();

        /// <summary>Converts a model point (global) into the local coordinates of a view.</summary>
        public static T3D.Point ToView(TSD.View v, Point3 p)
        {
            var m = T3D.MatrixFactory.ToCoordinateSystem(v.DisplayCoordinateSystem);
            return m.Transform(TeklaLibrary.P(p));
        }

        public static void Commit(TSD.DrawingObject o)
        {
            try { o.GetDrawing()?.CommitChanges(); } catch { /* drawing closed */ }
        }
    }

    /// <summary>Base for nodes creating drawing objects: objects of the previous run are deleted before new ones are created.</summary>
    public abstract class DrawingCreateNode : Node
    {
        private readonly List<TSD.DrawingObject> _created = new List<TSD.DrawingObject>();
        private int _runIndex;
        private bool _ranAny;
        private readonly HashSet<TSD.Drawing> _touched = new HashSet<TSD.Drawing>();

        protected sealed override void DefinePorts()
        {
            DefineInputs();
            _runIndex = Inputs.Count;
            AddInput<bool>("Run", "Run", "Create when true (previous objects of this node are replaced)", Access.Item, true);
            DefineOutputs();
        }

        protected abstract void DefineInputs();
        protected abstract void DefineOutputs();
        protected abstract IEnumerable<TSD.DrawingObject> Create(SolveAccess da);

        protected override void BeforeSolve()
        {
            _ranAny = false;
            _touched.Clear();
        }

        protected override void Solve(SolveAccess da)
        {
            if (!da.GetOrDefault(_runIndex, false)) return;
            Dwg.Require();
            if (!_ranAny)
            {
                foreach (var o in _created) { try { o.Delete(); _touched.Add(o.GetDrawing()); } catch { } }
                _created.Clear();
                _ranAny = true;
            }
            foreach (var o in Create(da))
            {
                _created.Add(o);
                try { _touched.Add(o.GetDrawing()); } catch { }
            }
        }

        protected override void AfterSolve()
        {
            foreach (var d in _touched.Where(d => d != null)) { try { d.CommitChanges(); } catch { } }
        }

        public override void OnDuplicated() => _created.Clear();
    }

    public enum DrawingKind { All, GA, SinglePart, Assembly, CastUnit, Multi }

    [Node("tekla.drawing.list", "Drawings", "Tekla Drawing", "Drawings", Description = "All drawings of the model, filtered by type.", Keywords = "list get document sheets")]
    public sealed class DrawingListNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<DrawingKind>("Type", "T", "All, GA, SinglePart, Assembly, CastUnit, Multi", Access.Item, "All");
            AddInput<bool>("Refresh", "R", "Any change re-reads the drawing list", Access.Item, null, optional: true);
            AddOutput<TSD.Drawing>("Drawings", "D", "Drawings", Access.List);
        }

        protected override void Solve(SolveAccess da)
        {
            Dwg.Require();
            var kind = da.Get<DrawingKind>(0);
            var res = new List<TSD.Drawing>();
            var e = TeklaContext.Drawings.GetDrawings();
            while (e.MoveNext())
            {
                var d = e.Current;
                bool ok;
                switch (kind)
                {
                    case DrawingKind.GA: ok = d is TSD.GADrawing; break;
                    case DrawingKind.SinglePart: ok = d is TSD.SinglePartDrawing; break;
                    case DrawingKind.Assembly: ok = d is TSD.AssemblyDrawing; break;
                    case DrawingKind.CastUnit: ok = d is TSD.CastUnitDrawing; break;
                    case DrawingKind.Multi: ok = d is TSD.MultiDrawing; break;
                    default: ok = true; break;
                }
                if (ok) res.Add(d);
            }
            da.SetList(0, res);
        }
    }

    [Node("tekla.drawing.active", "Active Drawing", "Tekla Drawing", "Drawings", Description = "The drawing currently open in the drawing editor.", Keywords = "open current")]
    public sealed class ActiveDrawingNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<bool>("Refresh", "R", "Any change re-reads", Access.Item, null, optional: true);
            AddOutput<TSD.Drawing>("Drawing", "D", "Active drawing");
        }

        protected override void Solve(SolveAccess da)
        {
            Dwg.Require();
            var d = TeklaContext.Drawings.GetActiveDrawing();
            if (d == null) da.Remark("No drawing is open.");
            else da.Set(0, d);
        }
    }

    [Node("tekla.drawing.deconstruct", "Deconstruct Drawing", "Tekla Drawing", "Drawings", Description = "Name, titles, mark, type and sheet of a drawing.", Keywords = "properties info title")]
    public sealed class DeconstructDrawingNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<TSD.Drawing>("Drawing", "D", "Drawing");
            AddOutput<string>("Name", "N", "Name");
            AddOutput<string>("Mark", "M", "Drawing mark");
            AddOutput<string>("Title 1", "T1", "Title 1");
            AddOutput<string>("Title 2", "T2", "Title 2");
            AddOutput<string>("Title 3", "T3", "Title 3");
            AddOutput<string>("Type", "Ty", "Drawing type");
            AddOutput<double>("Sheet Width", "W", "Sheet width");
            AddOutput<double>("Sheet Height", "H", "Sheet height");
            AddOutput<TSD.View>("Views", "V", "Views on the sheet", Access.List);
        }

        protected override void Solve(SolveAccess da)
        {
            Dwg.Require();
            var d = da.Get<TSD.Drawing>(0);
            da.Set(0, d.Name); da.Set(1, d.Mark); da.Set(2, d.Title1); da.Set(3, d.Title2); da.Set(4, d.Title3);
            da.Set(5, d.GetType().Name);
            var sheet = d.GetSheet();
            da.Set(6, sheet.Width); da.Set(7, sheet.Height);
            da.SetList(8, Dwg.Enumerate<TSD.View>(sheet.GetAllViews()).ToList());
        }
    }

    [Node("tekla.drawing.open", "Open Drawing", "Tekla Drawing", "Drawings", Description = "Opens a drawing in the drawing editor (Run = true).", Keywords = "activate show")]
    public sealed class OpenDrawingNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<TSD.Drawing>("Drawing", "D", "Drawing");
            AddInput<bool>("Visible", "V", "Show the drawing (false = open in background)", Access.Item, true);
            AddInput<bool>("Run", "Run", "Open when true", Access.Item, false);
            AddOutput<bool>("Opened", "OK", "Drawing opened");
        }

        protected override void Solve(SolveAccess da)
        {
            var d = da.Get<TSD.Drawing>(0);
            if (!da.GetOrDefault(2, false)) return;
            Dwg.Require();
            da.Set(0, TeklaContext.Drawings.SetActiveDrawing(d, da.GetOrDefault(1, true)));
        }
    }

    [Node("tekla.drawing.close", "Close Drawing", "Tekla Drawing", "Drawings", Description = "Closes the active drawing (optionally saving).", Keywords = "save exit")]
    public sealed class CloseDrawingNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<bool>("Save", "S", "Save before closing", Access.Item, true);
            AddInput<bool>("Run", "Run", "Close when true", Access.Item, false);
            AddOutput<bool>("Closed", "OK", "Closed");
        }

        protected override void Solve(SolveAccess da)
        {
            if (!da.GetOrDefault(1, false)) return;
            Dwg.Require();
            da.Set(0, TeklaContext.Drawings.CloseActiveDrawing(da.GetOrDefault(0, true)));
        }
    }

    public enum CreateDrawingKind { GA, SinglePart, Assembly }

    [Node("tekla.drawing.create", "Create Drawing", "Tekla Drawing", "Drawings",
        Description = "Creates a GA, single-part or assembly drawing using a saved drawing property file.",
        Keywords = "new ga single part assembly workshop drawing")]
    public sealed class CreateDrawingNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<CreateDrawingKind>("Type", "T", "GA, SinglePart, Assembly", Access.Item, "SinglePart");
            AddInput<TSM.ModelObject>("Object", "O", "Part (single part) or part/assembly (assembly drawing); ignored for GA", Access.Item, null, optional: true);
            AddInput<string>("Attributes", "A", "Drawing property file", Access.Item, "standard");
            AddInput<string>("Name", "N", "Drawing name (GA)", Access.Item, null, optional: true);
            AddInput<bool>("Run", "Run", "Create when true (use a Button)", Access.Item, false);
            AddOutput<TSD.Drawing>("Drawing", "D", "Created drawing");
        }

        protected override void Solve(SolveAccess da)
        {
            if (!da.GetOrDefault(4, false)) return;
            Dwg.Require();
            var attr = da.GetOrDefault(2, "standard");
            TSD.Drawing d;
            switch (da.Get<CreateDrawingKind>(0))
            {
                case CreateDrawingKind.GA:
                    d = new TSD.GADrawing(attr);
                    break;
                case CreateDrawingKind.Assembly:
                {
                    var o = da.Get<TSM.ModelObject>(1);
                    var asm = o as TSM.Assembly ?? (o as TSM.Part)?.GetAssembly() ?? throw new SkipIterationException("Object has no assembly.");
                    d = new TSD.AssemblyDrawing(asm.Identifier, attr);
                    break;
                }
                default:
                {
                    var o = da.Get<TSM.ModelObject>(1);
                    if (!(o is TSM.Part)) throw new SkipIterationException("Single part drawings need a part.");
                    d = new TSD.SinglePartDrawing(o.Identifier, attr);
                    break;
                }
            }
            if (da.TryGet<string>(3, out var name) && !string.IsNullOrEmpty(name)) d.Name = name;
            if (!d.Insert()) { da.Error("Drawing could not be created."); return; }
            da.Set(0, d);
        }
    }

    [Node("tekla.drawing.deconstructview", "Deconstruct View", "Tekla Drawing", "Views", Description = "Origin, scale, size and coordinate systems of a view.", Keywords = "view properties scale")]
    public sealed class DeconstructViewNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<TSD.View>("View", "V", "Drawing view");
            AddOutput<string>("Name", "N", "View name");
            AddOutput<string>("Type", "T", "View type");
            AddOutput<double>("Scale", "S", "Scale (1:S)");
            AddOutput<Point3>("Origin", "O", "Origin on the sheet");
            AddOutput<double>("Width", "W", "Width on sheet");
            AddOutput<double>("Height", "H", "Height on sheet");
            AddOutput<Plane3>("View System", "VCS", "View coordinate system (model)");
            AddOutput<Plane3>("Display System", "DCS", "Display coordinate system (model)");
            AddOutput<Point3>("Box Min", "Min", "Restriction box minimum (view coordinates)");
            AddOutput<Point3>("Box Max", "Max", "Restriction box maximum (view coordinates)");
        }

        protected override void Solve(SolveAccess da)
        {
            Dwg.Require();
            var v = da.Get<TSD.View>(0);
            da.Set(0, v.Name); da.Set(1, v.ViewType.ToString()); da.Set(2, v.Attributes.Scale);
            da.Set(3, TeklaLibrary.P(v.Origin)); da.Set(4, v.Width); da.Set(5, v.Height);
            da.Set(6, TeklaLibrary.Cs(v.ViewCoordinateSystem)); da.Set(7, TeklaLibrary.Cs(v.DisplayCoordinateSystem));
            if (v.RestrictionBox != null) { da.Set(8, TeklaLibrary.P(v.RestrictionBox.MinPoint)); da.Set(9, TeklaLibrary.P(v.RestrictionBox.MaxPoint)); }
        }
    }

    [Node("tekla.drawing.modifyview", "Modify View", "Tekla Drawing", "Views", Description = "Changes scale and/or sheet position of a view.", Keywords = "scale move position")]
    public sealed class ModifyViewNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<TSD.View>("View", "V", "Drawing view");
            AddInput<double>("Scale", "S", "New scale (1:S)", Access.Item, null, optional: true);
            AddInput<Point3>("Origin", "O", "New origin on the sheet", Access.Item, null, optional: true);
            AddInput<string>("Attributes", "A", "View property file to load", Access.Item, null, optional: true);
            AddInput<bool>("Run", "Run", "Apply when true", Access.Item, false);
            AddOutput<TSD.View>("View", "V", "View");
        }

        protected override void Solve(SolveAccess da)
        {
            var v = da.Get<TSD.View>(0);
            da.Set(0, v);
            if (!da.GetOrDefault(4, false)) return;
            Dwg.Require();
            if (da.TryGet<string>(3, out var a) && !string.IsNullOrEmpty(a)) v.Attributes.LoadAttributes(a);
            if (da.TryGet<double>(1, out var s) && s > 0) v.Attributes.Scale = s;
            if (da.TryGet<Point3>(2, out var o)) v.Origin = TeklaLibrary.P(o);
            if (!v.Modify()) da.Error("View could not be modified.");
            else Dwg.Commit(v);
        }
    }

    [Node("tekla.drawing.createview", "Create View", "Tekla Drawing", "Views",
        Description = "Creates a view on a drawing sheet from a model plane and a restriction box (local coordinates of the plane).",
        Keywords = "section plan elevation new view")]
    public sealed class CreateViewNode : DrawingCreateNode
    {
        protected override void DefineInputs()
        {
            AddInput<TSD.Drawing>("Drawing", "D", "Drawing (usually GA)");
            AddInput<Plane3>("Plane", "P", "View plane in model coordinates (looking along -Z of the plane)", Access.Item, Plane3.WorldXY);
            AddInput<Point3>("Box Min", "Min", "Restriction box minimum in plane coordinates", Access.Item, new Point3(-10000, -10000, -500));
            AddInput<Point3>("Box Max", "Max", "Restriction box maximum in plane coordinates", Access.Item, new Point3(10000, 10000, 500));
            AddInput<double>("Scale", "S", "Scale (1:S)", Access.Item, 50.0);
            AddInput<string>("Attributes", "A", "View property file", Access.Item, null, optional: true);
            AddInput<string>("Name", "N", "View name", Access.Item, null, optional: true);
            AddInput<Point3>("Origin", "O", "Position on the sheet", Access.Item, null, optional: true);
        }

        protected override void DefineOutputs() => AddOutput<TSD.View>("View", "V", "Created view");

        protected override IEnumerable<TSD.DrawingObject> Create(SolveAccess da)
        {
            var d = da.Get<TSD.Drawing>(0);
            var pl = TeklaLibrary.Cs(da.Get<Plane3>(1));
            var box = new T3D.AABB(TeklaLibrary.P(da.Get<Point3>(2)), TeklaLibrary.P(da.Get<Point3>(3)));
            var v = new TSD.View(d.GetSheet(), pl, pl, box);
            if (da.TryGet<string>(5, out var a) && !string.IsNullOrEmpty(a)) v.Attributes.LoadAttributes(a);
            v.Attributes.Scale = da.Get<double>(4);
            if (da.TryGet<string>(6, out var n) && !string.IsNullOrEmpty(n)) v.Name = n;
            if (da.TryGet<Point3>(7, out var o)) v.Origin = TeklaLibrary.P(o);
            if (!v.Insert()) { da.Error("View could not be created."); yield break; }
            da.Set(0, v);
            yield return v;
        }
    }

    public enum DrawingObjectKind { Part, Bolt, Weld, Any }

    [Node("tekla.drawing.objectsinview", "Objects In View", "Tekla Drawing", "Views", Description = "Drawing objects (parts, bolts, welds) shown in a view and their model objects.", Keywords = "parts in view model objects")]
    public sealed class ObjectsInViewNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<TSD.View>("View", "V", "Drawing view");
            AddInput<DrawingObjectKind>("Type", "T", "Part, Bolt, Weld, Any", Access.Item, "Part");
            AddOutput<TSD.ModelObject>("Drawing Objects", "DO", "Objects in the drawing", Access.List);
            AddOutput<TSM.ModelObject>("Model Objects", "MO", "Corresponding model objects", Access.List);
        }

        protected override void Solve(SolveAccess da)
        {
            Dwg.Require();
            var v = da.Get<TSD.View>(0);
            var kind = da.Get<DrawingObjectKind>(1);
            var objs = Dwg.Enumerate<TSD.ModelObject>(v.GetModelObjects()).Where(o =>
                kind == DrawingObjectKind.Any ||
                (kind == DrawingObjectKind.Part && o is TSD.Part) ||
                (kind == DrawingObjectKind.Bolt && o is TSD.Bolt) ||
                (kind == DrawingObjectKind.Weld && o is TSD.Weld)).ToList();
            da.SetList(0, objs);
            da.SetList(1, objs.Select(o => TeklaContext.Model.SelectModelObject(o.ModelIdentifier)).ToList());
        }
    }

    [Node("tekla.drawing.dimension", "Dimension Line", "Tekla Drawing", "Annotation",
        Description = "Creates a straight dimension set through points (model coordinates) in a view.",
        Keywords = "dimension measure chain")]
    public sealed class DimensionNode : DrawingCreateNode
    {
        protected override void DefineInputs()
        {
            AddInput<TSD.View>("View", "V", "Drawing view");
            AddInput<Point3>("Points", "P", "Points to dimension (model coordinates)", Access.List);
            AddInput<Vector3>("Direction", "D", "Offset direction of the dimension line (view coordinates)", Access.Item, new Vector3(0, 1, 0));
            AddInput<double>("Distance", "Dist", "Distance of the dimension line from the points (paper mm)", Access.Item, 10.0);
            AddInput<string>("Attributes", "A", "Dimension property file", Access.Item, "standard", optional: true);
            AddInput<bool>("View Coordinates", "VC", "Points are already in view coordinates", Access.Item, false, optional: true);
        }

        protected override void DefineOutputs() => AddOutput<TSD.StraightDimensionSet>("Dimension", "D", "Dimension set");

        protected override IEnumerable<TSD.DrawingObject> Create(SolveAccess da)
        {
            var v = da.Get<TSD.View>(0);
            var pts = da.GetList<Point3>(1);
            if (pts.Count < 2) throw new SkipIterationException("At least 2 points required.");
            bool local = da.GetOrDefault(5, false);
            var list = new TSD.PointList();
            foreach (var p in pts) list.Add(local ? TeklaLibrary.P(p) : Dwg.ToView(v, p));
            var attr = new TSD.StraightDimensionSet.StraightDimensionSetAttributes((TSD.ModelObject)null, da.GetOrDefault(4, "standard"));
            var set = new TSD.StraightDimensionSetHandler().CreateDimensionSet(v, list, TeklaLibrary.V(da.Get<Vector3>(2)), da.Get<double>(3), attr);
            if (set == null) { da.Error("Dimension could not be created."); yield break; }
            da.Set(0, set);
            yield return set;
        }
    }

    [Node("tekla.drawing.mark", "Mark", "Tekla Drawing", "Annotation", Description = "Adds marks to drawing objects (parts, bolts) using a mark property file.", Keywords = "label position mark tag")]
    public sealed class MarkNode : DrawingCreateNode
    {
        protected override void DefineInputs()
        {
            AddInput<TSD.ModelObject>("Object", "O", "Drawing object (from Objects In View)");
            AddInput<string>("Attributes", "A", "Mark property file", Access.Item, "standard", optional: true);
        }

        protected override void DefineOutputs() => AddOutput<TSD.Mark>("Mark", "M", "Created mark");

        protected override IEnumerable<TSD.DrawingObject> Create(SolveAccess da)
        {
            var o = da.Get<TSD.ModelObject>(0);
            var m = new TSD.Mark(o);
            if (da.TryGet<string>(1, out var a) && !string.IsNullOrEmpty(a)) m.Attributes.LoadAttributes(a);
            if (!m.Insert()) { da.Error("Mark could not be created."); yield break; }
            da.Set(0, m);
            yield return m;
        }
    }

    [Node("tekla.drawing.text", "Text", "Tekla Drawing", "Annotation", Description = "Places a text in a view (position in view coordinates).", Keywords = "note label annotation")]
    public sealed class TextNode : DrawingCreateNode
    {
        protected override void DefineInputs()
        {
            AddInput<TSD.ViewBase>("View", "V", "View or sheet");
            AddInput<Point3>("Position", "P", "Insertion point (view coordinates)", Access.Item, Point3.Origin);
            AddInput<string>("Text", "T", "Text");
            AddInput<string>("Attributes", "A", "Text property file", Access.Item, null, optional: true);
        }

        protected override void DefineOutputs() => AddOutput<TSD.Text>("Text", "T", "Created text");

        protected override IEnumerable<TSD.DrawingObject> Create(SolveAccess da)
        {
            var view = da.Get<TSD.ViewBase>(0);
            var t = da.TryGet<string>(3, out var a) && !string.IsNullOrEmpty(a)
                ? new TSD.Text(view, TeklaLibrary.P(da.Get<Point3>(1)), da.Get<string>(2), new TSD.Text.TextAttributes(a))
                : new TSD.Text(view, TeklaLibrary.P(da.Get<Point3>(1)), da.Get<string>(2));
            if (!t.Insert()) { da.Error("Text could not be created."); yield break; }
            da.Set(0, t);
            yield return t;
        }
    }
}
