// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Nodus.Core.Data;
using Nodus.Core.Geometry;
using Nodus.Core.Graph;

namespace Nodus.Nodes.Standard
{
    /// <summary>
    /// Free-standing switchback stair tower with connections (successor of <see cref="StairTowerLayoutNode"/>).
    /// Plan: X = walking direction, Y = width (flight 1 | gap | flight 2), columns on the four corners of both landing ends.
    /// <para>Structural concept (open channels, e.g. UPE, for beams and stringers; H sections for columns):</para>
    /// <list type="bullet">
    /// <item>Columns with the section depth along Y, base plates.</item>
    /// <item>Main landing beams (along Y) with end plates bolted to the column flanges.</item>
    /// <item>Edge beams (along X) with fin plates welded to the column webs (bolted through the beam web).</item>
    /// <item>Stringers with end plates bolted to the web of the main landing beams, foot plates on the ground.</item>
    /// </list>
    /// Geometry and checks follow EN ISO 14122-3 (pitch, step rule, flight height, width, guard rails); bolting
    /// distances follow EN 1993-1-8 minimum values. Not a structural design.
    /// </summary>
    [Node("std.struct.stairtowerframe", "Stair Tower Frame", "Geometry", "Structures",
        Description = "Stair tower with connections: columns with base plates, landing beams with end plates (bolted to the column " +
                      "flanges), edge beams with fin plates (column webs), stringers with end plates (landing beams), treads, gratings, " +
                      "railings (handrail, knee rail, toe board), bracing. Landing levels can be given one by one. " +
                      "Beam outputs come with the rotation (TOP / BELOW) that turns the channel web to the connection side. " +
                      "Checks after EN ISO 14122-3. Geometry only – no structural design.",
        Keywords = "stair tower staircase steps flight landing platform industrial access connection end plate fin plate base plate bolts 14122")]
    public sealed class StairTowerFrameNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Point3>("Origin", "O", "Corner of the tower (axis of the first column) at ground level", Access.Item, Point3.Origin);
            AddInput<double>("Rotation", "Rot", "Rotation of the tower about Z in degrees", Access.Item, 0.0);
            AddInput<double>("Height", "H", "Finished level of the top landing (used when Landing Levels is empty)", Access.Item, 9000.0);
            AddInput<int>("Flights", "F", "Number of flights (used when Landing Levels is empty)", Access.Item, 4);
            AddInput<double>("Landing Levels", "Lv", "Optional: finished level of every landing, bottom to top (one per flight). Empty = Height / Flights.", Access.List, null, optional: true);
            AddInput<double>("Flight Width", "B", "Clear width of a flight between the stringers (EN ISO 14122-3: ≥ 600, preferably ≥ 800)", Access.Item, 800.0);
            AddInput<double>("Flight Gap", "Gap", "Clear gap between the inner stringers of the two flights (≥ 125 so the stringer end plates do not overlap)", Access.Item, 200.0);
            AddInput<double>("Landing Depth", "Lp", "Landing depth = distance of the column axes in walking direction", Access.Item, 1200.0);
            AddInput<double>("Target Rise", "r", "Wanted rise per step (all steps of a flight are equal)", Access.Item, 190.0);
            AddInput<double>("Step Rule", "2r+g", "Step rule 2r + g (EN ISO 14122-3: 600 … 660)", Access.Item, 630.0);
            AddInput<double>("Column Clearance", "e", "Distance column axis → axis of the outer stringer", Access.Item, 250.0);
            AddInput<double>("Column Depth", "hc", "Section depth of the columns (lies along Y), e.g. 190 for HEA200", Access.Item, 190.0);
            AddInput<double>("Column Web", "twc", "Web thickness of the columns, e.g. 6.5 for HEA200", Access.Item, 6.5);
            AddInput<double>("Beam Depth", "hb", "Section depth of the landing beams, e.g. 200 for UPE200", Access.Item, 200.0);
            AddInput<double>("Beam Width", "bb", "Flange width of the landing beams, e.g. 80 for UPE200", Access.Item, 80.0);
            AddInput<double>("Beam Flange", "tfb", "Flange thickness of the landing beams, e.g. 11 for UPE200", Access.Item, 11.0);
            AddInput<double>("Stringer Depth", "hs", "Section depth of the stringers", Access.Item, 200.0);
            AddInput<double>("Stringer Width", "bs", "Flange width of the stringers", Access.Item, 80.0);
            AddInput<double>("Floor Thickness", "tf", "Thickness of gratings and treads (top = finished level)", Access.Item, 30.0);
            AddInput<double>("Plate Thickness", "tp", "End plates", Access.Item, 15.0);
            AddInput<double>("Fin Plate Thickness", "tfp", "Fin plates of the edge beams", Access.Item, 10.0);
            AddInput<double>("Base Plate", "bp", "Size of the square column base plates", Access.Item, 300.0);
            AddInput<double>("Base Plate Thickness", "tbp", "Thickness of the base plates (column starts on top)", Access.Item, 20.0);
            AddInput<double>("Handrail Height", "Hr", "Guard rail height on landings (EN ISO 14122-3: ≥ 1100)", Access.Item, 1100.0);
            AddInput<double>("Stair Handrail Height", "Hs", "Handrail height above the nosing line (EN ISO 14122-3: 900 … 1000)", Access.Item, 1000.0);
            AddInput<double>("Post Spacing", "Ps", "Maximum distance of the railing posts (EN ISO 14122-3: ≤ 1500)", Access.Item, 1500.0);
            AddInput<double>("Toe Board", "Tb", "Height of the toe boards on landings (EN ISO 14122-3: ≥ 100)", Access.Item, 100.0);
            AddInput<int>("Brace Every", "Bv", "Bracing storey = this many ring levels per end", Access.Item, 1);
            AddInput<double>("Brace Leg", "Bl", "Leg width of the bracing angles, e.g. 60 for L60x6", Access.Item, 60.0);
            AddInput<double>("Gusset Thickness", "tg", "Gusset plates of the bracing", Access.Item, 10.0);

