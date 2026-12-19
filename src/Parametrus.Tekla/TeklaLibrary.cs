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
using Parametrus.Core.Serialization;
using T3D = Tekla.Structures.Geometry3d;
using TSM = Tekla.Structures.Model;
using TSD = Tekla.Structures.Drawing;
using Tekla.Structures;

namespace Parametrus.Tekla
{
    /// <summary>Registers conversions between Parametrus geometry and Tekla types plus preview formatting.</summary>
    public sealed class TeklaLibrary : INodeLibrary
    {
        public string Name => "Tekla";

        public void Initialize()
        {
            ValueConverter.Register(Convert);
            DisplayFormatter.Register(Format);
            ValueSerializer.Register("tsguid", o => o is TSM.ModelObject mo && mo.Identifier.GUID != Guid.Empty,
                o => ((TSM.ModelObject)o).Identifier.GUID.ToString(), s => s /* resolved lazily via converter */);
        }

        internal static Point3 P(T3D.Point p) => new Point3(p.X, p.Y, p.Z);
        internal static T3D.Point P(Point3 p) => new T3D.Point(p.X, p.Y, p.Z);
        internal static Vector3 V(T3D.Vector v) => new Vector3(v.X, v.Y, v.Z);
        internal static T3D.Vector V(Vector3 v) => new T3D.Vector(v.X, v.Y, v.Z);
        internal static Plane3 Cs(T3D.CoordinateSystem cs) => new Plane3(P(cs.Origin), V(cs.AxisX), V(cs.AxisY));
        internal static T3D.CoordinateSystem Cs(Plane3 p) => new T3D.CoordinateSystem(P(p.Origin), V(p.XAxis), V(p.YAxis));

        private static bool Convert(object value, Type target, out object result)
        {
            result = null;

            // Tekla geometry -> Parametrus
            if (target == typeof(Point3) && value is T3D.Point tp) { result = P(tp); return true; }
            if (target == typeof(Vector3) && value is T3D.Point tv) { result = new Vector3(tv.X, tv.Y, tv.Z); return true; }
            if (target == typeof(Line3) && value is T3D.LineSegment ls) { result = new Line3(P(ls.Point1), P(ls.Point2)); return true; }
            if (target == typeof(Plane3) && value is T3D.CoordinateSystem cs) { result = Cs(cs); return true; }
            if (target == typeof(Line3) && value is TSM.Beam beam) { result = new Line3(P(beam.StartPoint), P(beam.EndPoint)); return true; }

            // Parametrus -> Tekla geometry
            if (target == typeof(T3D.Point))
            {
                if (value is Point3 p) { result = P(p); return true; }
                if (value is Vector3 v) { result = new T3D.Point(v.X, v.Y, v.Z); return true; }
                if (value is string s && Point3.TryParse(s, out var ps)) { result = P(ps); return true; }
            }
            if (target == typeof(T3D.Vector))
            {
                if (value is Vector3 v) { result = V(v); return true; }
                if (value is Point3 p) { result = new T3D.Vector(p.X, p.Y, p.Z); return true; }
            }
            if (target == typeof(T3D.LineSegment) && value is Line3 l) { result = new T3D.LineSegment(P(l.Start), P(l.End)); return true; }
            if (target == typeof(T3D.CoordinateSystem) && value is Plane3 pl) { result = Cs(pl); return true; }

            // GUID / identifier -> model object
            if (typeof(TSM.ModelObject).IsAssignableFrom(target))
            {
                TSM.ModelObject mo = null;
                switch (value)
                {
                    case string s when Guid.TryParse(s.Trim(), out var g): mo = TeklaContext.Select(g); break;
                    case Guid g2: mo = TeklaContext.Select(g2); break;
                    case Identifier id: mo = TeklaContext.Model.SelectModelObject(id); break;
                    case TSD.ModelObject dmo: mo = TeklaContext.Model.SelectModelObject(dmo.ModelIdentifier); break;
                }
                if (mo != null && target.IsInstanceOfType(mo)) { result = mo; return true; }
                if (value is TSM.Part part && target == typeof(TSM.Assembly)) { result = part.GetAssembly(); return result != null; }
                return false;
            }
            if (target == typeof(Guid) && value is TSM.ModelObject m) { result = m.Identifier.GUID; return true; }
            if (target == typeof(string) && value is TSM.ModelObject m2 && m2.Identifier.GUID != Guid.Empty) { result = m2.Identifier.GUID.ToString(); return true; }
            return false;
        }

