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
using Parametrus.Core.Data;
using Parametrus.Core.Geometry;
using Parametrus.Core.Graph;

namespace Parametrus.Nodes.Standard
{
    /// <summary>
    /// Geometry of a free-standing switchback stair tower (two flights per storey, landings at both ends).
    /// Plan: X = walking direction of the flights, Y = width (flight 1 | gap | flight 2).
    /// Only geometry – structural design, connections and code checks are not part of it.
    /// </summary>
    [Node("std.struct.stairtower", "Stair Tower Layout", "Geometry", "Structures",
        Description = "Axis lines and points of a free-standing switchback stair tower: columns, landing beams, stringers, treads, " +
                      "bracing and railing. Rise and going follow from the height, the number of flights and the step rule 2r + g. " +
                      "Geometry only – no structural design or code check.",
        Keywords = "stair tower staircase steps flight landing platform industrial access")]
    public sealed class StairTowerLayoutNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Point3>("Origin", "O", "Corner of the tower at ground level", Access.Item, Point3.Origin);
            AddInput<double>("Rotation", "Rot", "Rotation of the tower about Z in degrees", Access.Item, 0.0);
            AddInput<double>("Height", "H", "Height of the top landing (top of steel)", Access.Item, 9000.0);
            AddInput<int>("Flights", "F", "Number of flights (each flight ends on a landing; 2 flights = one storey)", Access.Item, 6);
            AddInput<double>("Flight Width", "B", "Width of one flight between the stringer axes", Access.Item, 1000.0);
            AddInput<double>("Flight Gap", "Gap", "Gap between the two flights (stairwell)", Access.Item, 200.0);
            AddInput<double>("Landing Depth", "Lp", "Depth of the landings in walking direction", Access.Item, 1200.0);
            AddInput<double>("Target Rise", "r", "Wanted rise per step (adjusted so all steps are equal)", Access.Item, 190.0);
            AddInput<double>("Step Rule", "2r+g", "Step rule 2r + g used to derive the going", Access.Item, 630.0);
            AddInput<double>("Tread Thickness", "t", "Thickness of the tread (for the tread profile text)", Access.Item, 30.0);
            AddInput<double>("Handrail Height", "Hr", "Handrail height above landings", Access.Item, 1100.0);
            AddInput<double>("Stair Handrail Height", "Hs", "Handrail height above the step nosing line", Access.Item, 1000.0);
            AddInput<double>("Post Spacing", "Ps", "Maximum distance between railing posts", Access.Item, 1500.0);
            AddInput<int>("Brace Every", "Bv", "Bracing storey = this many landings per end (1 = between every landing of that end)", Access.Item, 1);