            AddOutput<Point3>("Column Base", "CB", "Column base points (top of the base plates)", Access.List);       // 0
            AddOutput<double>("Column Height", "CH", "Column height", Access.Item);                                     // 1
            AddOutput<Point3>("Base Plate Outline", "BPO", "Base plates (top face), one branch per plate", Access.Tree); // 2
            AddOutput<Point3>("Main Beam Start", "MS", "Main landing beams (along Y), top of steel", Access.List);       // 3
            AddOutput<Point3>("Main Beam End", "ME", "", Access.List);                                                  // 4
            AddOutput<string>("Main Beam Rotation", "MR", "TOP / BELOW: channel web towards the stairs (landing edge) or outwards", Access.List); // 5
            AddOutput<Point3>("End Plate Outline", "EPO", "End plates of the main beams (column flange side), one branch per plate", Access.Tree); // 6
            AddOutput<Point3>("End Plate Bolt Point", "EPB", "Bolt pattern centre on the beam side face of the end plate", Access.Tree);         // 7
            AddOutput<Vector3>("End Plate Bolt Normal", "EPN", "Out of the beam side face", Access.Tree);                                    // 8
            AddOutput<Vector3>("End Plate Bolt X", "EPX", "Pattern X direction", Access.Tree);                                              // 9
            AddOutput<Point3>("Edge Beam Start", "XS", "Edge beams (along X), top of steel", Access.List);                // 10
            AddOutput<Point3>("Edge Beam End", "XE", "", Access.List);                                                    // 11
            AddOutput<string>("Edge Beam Rotation", "XR", "TOP / BELOW: channel web outwards", Access.List);              // 12
            AddOutput<Point3>("Fin Plate Outline", "FPO", "Fin plates (welded to the column webs), one branch per plate", Access.Tree); // 13
            AddOutput<Point3>("Fin Plate Bolt Point", "FPB", "Bolt pattern centre on the outer face of the fin plate", Access.Tree);     // 14
            AddOutput<Vector3>("Fin Plate Bolt Normal", "FPN", "", Access.Tree);                                         // 15
            AddOutput<Vector3>("Fin Plate Bolt X", "FPX", "", Access.Tree);                                              // 16
            AddOutput<Point3>("Stringer Start", "SS", "Stringers, top edge (lower end)", Access.List);                    // 17
            AddOutput<Point3>("Stringer End", "SE", "Stringers, top edge (upper end)", Access.List);                      // 18
            AddOutput<string>("Stringer Rotation", "SR", "TOP / BELOW: channel web towards the treads", Access.List);    // 19
            AddOutput<Point3>("Stringer Plate Outline", "SPO", "End plates of the stringers (on the landing beam web), one branch per plate", Access.Tree); // 20
            AddOutput<Point3>("Stringer Plate Bolt Point", "SPB", "Bolt pattern centre on the stringer side face", Access.Tree); // 21
            AddOutput<Vector3>("Stringer Plate Bolt Normal", "SPN", "", Access.Tree);                                          // 22
            AddOutput<Vector3>("Stringer Plate Bolt X", "SPX", "", Access.Tree);                                               // 23
            AddOutput<Point3>("Stringer Foot Outline", "SFO", "Foot plates of the stringers on the ground, one branch per plate", Access.Tree); // 24
            AddOutput<Point3>("Tread Outline", "TO", "Treads (top face), one branch per tread", Access.Tree);             // 25
            AddOutput<Point3>("Landing Outline", "LO", "Landing gratings (top face, notched at the columns)", Access.Tree); // 26
            AddOutput<Point3>("Brace Start", "BS", "Vertical X-bracing", Access.List);                                     // 27
            AddOutput<Point3>("Brace End", "BE", "", Access.List);                                                        // 28
            AddOutput<Point3>("Handrail Start", "HS", "Handrails", Access.List);                                          // 29
            AddOutput<Point3>("Handrail End", "HE", "", Access.List);                                                     // 30
            AddOutput<Point3>("Knee Rail Start", "KS", "Knee rails (clear openings ≤ 500 mm)", Access.List);              // 31
            AddOutput<Point3>("Knee Rail End", "KE", "", Access.List);                                                    // 32
            AddOutput<Point3>("Post Base", "PB", "Railing posts – base points", Access.List);                             // 33
            AddOutput<double>("Post Height", "PH", "Railing posts – heights", Access.List);                               // 34
            AddOutput<Point3>("Toe Board Outline", "TBO", "Toe boards on the landings, one branch per board", Access.Tree); // 35
            AddOutput<string>("Report", "Rep", "Step geometry and EN ISO 14122-3 checks", Access.Item);                   // 36
            AddOutput<Point3>("Plan Brace Start", "PBS", "Horizontal bracing under every ring (one diagonal, below the beams)", Access.List); // 37
            AddOutput<Point3>("Plan Brace End", "PBE", "", Access.List);                                                  // 38
            AddOutput<Point3>("Stringer Polyline", "SPL", "Stringers as polybeams (top edge): horizontal piece at each landing, mitred to the raked piece; one branch per stringer", Access.Tree); // 39
            AddOutput<string>("Stringer Polyline Rotation", "SPR", "Rotation per stringer polyline (same branches)", Access.Tree); // 40
            AddOutput<string>("Brace Rotation", "BR", "TOP / BELOW per vertical brace: connected leg on the gusset, outstanding leg away from it", Access.List); // 41
            AddOutput<double>("Brace Plane Offset", "BPO", "Plane offset per vertical brace (gusset/2 + leg/2, sign = side of the gusset)", Access.List); // 42
            AddOutput<Point3>("Brace Gusset Outline", "BGO", "Gusset plates of the vertical bracing (mid-plane), two per brace", Access.Tree); // 43
            AddOutput<Point3>("Brace Gusset Bolt Point", "BGB", "Bolt pattern centre on the gusset face opposite the angle", Access.Tree); // 44
            AddOutput<Vector3>("Brace Gusset Bolt Normal", "BGN", "", Access.Tree);                                        // 45
            AddOutput<Vector3>("Brace Gusset Bolt X", "BGX", "", Access.Tree);                                             // 46
            AddOutput<Point3>("Plan Gusset Outline", "PGO", "Gusset plates of the horizontal bracing (under the beams), two per brace", Access.Tree); // 47
            AddOutput<Point3>("Plan Gusset Bolt Point", "PGB", "", Access.Tree);                                           // 48
            AddOutput<Vector3>("Plan Gusset Bolt Normal", "PGN", "", Access.Tree);                                         // 49
            AddOutput<Vector3>("Plan Gusset Bolt X", "PGX", "", Access.Tree);                                              // 50
        }

        private sealed class Lines
        {
            public readonly List<Point3> S = new List<Point3>(), E = new List<Point3>();
            public readonly List<string> R = new List<string>();
            public void Add(Point3 a, Point3 b, string rot = null) { S.Add(a); E.Add(b); if (rot != null) R.Add(rot); }
        }

        /// <summary>Bolted plates: outline + bolt pattern frame, same branch index.</summary>
        private sealed class Plates
        {
            public readonly DataTree Outline = new DataTree(), Point = new DataTree(), Normal = new DataTree(), X = new DataTree();
            private int _i;
            public void Add(IEnumerable<Point3> outline, Point3? bolt = null, Vector3? n = null, Vector3? x = null)
            {
                var p = new DataPath(_i++);
                Outline.AddRange(outline.Cast<object>(), p);
                if (bolt.HasValue) { Point.Add(bolt.Value, p); Normal.Add(n.Value, p); X.Add(x.Value, p); }
            }
        }

        protected override void Solve(SolveAccess da)
        {
            var origin = da.Get<Point3>(0);
            double rot = da.Get<double>(1) * Math.PI / 180.0;
            double H = da.Get<double>(2);
            int nIn = Math.Max(1, da.Get<int>(3));
            var lvIn = da.GetList<double>(4).Where(v => !double.IsNaN(v)).ToList();
            double b = da.Get<double>(5), gap = Math.Max(0, da.Get<double>(6)), lp = da.Get<double>(7);
            double rTarget = da.Get<double>(8), rule = da.Get<double>(9), e = da.Get<double>(10);
            double hc = da.Get<double>(11), twc = da.Get<double>(12), hb = da.Get<double>(13), bb = da.Get<double>(14), tfb = da.Get<double>(15);
            double hs = da.Get<double>(16), bs = da.Get<double>(17), tf = da.Get<double>(18), tp = da.Get<double>(19), tfp = da.Get<double>(20);
            double bp = da.Get<double>(21), tbp = da.Get<double>(22), hRail = da.Get<double>(23), hStair = da.Get<double>(24);
            double postMax = Math.Max(300, da.Get<double>(25)), toe = Math.Max(0, da.Get<double>(26));
            int braceEvery = Math.Max(1, da.Get<int>(27));
            double bl = da.Get<double>(28), tg = da.Get<double>(29);
            if (b <= 0 || lp <= 0 || rTarget <= 0 || hb <= 0 || hs <= 0) { da.Error("Flight Width, Landing Depth, Target Rise and the section depths must be > 0."); return; }

            // ---- landing levels
            var z = lvIn.Count > 0 ? lvIn : Enumerable.Range(1, nIn).Select(i => H * i / nIn).ToList();
            for (int i = 0; i < z.Count; i++)
                if (z[i] <= (i == 0 ? 0 : z[i - 1])) { da.Error("Landing Levels must increase and be above 0."); return; }
            int n = z.Count;
            double Rise(int i) => z[i] - (i == 0 ? 0 : z[i - 1]);

            // ---- going: the run between the landing edge beams is the same for all flights (fixed plan);
            //      reference = highest flight, the other flights pick the step count that fits the step rule best
            double hMax = Enumerable.Range(0, n).Max(Rise);
            int sRef = Math.Max(2, (int)Math.Round(hMax / rTarget));
            double g = rule - 2 * hMax / sRef;
            if (g < 150) g = 150;
            double runW = sRef * g;                                   // landing edge to landing edge
            var steps = new int[n]; var rr = new double[n]; var gg = new double[n];
            for (int i = 0; i < n; i++)
            {
                int best = 2; double bestErr = double.MaxValue;
                for (int s = 2; s < 200; s++)
                {
                    double err = Math.Abs(2 * Rise(i) / s + runW / s - rule);
                    if (err < bestErr) { bestErr = err; best = s; }
                }
                steps[i] = best; rr[i] = Rise(i) / best; gg[i] = runW / best;
            }
            // the stringers get a horizontal piece (same section, mitred) at every landing: the raked part starts
            // kneeX = 150 mm beyond the landing beam axis, so the horizontal piece is long enough for the end plate
            double kneeX = Math.Max(150, bb / 2 + tp + 100);
            double L = 2 * lp + runW + 2 * kneeX;

            // ---- plan in Y: outer stringer flight 1 | flight 1 | inner stringer | gap | inner stringer | flight 2 | outer stringer
            double yO1 = e, yI1 = yO1 + b + bs, yI2 = yI1 + bs + gap, yO2 = yI2 + b + bs, W = yO2 + e;
            double cos = Math.Cos(rot), sin = Math.Sin(rot);
            Point3 P(double x, double y, double zz) => new Point3(origin.X + x * cos - y * sin, origin.Y + x * sin + y * cos, origin.Z + zz);
            Vector3 V(double x, double y, double zz) => new Vector3(x * cos - y * sin, x * sin + y * cos, zz);
            // rotation that puts the channel web of a horizontal-ish member (local axis dx,dy) on side (sx,sy):
            // with TOP the web lies on the side axis x Z (see nodus_profiles.member_frame)
            string Web(double dx, double dy, double sx, double sy) => (dy * sx - dx * sy) > 0 ? "TOP" : "BELOW";
            // rectangle in a vertical/horizontal plane, Newell normal = n (plate thickness on the n side with Depth FRONT)
            Point3[] Rect(double cx, double cy, double cz, (double x, double y, double z) u, (double x, double y, double z) v, double hu, double hv)
                => new[] {
                    P(cx - u.x * hu - v.x * hv, cy - u.y * hu - v.y * hv, cz - u.z * hu - v.z * hv),
                    P(cx + u.x * hu - v.x * hv, cy + u.y * hu - v.y * hv, cz + u.z * hu - v.z * hv),
                    P(cx + u.x * hu + v.x * hv, cy + u.y * hu + v.y * hv, cz + u.z * hu + v.z * hv),
                    P(cx - u.x * hu + v.x * hv, cy - u.y * hu + v.y * hv, cz - u.z * hu + v.z * hv) };

            // ---- columns and base plates
            var xs = new[] { 0.0, lp, L - lp, L };
            double zTop = z[n - 1] - tf;                              // top of steel of the highest ring
            var colBase = new List<Point3>(); var basePl = new Plates();
            foreach (var x in xs)
                foreach (var y in new[] { 0.0, W })
                {
                    colBase.Add(P(x, y, tbp));
                    basePl.Add(Rect(x, y, tbp, (1, 0, 0), (0, 1, 0), bp / 2, bp / 2));
                }

            // ---- rings: landing i at the far end (i even) or near end (i odd); the other end gets a ring at the top
            // the other end gets a partial ring at every landing level (outer main beam + edge beams, no beam at the
            // landing edge: the flights pass there) – halves the buckling lengths of columns and bracing
            var rings = new List<(bool far, double zt, int landing)>();
            for (int i = 0; i < n; i++) rings.Add((i % 2 == 0, z[i] - tf, i));
            for (int i = 0; i < n; i++)
            {
                bool other = i % 2 != 0;
                if (!rings.Any(r => r.far == other && Math.Abs(r.zt - (z[i] - tf)) < 1e-6)) rings.Add((other, z[i] - tf, -1 - i));
            }

            var mainB = new Lines(); var edgeB = new Lines();
            var endPl = new Plates(); var finPl = new Plates();
            var landings = new DataTree(); int li = 0;
            double gauge = Math.Max(bb + 2 * 15 + 2 * 10, 110);       // bolts beside the channel (washer Ø30 + 10 mm)
            double pw = gauge + 60;                                   // end plate width: edge distance 30 mm
            double pitch = Math.Max(70, hb - 100);                    // two bolt rows, edge distance 50 mm
            double finL = 10 + 90, finH = Math.Max(100, hb - 2 * tfb - 40);
            foreach (var (far, zt, landing) in rings)
            {
                double xa = far ? L - lp : lp, xb = far ? L : 0;      // xa = landing edge (stairs), xb = outer end
                double toStairs = far ? -1 : 1;
                // main beams along Y with end plates on the column flanges (column depth along Y)
                bool partial = landing < 0 && Math.Abs(zt - zTop) > 1e-6;
                foreach (var (x, webX) in partial ? new[] { (xb, -toStairs) } : new[] { (xa, toStairs), (xb, -toStairs) })
                {
                    double y0 = hc / 2 + tp, y1 = W - hc / 2 - tp;
                    mainB.Add(P(x, y0, zt), P(x, y1, zt), Web(0, 1, webX, 0));
                    double zc = zt - hb / 2;
                    // plate at y = hc/2 .. hc/2 + tp (normal +Y), and mirrored at the other column
                    endPl.Add(Rect(x, hc / 2, zc, (0, 0, 1), (1, 0, 0), hb / 2, pw / 2), P(x, y0, zc), V(0, 1, 0), V(1, 0, 0));
                    endPl.Add(Rect(x, W - hc / 2, zc, (1, 0, 0), (0, 0, 1), pw / 2, hb / 2), P(x, y1, zc), V(0, -1, 0), V(1, 0, 0));
                }
                // edge beams along X at y = 0 and y = W, into the column webs, fin plates outside the channel web
                double xl = Math.Min(xa, xb), xr = Math.Max(xa, xb);
                foreach (var (y, outY) in new[] { (0.0, -1.0), (W, 1.0) })
                {
                    double x0 = xl + twc / 2 + 10, x1 = xr - twc / 2 - 10;
                    edgeB.Add(P(x0, y, zt), P(x1, y, zt), Web(1, 0, 0, outY));
                    double yf = y + outY * bb / 2;                    // back of the channel web
                    double zc = zt - hb / 2;
                    foreach (var (xw, d) in new[] { (xl + twc / 2, 1.0), (xr - twc / 2, -1.0) })
                    {
                        double cx = xw + d * finL / 2;
                        // fin plate y = yf .. yf + outY*tfp (normal outY)
                        var outline = outY > 0 ? Rect(cx, yf, zc, (0, 0, 1), (1, 0, 0), finH / 2, finL / 2) : Rect(cx, yf, zc, (1, 0, 0), (0, 0, 1), finL / 2, finH / 2);
                        double bx = xw + d * (10 + 45);
                        finPl.Add(outline, P(bx, yf + outY * tfp, zc), V(0, outY, 0), V(0, 0, 1));
                    }
                }
                // grating, notched around the columns
                if (landing >= 0)
                {
                    double zf = z[landing];
                    double nx = 100 / 2.0 + 5, ny = hc / 2 + 5;     // notch: half column width (HEA b ~ 200) / depth
                    nx = Math.Max(nx, 105);
                    var pts = new List<Point3> {
                        P(xl + nx, 0, zf), P(xr - nx, 0, zf), P(xr - nx, ny, zf), P(xr, ny, zf), P(xr, W - ny, zf), P(xr - nx, W - ny, zf),
                        P(xr - nx, W, zf), P(xl + nx, W, zf), P(xl + nx, W - ny, zf), P(xl, W - ny, zf), P(xl, ny, zf), P(xl + nx, ny, zf) };
                    landings.AddRange(pts.Cast<object>(), new DataPath(li++));
                }
            }

            // ---- flights
            var stringers = new Lines(); var strPl = new Plates(); var footPl = new Plates();
            var strPoly = new DataTree(); var strRot = new DataTree(); int si = 0;
            var treads = new DataTree(); int ti = 0;
            var rails = new Lines(); var knees = new Lines();
            var posts = new List<Point3>(); var postH = new List<double>();
            var report = new List<string>(); var hints = new List<string>();
            double minHead = double.MaxValue;
            for (int i = 0; i < n; i++)
            {
                bool up = i % 2 == 0;
                double dir = up ? 1 : -1, xe0 = up ? lp : L - lp, xe1 = up ? L - lp : lp;
                double z0 = i == 0 ? 0 : z[i - 1], z1 = z[i], r = rr[i], gi = gg[i];
                double slope = r / gi, alpha = Math.Atan(slope);
                double ca = Math.Cos(alpha), sa = Math.Sin(alpha), hv = hs / ca;
                double xs0 = xe0 + dir * kneeX, xs1 = xe1 - dir * kneeX;      // knees of the stringers = first / last riser line
                double Nose(double x) => z0 + (x - xs0) * dir * slope;      // nosing line (= top edge of the stringers)
                double yo = up ? yO1 : yO2, yi = up ? yI1 : yI2;
                double yc0 = Math.Min(yo, yi) + bs / 2, yc1 = Math.Max(yo, yi) - bs / 2;   // clear width between the webs

                // cut positions: lower/upper landing beam web face + end plate
                double xb0 = xe0 + dir * (bb / 2 + tp), xb1 = xe1 - dir * (bb / 2 + tp);
                double zWebTop0 = z0 - tf - tfb, zWebBot0 = z0 - tf - hb + tfb;
                double zWebTop1 = z1 - tf - tfb, zWebBot1 = z1 - tf - hb + tfb;
                foreach (var y in new[] { yo, yi })
                {
                    double webY = y == Math.Min(yo, yi) ? 1 : -1;        // web towards the treads
                    string rotS = Web(dir, 0, 0, webY);
                    // the member ends are square to the axis: start at the top corner, end so the bottom corner touches the plate
                    double xStart, zStart;
                    var poly = new List<Point3>();
                    if (i == 0)
                    {
                        // ground: lowest corner (bottom of the square start face) on the foot plate
                        double zt0 = tp + hs * ca;
                        xStart = xe0 + dir * (zt0 - z0) / slope; zStart = zt0;
                        double xc = xStart + dir * hs * sa;
                        footPl.Add(Rect(xc, y, tp, (1, 0, 0), (0, 1, 0), 125, 100));
                        poly.Add(P(xStart, y, zStart));
                    }
                    else
                    {
                        // horizontal piece: top flush with the landing surface, from the end plate to the knee
                        xStart = xb0; zStart = z0;
                        double zt = Math.Min(z0, zWebTop0) - 5, zb = Math.Max(z0 - hs, zWebBot0) + 5;
                        AddStringerPlate(xe0 + dir * bb / 2, dir, y, zb, zt);
                        poly.Add(P(xb0, y, z0)); poly.Add(P(xs0, y, z0));
                    }
                    double xEnd = xb1, zEnd = z1;
                    poly.Add(P(xs1, y, z1)); poly.Add(P(xb1, y, z1));
                    stringers.Add(P(xStart, y, zStart), P(xEnd, y, zEnd), rotS);
                    strPoly.AddRange(poly.Cast<object>().ToArray(), new DataPath(si)); strRot.Add(rotS, new DataPath(si)); si++;
                    {
                        double zt = Math.Min(z1, zWebTop1) - 5, zb = Math.Max(z1 - hs, zWebBot1) + 5;
                        AddStringerPlate(xe1 - dir * bb / 2, -dir, y, zb, zt);
                    }
                    // railing on the outside of the stringer
                    double yr = y - webY * (bs / 2 + 40);
                    double pa = i == 0 ? xStart + dir * 150 : xs0, pe = xs1;     // posts at the knees (clear of the plates)
                    double len = Math.Abs(pe - pa);
                    int k = Math.Max(1, (int)Math.Ceiling(len / postMax));
                    for (int p = 0; p <= k; p++)
                    {
                        double x = pa + (pe - pa) * p / k;
                        posts.Add(P(x, yr, Nose(x) - 100)); postH.Add(hStair + 100);
                    }
                    double ra = i == 0 ? xStart : xs0;
                    rails.Add(P(ra, yr, Nose(ra) + hStair), P(xs1, yr, Nose(xs1) + hStair));
                    knees.Add(P(ra, yr, Nose(ra) + hStair / 2), P(xs1, yr, Nose(xs1) + hStair / 2));
                }

                void AddStringerPlate(double xFace, double nrm, double y, double zb, double zt)
                {
                    // plate x = xFace .. xFace + nrm*tp, bolts head on the stringer side
                    double zc = (zb + zt) / 2, hh = Math.Max(60, zt - zb) / 2;
                    var outline = nrm > 0 ? Rect(xFace, y, zc, (0, 1, 0), (0, 0, 1), 100, hh) : Rect(xFace, y, zc, (0, 0, 1), (0, 1, 0), hh, 100);
                    strPl.Add(outline, P(xFace + nrm * tp, y, zc), V(nrm, 0, 0), V(0, 1, 0));
                }

                // treads (top = nosing level); tread 0 = landing level step between the landing beam and the first riser
                double xClip = xe1 - dir * (bb / 2 + tp + 5);
                for (int j = (i == 0 ? 1 : 0); j <= steps[i]; j++)      // j = steps: landing-level filler before the upper beam
                {
                    double xf = j == 0 ? xe0 + dir * (bb / 2 + tp + 5) : xs0 + dir * j * gi;
                    double xr = xs0 + dir * ((j + 1) * gi + 10);
                    if ((xClip - xf) * dir < 20) continue;
                    if ((xr - xClip) * dir > 0) xr = xClip;
                    double zt = z0 + j * r;
                    treads.AddRange(new object[] { P(xf, yc0 + 5, zt), P(xr, yc0 + 5, zt), P(xr, yc1 - 5, zt), P(xf, yc1 - 5, zt) }, new DataPath(ti++));
                }

                // headroom: vertical distance from the nosing line to the underside of the flight two levels up (same side)
                if (i + 2 < n) minHead = Math.Min(minHead, (z[i + 1] - z0) + 0 - hv - 0);
                double ang = alpha * 180 / Math.PI, rule2 = 2 * r + gi;
                report.Add(string.Format(CultureInfo.InvariantCulture, "Flight {0}: rise {1:0} mm = {2} x {3:0.0}, going {4:0.0}, pitch {5:0.0}°, 2r+g = {6:0}",
                    i + 1, Rise(i), steps[i], r, gi, ang, rule2));
                if (ang < 30 || ang > 38) hints.Add($"flight {i + 1}: pitch {ang:0.0}° outside 30–38° (EN ISO 14122-3 recommends 30–38°, allows 20–45°)");
                if (rule2 < 600 || rule2 > 660) hints.Add($"flight {i + 1}: 2r+g = {rule2:0} mm outside 600–660 mm");
                if (Rise(i) > 3000) hints.Add($"flight {i + 1}: rise {Rise(i):0} mm > 3000 mm without landing");
            }

            // ---- landing railings: outer end, both long sides, openings at the landing edge not used by a flight
            var toeBoards = new DataTree(); int tbi = 0;
            double knee = toe > 0 ? (hRail + toe) / 2 : hRail / 2;
            void Rail(double x0, double y0, double x1, double y1, double zf)
            {
                double len = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
                if (len < 120) return;
                rails.Add(P(x0, y0, zf + hRail), P(x1, y1, zf + hRail));
                knees.Add(P(x0, y0, zf + knee), P(x1, y1, zf + knee));
                int k = Math.Max(1, (int)Math.Ceiling(len / postMax));
                for (int p = 0; p <= k; p++) { double f = (double)p / k; posts.Add(P(x0 + (x1 - x0) * f, y0 + (y1 - y0) * f, zf)); postH.Add(hRail); }
                if (toe > 0)
                {
                    // vertical board on the floor, inside the posts
                    var a = P(x0, y0, zf); var c = P(x1, y1, zf);
                    toeBoards.AddRange(new object[] { a, c, new Point3(c.X, c.Y, c.Z + toe), new Point3(a.X, a.Y, a.Z + toe) }, new DataPath(tbi++));
                }
            }
            double rIn = Math.Max(hc / 2, 100) + 40;                 // railing line inside the landing edge, clear of the columns
            for (int i = 0; i < n; i++)
            {
                bool far = i % 2 == 0;
                double zf = z[i], xa = far ? L - lp : lp, xb = far ? L : 0, d = far ? 1 : -1;
                double xe = xb - d * rIn, xi = xa + d * 0;
                Rail(xi, rIn, xe, rIn, zf);
                Rail(xe, rIn, xe, W - rIn, zf);
                Rail(xe, W - rIn, xi, W - rIn, zf);
                // openings along the landing edge: flight i arrives, flight i+1 leaves (none above the top landing)
                var used = new List<(double a, double b)>();
                foreach (int f in new[] { i, i + 1 })
                {
                    if (f >= n) continue;
                    bool up = f % 2 == 0;
                    double yo = up ? yO1 : yO2, yi = up ? yI1 : yI2;
                    used.Add((Math.Min(yo, yi) - bs / 2 - 80, Math.Max(yo, yi) + bs / 2 + 80));
                }
                used.Sort((p, q) => p.a.CompareTo(q.a));
                double yPos = rIn;
                foreach (var (a, bnd) in used)
                {
                    if (a - yPos > 150) Rail(xa, yPos, xa, Math.Max(yPos, a), zf);
                    yPos = Math.Max(yPos, bnd);
                }
                if (W - rIn - yPos > 150) Rail(xa, yPos, xa, W - rIn, zf);
            }
            // remove duplicate posts (corners)
            var keep = new List<int>();
            for (int i = 0; i < posts.Count; i++)
                if (!keep.Any(k => posts[k].DistanceTo(posts[i]) < 1)) keep.Add(i);

            // ---- horizontal bracing: one diagonal per ring (makes every ring a diaphragm, so the inner columns without
            // vertical bracing are held by the braced faces). Gusset plates (tg) under the bottom flanges of the main and
            // edge beams, notched around the column; the angle hangs below the gusset (connected leg on top, outstanding
            // leg down), 2 bolts per end clear of the beam flanges.
            double bc = hc + 10;                                       // column flange width (HEA: b ~ h + 10)
            var planBr = new Lines(); var pgus = new Plates();
            foreach (var (far, zt, _) in rings)
            {
                double xl = far ? L - lp : 0, xr = far ? L : lp, zg = zt - hb - tg;   // gusset bottom = top of the angle leg
                double len = Math.Sqrt((xr - xl) * (xr - xl) + W * W);
                var dl = (x: (xr - xl) / len, y: W / len);
                double dp = Math.Max(260, bc / 2 + 160);
                var ends = new List<Point3>();
                foreach (var (cx, cy, sg) in new[] { (xl, 0.0, 1.0), (xr, W, -1.0) })
                {
                    // local corner frame: s along +x into the bay, t along +y into the bay (sg mirrors)
                    var d = (s: dl.x, t: dl.y); var nrm = (s: d.t, t: -d.s);
                    var E = (s: d.s * dp, t: d.t * dp); var C = (s: E.s + d.s * 65, t: E.t + d.t * 65);
                    var poly = new List<(double s, double t)> { (-35, hc / 2 + 20), (bc / 2 + 10, hc / 2 + 15), (bc / 2 + 15, -35) };
                    foreach (var (fa, fb) in new[] { (-140.0, 45.0), (70.0, 45.0), (70.0, -45.0), (-140.0, -45.0) })
                        poly.Add((C.s + d.s * fa + nrm.s * fb, C.t + d.t * fa + nrm.t * fb));
                    var outline = poly.Select(q => P(cx + sg * q.s, cy + sg * q.t, zt - hb - tg / 2)).ToList();
                    pgus.Add(outline, P(cx + sg * C.s, cy + sg * C.t, zt - hb), V(0, 0, 1), V(sg * d.s, sg * d.t, 0));
                    ends.Add(P(cx + sg * E.s, cy + sg * E.t, zg));
                }
                planBr.Add(ends[0], ends[1]);
            }

            // ---- vertical X-bracing in the column planes: end faces in the web plane (gussets welded to the flange),
            // long faces (end bays) in the plane of the edge beams (gussets welded to the web, between the flanges).
            // Every bay spans from just above the lower ring (above the floor) to just below the plan gussets of the upper
            // ring, so neither gussets nor angles cross a beam or a grating. The two diagonals of a cross lie on the two
            // faces of the gussets (gusset between them, outstanding legs away from it). 2 bolts per end on the brace
            // axis (= middle of the connected leg).
            var braces = new Lines(); var braceOff = new List<double>(); var gus = new Plates();
            double tgH = tg / 2 + bl / 2;
            var ringFloor = rings.Select(r => (r.far, r.zt, floor: r.landing >= 0)).ToList();

            List<(double u, double z)> Hull(List<(double u, double z)> pts)
            {
                var ps = pts.Distinct().OrderBy(q => q.u).ThenBy(q => q.z).ToList();
                if (ps.Count < 3) return ps;
                double Cr((double u, double z) o, (double u, double z) a, (double u, double z) c) => (a.u - o.u) * (c.z - o.z) - (a.z - o.z) * (c.u - o.u);
                var h = new List<(double u, double z)>();
                foreach (var q in ps) { while (h.Count >= 2 && Cr(h[h.Count - 2], h[h.Count - 1], q) <= 0) h.RemoveAt(h.Count - 1); h.Add(q); }
                int lo = h.Count + 1;
                for (int i = ps.Count - 2; i >= 0; i--) { var q = ps[i]; while (h.Count >= lo && Cr(h[h.Count - 2], h[h.Count - 1], q) <= 0) h.RemoveAt(h.Count - 1); h.Add(q); }
                h.RemoveAt(h.Count - 1);
                return h;
            }
            // gusset at the column 'uc' for the brace line a -> b (a at this column): outline, brace end, bolt centre
            (List<(double u, double z)> hull, (double u, double z) end, (double u, double z) bolt, (double u, double z) dir)
                Gusset((double u, double z) a, (double u, double z) b, double uc, double uW, double uF)
            {
                double du = b.u - a.u, dz = b.z - a.z, len = Math.Sqrt(du * du + dz * dz);
                var d = (u: du / len, z: dz / len); var nrm = (u: -d.z, z: d.u);
                double sg = Math.Sign(du), t = (uF + 30 - (a.u - uc) * sg) / Math.Abs(d.u);
                var E = (u: a.u + d.u * t, z: a.z + d.z * t);
                var C = (u: E.u + d.u * 65, z: E.z + d.z * 65);
                double uw = uc + sg * uW, zw = a.z + (uw - a.u) / d.u * d.z;
                var pts = new List<(double u, double z)> { (uw, zw - 80), (uw, zw + 80) };
                foreach (var (fa, fb) in new[] { (-70.0, -40.0), (-70.0, 40.0), (70.0, -40.0), (70.0, 40.0) })
                    pts.Add((C.u + d.u * fa + nrm.u * fb, C.z + d.z * fa + nrm.z * fb));
                return (Hull(pts), E, C, d);
            }
            void Brace(Func<double, double, double, Point3> face, Vector3 nFace, double u0, double u1, bool far, double uW, double uF)
            {
                var rs = ringFloor.Where(r => r.far == far).OrderBy(r => r.zt).ToList();
                var tops = new List<(double z, bool floor, bool ring)> { (tbp, false, false) };
                tops.AddRange(rs.Select(r => (r.zt, r.floor, true)));
                var sel = new List<(double z, bool floor, bool ring)>();
                for (int i = 0; i < tops.Count; i++) if (i % braceEvery == 0 || i == tops.Count - 1) sel.Add(tops[i]);
                for (int i = 0; i + 1 < sel.Count; i++)
                {
                    double zLo = sel[i].ring ? sel[i].z + (sel[i].floor ? tf : 0) + 10 : sel[i].z + 10;
                    double zHi = sel[i + 1].z - hb - tg - 10;
                    foreach (var (ua, ub, side) in new[] { (u0, u1, 1.0), (u1, u0, -1.0) })
                    {
                        (double u, double z) a = (ua, zLo), b = (ub, zHi);
                        for (int it = 0; it < 6; it++)
                        {
                            var ga = Gusset(a, b, ua, uW, uF); var gb = Gusset(b, a, ub, uW, uF);
                            a.z += zLo - ga.hull.Min(q => q.z);
                            b.z += zHi - gb.hull.Max(q => q.z);
                        }
                        var g0 = Gusset(a, b, ua, uW, uF); var g1 = Gusset(b, a, ub, uW, uF);
                        if (g0.end.z >= g1.end.z - 200) { hints.Add($"bracing bay {zLo:0}–{zHi:0}: too low for gussets"); continue; }
                        Point3 ps = face(g0.end.u, g0.end.z, 0), pe = face(g1.end.u, g1.end.z, 0);
                        var x = (pe - ps).Unitize();
                        var fz = new Vector3(-x.X * x.Z, -x.Y * x.Z, 1 - x.Z * x.Z).Unitize();
                        var l = Vector3.Cross(fz, x);
                        double sl = Math.Sign(Vector3.Dot(l, nFace)) * side;
                        braces.Add(ps, pe, sl > 0 ? "TOP" : "BELOW");
                        braceOff.Add(sl * tgH);
                        foreach (var g in new[] { g0, g1 })
                        {
                            var bpt = face(g.bolt.u, g.bolt.z, -side * tg / 2);
                            var xd = face(g.bolt.u + g.dir.u, g.bolt.z + g.dir.z, 0) - face(g.bolt.u, g.bolt.z, 0);
                            gus.Add(g.hull.Select(q => face(q.u, q.z, 0)).ToList(), bpt, -side * nFace, xd.Unitize());
                        }
                    }
                }
            }
            // end faces: x = 0 / L, u = y, gussets on the flange faces (uW = hc/2), braces start beyond the flanges
            Brace((u, zz, w) => P(w, u, zz), V(1, 0, 0), 0, W, false, hc / 2, hc / 2);
            Brace((u, zz, w) => P(L + w, u, zz), V(1, 0, 0), 0, W, true, hc / 2, hc / 2);
            // long faces: y = 0 / W, u = x, gussets on the web (uW = twc/2), braces start beyond the flange tips
            Brace((u, zz, w) => P(u, w, zz), V(0, 1, 0), 0, lp, false, twc / 2, bc / 2);
            Brace((u, zz, w) => P(u, W + w, zz), V(0, 1, 0), 0, lp, false, twc / 2, bc / 2);
            Brace((u, zz, w) => P(u, w, zz), V(0, 1, 0), L - lp, L, true, twc / 2, bc / 2);
            Brace((u, zz, w) => P(u, W + w, zz), V(0, 1, 0), L - lp, L, true, twc / 2, bc / 2);

            da.SetList(0, colBase);
            da.Set(1, zTop - tbp);
            da.SetTree(2, basePl.Outline);
            da.SetList(3, mainB.S); da.SetList(4, mainB.E); da.SetList(5, mainB.R);
            da.SetTree(6, endPl.Outline); da.SetTree(7, endPl.Point); da.SetTree(8, endPl.Normal); da.SetTree(9, endPl.X);
            da.SetList(10, edgeB.S); da.SetList(11, edgeB.E); da.SetList(12, edgeB.R);
            da.SetTree(13, finPl.Outline); da.SetTree(14, finPl.Point); da.SetTree(15, finPl.Normal); da.SetTree(16, finPl.X);
            da.SetList(17, stringers.S); da.SetList(18, stringers.E); da.SetList(19, stringers.R);
            da.SetTree(20, strPl.Outline); da.SetTree(21, strPl.Point); da.SetTree(22, strPl.Normal); da.SetTree(23, strPl.X);
            da.SetTree(24, footPl.Outline);
            da.SetTree(25, treads);
            da.SetTree(26, landings);
            da.SetList(27, braces.S); da.SetList(28, braces.E);
            da.SetList(29, rails.S); da.SetList(30, rails.E);
            da.SetList(31, knees.S); da.SetList(32, knees.E);
            da.SetList(33, keep.Select(i => posts[i]).ToList()); da.SetList(34, keep.Select(i => postH[i]).ToList());
            da.SetTree(35, toeBoards);
            da.SetList(37, planBr.S); da.SetList(38, planBr.E);
            da.SetTree(39, strPoly); da.SetTree(40, strRot);
            da.SetList(41, braces.R); da.SetList(42, braceOff);
            da.SetTree(43, gus.Outline); da.SetTree(44, gus.Point); da.SetTree(45, gus.Normal); da.SetTree(46, gus.X);
            da.SetTree(47, pgus.Outline); da.SetTree(48, pgus.Point); da.SetTree(49, pgus.Normal); da.SetTree(50, pgus.X);

            if (bs + gap < 205) hints.Add($"flight gap {gap:0} mm: the end plates of the inner stringers (200 mm wide) overlap – use ≥ {205 - bs:0} mm");
            if (b < 600) hints.Add($"clear flight width {b:0} mm < 600 mm (EN ISO 14122-3 minimum; 800 recommended)");
            else if (b < 800) hints.Add($"clear flight width {b:0} mm < 800 mm (recommended)");
            if (lp - hc < 800 || lp - hc < b) hints.Add("landing shorter than 800 mm or than the flight width");
            if (hRail < 1100) hints.Add("guard rail height < 1100 mm");
            if (hStair < 900 || hStair > 1000) hints.Add("stair handrail height outside 900–1000 mm");
            if (postMax > 1500) hints.Add("post spacing > 1500 mm");
            if (toe < 100) hints.Add("toe board < 100 mm");
            if (minHead < 2300) hints.Add($"headroom {minHead:0} mm < 2300 mm");
            var head = string.Format(CultureInfo.InvariantCulture,
                "Tower {0:0} x {1:0} mm (column axes), top landing {2:0} mm, {3} flights, landing edge to edge {4:0} mm\n" +
                "Columns {5}, main beams {6}, edge beams {7}, stringers {8}, treads {9}, braces {10}, posts {11}\n" +
                "Bolting: end plates {12:0} x {13:0}, gauge {14:0}, pitch {15:0}; fin plates {16:0} x {17:0}",
                L, W, z[n - 1], n, runW, colBase.Count, mainB.S.Count, edgeB.S.Count, stringers.S.Count, ti, braces.S.Count, keep.Count,
                pw, hb, gauge, pitch, finL, finH);
            var rep = head + "\n" + string.Join("\n", report);
            if (hints.Count > 0) { rep += "\nCheck: " + string.Join("; ", hints); da.Warn("Check: " + string.Join("; ", hints)); }
            else rep += "\nEN ISO 14122-3 geometry checks passed (pitch, 2r+g, flight rise, width, landing, rails, headroom).";
            da.Set(36, rep);
        }
    }
}