        private static string Format(object o)
        {
            switch (o)
            {
                case T3D.Vector v: return $"<{v.X:0.###}, {v.Y:0.###}, {v.Z:0.###}>";
                case T3D.Point p: return $"({p.X:0.###}, {p.Y:0.###}, {p.Z:0.###})";
                case TSM.Part part: return $"{part.GetType().Name} '{part.Profile?.ProfileString}' {Short(part.Identifier)}";
                case TSM.BoltGroup b: return $"Bolts {b.BoltStandard} M{b.BoltSize:0} {Short(b.Identifier)}";
                case TSM.BaseComponent c: return $"{c.GetType().Name} '{c.Name}' ({c.Number}) {Short(c.Identifier)}";
                case TSM.ModelObject mo: return $"{mo.GetType().Name} {Short(mo.Identifier)}";
                case TSD.Drawing d: return $"{d.GetType().Name} '{d.Name}' {d.Mark}";
                case TSD.View v: return $"View '{v.Name}' 1:{v.Attributes.Scale:0.##}";
                case TSD.ModelObject dm: return $"Drawing {dm.GetType().Name} {dm.ModelIdentifier.ID}";
                case TSD.DrawingObject dobj: return $"Drawing {dobj.GetType().Name}";
            }
            return null;
        }

        private static string Short(Identifier id) => id.GUID == Guid.Empty ? $"#{id.ID}" : "{" + id.GUID.ToString().Substring(0, 8) + "}";
    }

    /// <summary>Access to the running Tekla Structures model and drawing editor.</summary>
    public static class TeklaContext
    {
        private static TSM.Model _model;
        private static TSD.DrawingHandler _drawings;

        public static TSM.Model Model => _model ?? (_model = new TSM.Model());
        public static TSD.DrawingHandler Drawings => _drawings ?? (_drawings = new TSD.DrawingHandler());

        /// <summary>Last exception raised while connecting (null if none) – for diagnostics.</summary>
        public static string LastError { get; private set; }

        public static bool IsConnected
        {
            get
            {
                try { var ok = Model.GetConnectionStatus(); LastError = ok ? null : "GetConnectionStatus() returned false"; return ok; }
                catch (Exception ex)
                {
                    _model = null;
                    var e = ex is System.Reflection.TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                    LastError = e.GetType().Name + ": " + e.Message;
                    return false;
                }
            }
        }

        /// <summary>Text for the status bar when connected: Tekla version and model, e.g. "2026.0, model Hall_A".</summary>
        public static string ConnectionInfo()
        {
            var parts = new List<string>();
            try { var v = TeklaStructuresInfo.GetCurrentProgramVersion(); if (!string.IsNullOrWhiteSpace(v)) parts.Add(v.Trim()); } catch { }
            try
            {
                var name = Model.GetInfo()?.ModelName;
                parts.Add(string.IsNullOrWhiteSpace(name) ? "no model open" : "model " + System.IO.Path.GetFileNameWithoutExtension(name));
            }
            catch { }
            return parts.Count == 0 ? "connected" : string.Join(", ", parts);
        }

        /// <summary>Version and file of the loaded Tekla Open API (the DLLs of one Tekla installation).</summary>
        public static string ApiInfo()
        {
            var a = typeof(TSM.Model).Assembly;
            string loc;
            try { loc = a.Location; } catch { loc = "?"; }
            return $"{a.GetName().Version} ({loc})";
        }