            AddOutput<Point3>("Column Base", "CB", "Base points of the columns", Access.List);
            AddOutput<double>("Column Height", "CH", "Column height", Access.Item);
            AddOutput<Point3>("Beam Start", "BS", "Landing edge beams – start (top of steel)", Access.List);
            AddOutput<Point3>("Beam End", "BE", "Landing edge beams – end", Access.List);
            AddOutput<Point3>("Stringer Start", "SS", "Stringers – lower end on the nosing line", Access.List);
            AddOutput<Point3>("Stringer End", "SE", "Stringers – upper end", Access.List);
            AddOutput<Point3>("Tread Outline", "TO", "Tread outlines (top = nosing level), one branch per tread", Access.Tree);
            AddOutput<string>("Tread Profile", "TP", "Plate profile of the treads/landing floor, e.g. PL30", Access.Item);
            AddOutput<Point3>("Brace Start", "XS", "Vertical X-bracing – start", Access.List);
            AddOutput<Point3>("Brace End", "XE", "Vertical X-bracing – end", Access.List);
            AddOutput<Point3>("Handrail Start", "HS", "Handrails – start", Access.List);
            AddOutput<Point3>("Handrail End", "HE", "Handrails – end", Access.List);
            AddOutput<Point3>("Knee Rail Start", "KS", "Knee rails (half height) – start", Access.List);
            AddOutput<Point3>("Knee Rail End", "KE", "Knee rails – end", Access.List);
            AddOutput<Point3>("Post Base", "PB", "Railing posts – base points", Access.List);
            AddOutput<double>("Post Height", "PH", "Railing posts – heights (same order as Post Base)", Access.List);
            AddOutput<Point3>("Landing Outline", "LO", "Landing floor outlines, one branch per landing", Access.Tree);
            AddOutput<string>("Report", "Rep", "Step geometry and plausibility hints", Access.Item);
        }

        private sealed class Lines
        {
            public readonly List<Point3> S = new List<Point3>(), E = new List<Point3>();
            public void Add(Point3 a, Point3 b) { S.Add(a); E.Add(b); }
        }

        protected override void Solve(SolveAccess da)
        {
            var origin = da.Get<Point3>(0);
            double rot = da.Get<double>(1) * Math.PI / 180.0;
            double H = da.Get<double>(2);
            int n = Math.Max(1, da.Get<int>(3));
            double b = da.Get<double>(4), gap = Math.Max(0, da.Get<double>(5)), lp = da.Get<double>(6);
            double rTarget = da.Get<double>(7), rule = da.Get<double>(8), tTread = da.Get<double>(9);
            double hRail = da.Get<double>(10), hStairRail = da.Get<double>(11), postMax = Math.Max(300, da.Get<double>(12));
            int braceEvery = Math.Max(1, da.Get<int>(13));
            if (H <= 0 || b <= 0 || lp <= 0 || rTarget <= 0) { da.Error("Height, Flight Width, Landing Depth and Target Rise must be > 0."); return; }

            double h = H / n;                                       // rise of one flight
            int steps = Math.Max(2, (int)Math.Round(h / rTarget));  // risers per flight
            double r = h / steps;
            double g = rule - 2 * r;
            if (g < 150) g = 150;
            double run = (steps - 1) * g;                           // treads per flight = risers - 1 (landing is the last step)
            double L = 2 * lp + run, W = 2 * b + gap;

            double cos = Math.Cos(rot), sin = Math.Sin(rot);
            Point3 P(double x, double y, double z) => new Point3(origin.X + x * cos - y * sin, origin.Y + x * sin + y * cos, origin.Z + z);

            // ---- columns: corners + landing edges on both long sides
            var xs = new[] { 0.0, lp, L - lp, L }.Distinct().ToList();
            var colBase = new List<Point3>();
            foreach (var x in xs) { colBase.Add(P(x, 0, 0)); colBase.Add(P(x, W, 0)); }

            // ---- landings: after flight i at z=(i+1)h; even i -> far end (x L-lp..L), odd i -> near end (x 0..lp)
            var beams = new Lines();
            var outlines = new DataTree();
            var nearLevels = new List<double> { 0 }; var farLevels = new List<double> { 0 };
            for (int i = 0; i < n; i++)
            {
                double z = (i + 1) * h;
                bool far = i % 2 == 0;
                double x0 = far ? L - lp : 0, x1 = far ? L : lp;
                (far ? farLevels : nearLevels).Add(z);
                beams.Add(P(x0, 0, z), P(x1, 0, z));
                beams.Add(P(x0, W, z), P(x1, W, z));
                beams.Add(P(x0, 0, z), P(x0, W, z));
                beams.Add(P(x1, 0, z), P(x1, W, z));
                outlines.AddRange(new object[] { P(x0, 0, z), P(x1, 0, z), P(x1, W, z), P(x0, W, z) }, new DataPath(i));
            }
            // the other end also needs a ring at the top so the columns are tied together
            if (!nearLevels.Contains(H)) { beams.Add(P(0, 0, H), P(lp, 0, H)); beams.Add(P(0, W, H), P(lp, W, H)); beams.Add(P(0, 0, H), P(0, W, H)); beams.Add(P(lp, 0, H), P(lp, W, H)); nearLevels.Add(H); }
            if (!farLevels.Contains(H)) { beams.Add(P(L - lp, 0, H), P(L, 0, H)); beams.Add(P(L - lp, W, H), P(L, W, H)); beams.Add(P(L - lp, 0, H), P(L - lp, W, H)); beams.Add(P(L, 0, H), P(L, W, H)); farLevels.Add(H); }

            // ---- flights: stringers, treads, stair handrails
            var stringers = new Lines(); var treads = new DataTree(); int tIndex = 0; var rails = new Lines(); var knees = new Lines();
            var posts = new List<Point3>(); var postH = new List<double>();
            void Post(double x, double y, double z, double ht) { posts.Add(P(x, y, z)); postH.Add(ht); }
            for (int i = 0; i < n; i++)
            {
                double z0 = i * h, z1 = (i + 1) * h;
                bool up = i % 2 == 0;                                    // even: +X on side y 0..b; odd: -X on side W-b..W
                double xa = up ? lp : L - lp, dir = up ? 1 : -1;
                double ya = up ? 0 : W - b, yb = up ? b : W;
                double xEnd = xa + dir * run;
                // nosing line slope r/g; extended down to the lower level it starts one going before the first nosing
                double xs0 = xa - dir * g, len = run + g;
                foreach (var y in new[] { ya, yb })
                {
                    stringers.Add(P(xs0, y, z0), P(xEnd, y, z1));
                    rails.Add(P(xs0, y, z0 + hStairRail), P(xEnd, y, z1 + hStairRail));
                    knees.Add(P(xs0, y, z0 + hStairRail / 2), P(xEnd, y, z1 + hStairRail / 2));
                    int k = Math.Max(1, (int)Math.Ceiling(len / postMax));
                    for (int p = 0; p <= k; p++)
                    {
                        double f = (double)p / k;
                        Post(xs0 + dir * len * f, y, z0 + (z1 - z0) * f, hStairRail);
                    }
                }
                for (int j = 1; j < steps; j++)
                {
                    double xf = xa + dir * (j - 1) * g, xr = xa + dir * j * g, z = z0 + j * r;
                    treads.AddRange(new object[] { P(xf, ya, z), P(xr, ya, z), P(xr, yb, z), P(xf, yb, z) }, new DataPath(tIndex++));
                }
            }

            // ---- landing railings: outer edges (end face + both long sides of the landing)
            void LandingRail(double x0, double x1, double y0, double y1, double z)
            {
                rails.Add(P(x0, y0, z + hRail), P(x1, y1, z + hRail));
                knees.Add(P(x0, y0, z + hRail / 2), P(x1, y1, z + hRail / 2));
                double len = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
                int k = Math.Max(1, (int)Math.Ceiling(len / postMax));
                for (int p = 0; p <= k; p++) { double f = (double)p / k; Post(x0 + (x1 - x0) * f, y0 + (y1 - y0) * f, z, hRail); }
            }
            for (int i = 0; i < n; i++)
            {
                double z = (i + 1) * h;
                bool far = i % 2 == 0;
                double xe = far ? L : 0, xi = far ? L - lp : lp;
                LandingRail(xi, xe, 0, 0, z);
                LandingRail(xe, xe, 0, W, z);
                LandingRail(xe, xi, W, W, z);
            }
            // remove duplicate posts (corners)
            var keep = new List<int>();
            for (int i = 0; i < posts.Count; i++)
                if (!keep.Any(k => posts[k].DistanceTo(posts[i]) < 1)) keep.Add(i);
            var postsU = keep.Select(i => posts[i]).ToList(); var postHU = keep.Select(i => postH[i]).ToList();

            // ---- vertical X-bracing: end faces (full width) and end bays of the long faces
            var braces = new Lines();
            void Brace(Func<double, double, double, Point3> face, double u0, double u1, IList<double> levels)
            {
                var lv = levels.Distinct().OrderBy(z => z).ToList();
                var sel = new List<double>();
                for (int i = 0; i < lv.Count; i++) if (i % braceEvery == 0 || i == lv.Count - 1) sel.Add(lv[i]);
                for (int i = 0; i + 1 < sel.Count; i++)
                {
                    braces.Add(face(u0, 0, sel[i]), face(u1, 0, sel[i + 1]));
                    braces.Add(face(u1, 0, sel[i]), face(u0, 0, sel[i + 1]));
                }
            }
            Brace((u, _, z) => P(0, u, z), 0, W, nearLevels);
            Brace((u, _, z) => P(L, u, z), 0, W, farLevels);
            Brace((u, _, z) => P(u, 0, z), 0, lp, nearLevels);
            Brace((u, _, z) => P(u, W, z), 0, lp, nearLevels);
            Brace((u, _, z) => P(u, 0, z), L - lp, L, farLevels);
            Brace((u, _, z) => P(u, W, z), L - lp, L, farLevels);

            da.SetList(0, colBase);
            da.Set(1, H);
            da.SetList(2, beams.S); da.SetList(3, beams.E);
            da.SetList(4, stringers.S); da.SetList(5, stringers.E);
            da.SetTree(6, treads);
            da.Set(7, string.Format(CultureInfo.InvariantCulture, "PL{0:0}", tTread));
            da.SetList(8, braces.S); da.SetList(9, braces.E);
            da.SetList(10, rails.S); da.SetList(11, rails.E);
            da.SetList(12, knees.S); da.SetList(13, knees.E);
            da.SetList(14, postsU); da.SetList(15, postHU);
            da.SetTree(16, outlines);

            double angle = Math.Atan2(r, g) * 180 / Math.PI;
            var rep = string.Format(CultureInfo.InvariantCulture,
                "Tower {0:0} x {1:0} mm, height {2:0} mm, {3} flights\n" +
                "Per flight: rise {4:0} mm, {5} risers of {6:0.0} mm, going {7:0} mm, run {8:0} mm\n" +
                "Pitch {9:0.0}°, 2r+g = {10:0} mm\n" +
                "Columns {11}, landing beams {12}, stringers {13}, treads {14}, braces {15}, posts {16}",
                L, W, H, n, h, steps, r, g, run, angle, 2 * r + g,
                colBase.Count, beams.S.Count, stringers.S.Count, tIndex, braces.S.Count, postsU.Count);
            var hints = new List<string>();
            if (angle < 30 || angle > 38) hints.Add($"pitch {angle:0.0}° is outside the usual 30–38° for industrial stairs");
            if (r > 250) hints.Add("rise > 250 mm");
            if (b < 800) hints.Add("flight width < 800 mm");
            if (lp < b) hints.Add("landing depth is smaller than the flight width");
            if (h > 4000) hints.Add("flight rise > 4 m – an intermediate landing is usually required");
            if (hints.Count > 0) { rep += "\nCheck: " + string.Join("; ", hints); da.Warn("Check: " + string.Join("; ", hints)); }
            da.Set(17, rep);
        }
    }
}
