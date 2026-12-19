// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

namespace TeklaOrientationProbe
{
    public static class Program
    {
        public static int Main(string[] args)
        {
            // Tekla DLLs from the running Tekla Structures (bin and bin\Net48Runtime)
            var bins = new List<string>();
            foreach (var p in System.Diagnostics.Process.GetProcessesByName("TeklaStructures"))
                try { var d = Path.GetDirectoryName(p.MainModule.FileName); bins.Add(Path.Combine(d, "Net48Runtime")); bins.Add(d); } catch { }
            if (bins.Count == 0) { Console.Error.WriteLine("Tekla Structures is not running."); return 2; }
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            {
                var n = new AssemblyName(e.Name).Name;
                if (n.EndsWith(".resources")) return null;
                foreach (var d in bins) { var f = Path.Combine(d, n + ".dll"); if (File.Exists(f)) return Assembly.LoadFrom(f); }
                return null;
            };
            return Probe.Run(args.Length > 0 ? args[0] : "tekla-orientation.json");
        }
    }

    internal static class Probe
    {
        static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int Run(string outFile)
        {
            var model = new Tekla.Structures.Model.Model();
            if (!model.GetConnectionStatus()) { Console.Error.WriteLine("No connection to Tekla Structures (open a model)."); return 3; }
            model.GetWorkPlaneHandler().SetCurrentTransformationPlane(new Tekla.Structures.Model.TransformationPlane());
            var info = model.GetInfo();
            string version = "";
            try { version = Tekla.Structures.TeklaStructuresInfo.GetCurrentProgramVersion(); } catch { }

            var profiles = new[] { "UPE200", "L100*50*8", "L100X50X8", "L100x50x8" };
            var lines = new (string name, double[] s, double[] e, bool column)[]
            {
                ("x",       new[] { 0.0, 0, 0 },  new[] { 3000.0, 0, 0 }, false),
                ("-x",      new[] { 0.0, 0, 0 },  new[] { -3000.0, 0, 0 }, false),
                ("y",       new[] { 0.0, 0, 0 },  new[] { 0.0, 3000, 0 }, false),
                ("xy",      new[] { 0.0, 0, 0 },  new[] { 2000.0, 1000, 0 }, false),
                ("slope",   new[] { 0.0, 0, 0 },  new[] { 2000.0, 0, 1500 }, false),
                ("slope-y", new[] { 0.0, 0, 0 },  new[] { 0.0, -2000, 1500 }, false),
                ("up",      new[] { 0.0, 0, 0 },  new[] { 0.0, 0, 3000 }, true),
                ("up-beam", new[] { 0.0, 0, 0 },  new[] { 0.0, 0, 3000 }, false),
                ("down",    new[] { 0.0, 0, 3000 }, new[] { 0.0, 0, 0 }, false),
            };
            var rotations = new[] { "FRONT", "TOP", "BACK", "BELOW" };
            var positions = new List<(string plane, string depth, double rotOff)> { ("MIDDLE", "MIDDLE", 0) };
            var sb = new StringBuilder();
            sb.Append("{\"tekla\":\"" + version + "\",\"model\":\"" + info.ModelName + "\",\"cases\":[\n");
            bool first = true;
            var created = new List<Tekla.Structures.Model.Beam>();
            foreach (var prof in profiles)
            {
                bool any = false;
                foreach (var ln in lines)
                    foreach (var rot in rotations)
                    {
                        var pos = new List<(string plane, string depth, double rotOff)>(positions);
                        if (ln.name == "x" || ln.name == "slope" || ln.name == "up")
                        {
                            pos.Add(("LEFT", "MIDDLE", 0)); pos.Add(("RIGHT", "MIDDLE", 0));
                            pos.Add(("MIDDLE", "FRONT", 0)); pos.Add(("MIDDLE", "BEHIND", 0));
                            pos.Add(("MIDDLE", "MIDDLE", 30));
                        }
                        foreach (var ps in pos)
                        {
                            var b = new Tekla.Structures.Model.Beam(ln.column ? Tekla.Structures.Model.Beam.BeamTypeEnum.COLUMN : Tekla.Structures.Model.Beam.BeamTypeEnum.BEAM);
                            b.StartPoint = new Tekla.Structures.Geometry3d.Point(ln.s[0], ln.s[1], ln.s[2]);
                            b.EndPoint = new Tekla.Structures.Geometry3d.Point(ln.e[0], ln.e[1], ln.e[2]);
                            b.Profile.ProfileString = prof;
                            b.Material.MaterialString = "S235JR";
                            b.Name = "PARAMETRUS_PROBE";
                            b.Position.Rotation = (Tekla.Structures.Model.Position.RotationEnum)Enum.Parse(typeof(Tekla.Structures.Model.Position.RotationEnum), rot);
                            b.Position.Plane = (Tekla.Structures.Model.Position.PlaneEnum)Enum.Parse(typeof(Tekla.Structures.Model.Position.PlaneEnum), ps.plane);
                            b.Position.Depth = (Tekla.Structures.Model.Position.DepthEnum)Enum.Parse(typeof(Tekla.Structures.Model.Position.DepthEnum), ps.depth);
                            b.Position.RotationOffset = ps.rotOff;
                            if (!b.Insert()) continue;
                            created.Add(b);
                            var face = StartFace(b);
                            if (face == null || face.Count < 3) continue;
                            any = true;
                            var cs = b.GetCoordinateSystem();
                            if (!first) sb.Append(",\n");
                            first = false;
                            sb.Append("{\"profile\":\"" + prof + "\",\"line\":\"" + ln.name + "\",\"column\":" + (ln.column ? "true" : "false") +
                                      ",\"start\":[" + string.Join(",", ln.s.Select(F)) + "],\"end\":[" + string.Join(",", ln.e.Select(F)) +
                                      "],\"rotation\":\"" + rot + "\",\"plane\":\"" + ps.plane + "\",\"depth\":\"" + ps.depth + "\",\"rotationOffset\":" + F(ps.rotOff) +
                                      ",\"cs\":{\"origin\":" + P(cs.Origin) + ",\"x\":" + V(cs.AxisX) + ",\"y\":" + V(cs.AxisY) + "}" +
                                      ",\"face\":[" + string.Join(",", face.Select(P)) + "]}");
                        }
                    }
                if (any && prof.StartsWith("L")) break;   // one angle name that the catalog knows is enough
            }
            sb.Append("\n]}\n");
            foreach (var b in created) b.Delete();
            model.CommitChanges();
            File.WriteAllText(outFile, sb.ToString());
            Console.WriteLine($"Tekla {version}: {created.Count} test parts measured and deleted -> {Path.GetFullPath(outFile)}");
            return 0;
        }