        /// <summary>
        /// Problem text when the loaded Open API belongs to another Tekla version than the running Tekla (no connection then),
        /// otherwise null.
        /// </summary>
        public static string VersionMismatch(string runningVersion)
        {
            var api = typeof(TSM.Model).Assembly.GetName().Version;
            if (api == null || string.IsNullOrWhiteSpace(runningVersion)) return null;
            var m = System.Text.RegularExpressions.Regex.Match(runningVersion, @"(\d{4})(?:\.(\d+))?");
            if (!m.Success) return null;
            if (int.Parse(m.Groups[1].Value) == api.Major) return null;
            return $"Parametrus has loaded the Open API of Tekla {api.Major}.{api.Minor}, but Tekla {m.Value} is running. Close Parametrus and start it again while Tekla {m.Value} is running.";
        }

        public static void EnsureConnected()
        {
            if (!IsConnected) throw new InvalidOperationException("No connection to Tekla Structures. Start Tekla and open a model.");
        }

        public static TSM.ModelObject Select(Guid guid)
        {
            if (guid == Guid.Empty) return null;
            var mo = Model.SelectModelObject(new Identifier(guid));
            return mo != null && mo.Identifier.IsValid() ? mo : null;
        }

        /// <summary>Temporarily switches to the global coordinate system.</summary>
        public static IDisposable GlobalCoordinates()
        {
            var handler = Model.GetWorkPlaneHandler();
            var current = handler.GetCurrentTransformationPlane();
            handler.SetCurrentTransformationPlane(new TSM.TransformationPlane());
            return new Restore(() => handler.SetCurrentTransformationPlane(current));
        }

        /// <summary>Sets <paramref name="plane"/> as the current work plane until disposed.</summary>
        public static IDisposable UsePlane(TSM.TransformationPlane plane)
        {
            var handler = Model.GetWorkPlaneHandler();
            var current = handler.GetCurrentTransformationPlane();
            handler.SetCurrentTransformationPlane(plane);
            return new Restore(() => handler.SetCurrentTransformationPlane(current));
        }

        private sealed class Restore : IDisposable
        {
            private Action _a;
            public Restore(Action a) { _a = a; }
            public void Dispose() { _a?.Invoke(); _a = null; }
        }

        public static IEnumerable<T> Enumerate<T>(IEnumerator e)
        {
            if (e == null) yield break;
            while (e.MoveNext()) if (e.Current is T t) yield return t;
        }

        /// <summary>
        /// Parses Tekla distance lists like "0 4*6000 3000" into absolute positions
        /// (first value absolute, following values are spacings).
        /// </summary>
        public static List<double> ParseCoordinateList(string s)
        {
            var spacings = ParseDistanceList(s);
            var res = new List<double>();
            double acc = 0;
            for (int i = 0; i < spacings.Count; i++)
            {
                acc = i == 0 ? spacings[0] : acc + spacings[i];
                res.Add(acc);
            }
            return res;
        }

        /// <summary>Parses "100 2*80 50" to [100, 80, 80, 50].</summary>
        public static List<double> ParseDistanceList(string s)
        {
            var res = new List<double>();
            if (string.IsNullOrWhiteSpace(s)) return res;
            foreach (var tok in s.Split(new[] { ' ', '\t', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var star = tok.IndexOf('*');
                if (star > 0)
                {
                    var n = int.Parse(tok.Substring(0, star), System.Globalization.CultureInfo.InvariantCulture);
                    var d = double.Parse(tok.Substring(star + 1), System.Globalization.CultureInfo.InvariantCulture);
                    for (int i = 0; i < n; i++) res.Add(d);
                }
                else res.Add(double.Parse(tok, System.Globalization.CultureInfo.InvariantCulture));
            }
            return res;
        }
    }
}