        static string P(Tekla.Structures.Geometry3d.Point p) => "[" + F(p.X) + "," + F(p.Y) + "," + F(p.Z) + "]";
        static string V(Tekla.Structures.Geometry3d.Vector v) => "[" + F(v.X) + "," + F(v.Y) + "," + F(v.Z) + "]";

        /// <summary>Outer loop of the end face at the start point (normal parallel to the member axis).</summary>
        static List<Tekla.Structures.Geometry3d.Point> StartFace(Tekla.Structures.Model.Beam b)
        {
            var s = b.StartPoint; var e = b.EndPoint;
            var ax = new Tekla.Structures.Geometry3d.Vector(e.X - s.X, e.Y - s.Y, e.Z - s.Z);
            ax.Normalize();
            var solid = b.GetSolid();
            var fe = solid.GetFaceEnumerator();
            List<Tekla.Structures.Geometry3d.Point> best = null;
            double bestDist = double.MaxValue;
            while (fe.MoveNext())
            {
                var f = fe.Current as Tekla.Structures.Solid.Face;
                if (f == null) continue;
                var n = f.Normal; n.Normalize();
                if (Math.Abs(Math.Abs(n.Dot(ax)) - 1) > 1e-3) continue;
                var le = f.GetLoopEnumerator();
                if (!le.MoveNext()) continue;
                var loop = le.Current as Tekla.Structures.Solid.Loop;
                var pts = new List<Tekla.Structures.Geometry3d.Point>();
                var ve = loop.GetVertexEnumerator();
                while (ve.MoveNext()) if (ve.Current is Tekla.Structures.Geometry3d.Point p) pts.Add(new Tekla.Structures.Geometry3d.Point(p.X, p.Y, p.Z));
                if (pts.Count == 0) continue;
                var d = Math.Abs((pts[0].X - s.X) * ax.X + (pts[0].Y - s.Y) * ax.Y + (pts[0].Z - s.Z) * ax.Z);
                if (d < bestDist) { bestDist = d; best = pts; }
            }
            return best;
        }
    }
}
