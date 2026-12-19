# Copyright (c) 2026 Lukas Wieser
# SPDX-License-Identifier: MPL-2.0
#
# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Static pre-design of the stair tower (examples/stair-tower-frame-exc2.prmtrs), runs in the Python of FreeCAD.

    freecadcmd / python  tools/stair-tower-statics.py  geom.json  out.json  [iterations]

geom.json = outputs of the node 'Stair Tower Frame' (exported by the Parametrus test runner). The script
  * builds a 3D bar model: columns as continuous frame members (pinned bases), landing beams, edge beams and
    bracing as pinned members (tension-only diagonals), stringers and beams as simply supported members,
  * applies loads after EN 1990 / EN 1991 with the Austrian national annexes (ÖNORM B 1990-1, B 1991-1-1/-3/-4),
  * checks the members after EN 1993-1-1 (cross-section, flexural buckling, lateral-torsional buckling, deflection,
    natural frequency) and the bolts after EN 1993-1-8,
  * picks the lightest section per member group (optimisation), repeats with the new self weight and stiffness.
Section properties are computed from the nominal dimensions of the Parametrus section table (parametrus_profiles.py, EN 10365,
EN 10056-1, EN 10210-2). A pre-design, not a checkable structural calculation.
"""

import json
import math
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "..", "freecad", "ParametrusBridge"))
import parametrus_profiles as NP  # noqa: E402

E, G_MOD = 210000.0, 81000.0                      # N/mm²
GAMMA_M0, GAMMA_M1, GAMMA_M2 = 1.0, 1.0, 1.25     # ÖNORM B 1993-1-1 / -1-8
STEEL = {"S235JR": (235.0, 360.0), "S355J2": (355.0, 470.0)}
RHO = 7.85e-6                                     # kg/mm³

# ------------------------------------------------------------------ assumptions (documented in the report)
LOADS = {
    "q_imposed": 5.0e-3,      # N/mm² = 5.0 kN/m², category C3 (EN 1991-1-1 tab. 6.2, ÖNORM B 1991-1-1), stairs and landings
    "Q_tread": 2.0e3,         # N concentrated load on a tread (C3: 4 kN on 50x50 mm; tread check not in this script)
    "g_grating": 0.30e-3,     # N/mm² gratings / treads 30x3 incl. fixings
    "g_railing": 0.25,        # N/mm railing (posts, rails, toe board)
    "h_railing": 0.5,         # N/mm horizontal line load on handrails (ÖNORM B 1991-1-1, category C/E access, 0.5 kN/m)
    "s_k": 2.0e-3,            # N/mm² snow load on the ground (assumption: ÖNORM B 1991-1-3 zone 2, up to ~ 600 m)
    "mu1": 0.8,               # shape coefficient flat roof
    "vb0": 27.0,              # m/s basic wind velocity (assumption: ÖNORM B 1991-1-4, covers most of the lowlands)
    "terrain": "II",
    "cf_sharp": 2.0,          # force coefficient sharp-edged sections (EN 1991-1-4, 7.7), no shielding
    "cf_round": 1.2,          # circular tubes
    "psi_s": 0.5,             # shelter factor for the leeward half of the tower (EN 1991-1-4, 7.4.2)
}
PSI0 = {"Q": 0.7, "S": 0.5, "W": 0.6}


def qp(z_mm):
    """Peak velocity pressure [N/mm²], ÖNORM B 1991-1-4 terrain category II: qp = qb * 2.1 * (z/10)^0.24 (z >= 5 m)."""
    qb = 0.5 * 1.25 * LOADS["vb0"] ** 2 / 1e6     # N/mm²
    z = max(5.0, z_mm / 1000.0)
    return qb * 2.1 * (z / 10.0) ** 0.24


# ------------------------------------------------------------------ section properties from the nominal dimensions


def props(name):
    """A, Iy, Iz, It, Iw, Wply, Wplz, Welz, iy, iz, iv, h, b, tw, tf, mass[kg/m], shape."""
    sec = NP.resolve(name)
    if sec is None:
        raise ValueError("unknown section " + name)
    h, b, tw, tf, r = sec.h, sec.b, sec.tw, sec.tf, (sec.r or 0.0)
    if sec.shape == "I":
        c = r * (10 - 3 * math.pi) / (12 - 3 * math.pi)          # centroid of a fillet from the corner
        af = (1 - math.pi / 4) * r * r
        A = 2 * b * tf + (h - 2 * tf) * tw + 4 * af
        Iy = (b * h ** 3 - (b - tw) * (h - 2 * tf) ** 3) / 12 + 4 * af * (h / 2 - tf - c) ** 2
        Iz = (2 * tf * b ** 3 + (h - 2 * tf) * tw ** 3) / 12 + 4 * af * (tw / 2 + c) ** 2
        Wply = b * tf * (h - tf) + tw * (h - 2 * tf) ** 2 / 4 + 4 * af * (h / 2 - tf - c)
        Wplz = tf * b * b / 2 + (h - 2 * tf) * tw ** 2 / 4 + 4 * af * (tw / 2 + c)
        It = (2 * b * tf ** 3 + (h - 2 * tf) * tw ** 3) / 3
        Iw = Iz * (h - tf) ** 2 / 4
        Welz = Iz / (b / 2)
        iv = math.sqrt(Iz / A)
    elif sec.shape == "U":
        c = r * (10 - 3 * math.pi) / (12 - 3 * math.pi)
        af = (1 - math.pi / 4) * r * r
        A = 2 * b * tf + (h - 2 * tf) * tw + 2 * af
        Iy = (b * h ** 3 - (b - tw) * (h - 2 * tf) ** 3) / 12 + 2 * af * (h / 2 - tf - c) ** 2
        # centroid from the back of the web
        ez = (2 * b * tf * b / 2 + (h - 2 * tf) * tw * tw / 2 + 2 * af * (tw + c)) / A
        Iz = (2 * tf * b ** 3 / 12 + 2 * b * tf * (b / 2 - ez) ** 2 + (h - 2 * tf) * tw ** 3 / 12
              + (h - 2 * tf) * tw * (tw / 2 - ez) ** 2 + 2 * af * (tw + c - ez) ** 2)
        Wply = b * tf * (h - tf) + tw * (h - 2 * tf) ** 2 / 4 + 2 * af * (h / 2 - tf - c)
        Welz = Iz / (b - ez)
        Wplz = Welz * 1.5                                       # not used (channels: elastic about z)
        It = (2 * b * tf ** 3 + (h - 2 * tf) * tw ** 3) / 3
        hs = h - tf
        Iw = tf * b ** 3 * hs ** 2 / 12 * (3 * b * tf + 2 * hs * tw) / (6 * b * tf + hs * tw)
        iv = math.sqrt(Iz / A)
    elif sec.shape == "L":
        t = tw
        A = t * (h + b - t) + (1 - math.pi / 4) * r * r
        # equal angles: principal radii (EN 10056-1 values follow i_v ~ 0.195 a, i_u ~ 0.385 a within 2 %)
        iv, iu = 0.195 * h, 0.385 * h
        Iz = A * iv * iv
        Iy = A * iu * iu
        It = (h + b - t) * t ** 3 / 3
        Iw, Wply, Wplz = 0.0, 0.0, 0.0
        ey = 0.29 * h
        Welz = Iz / (0.707 * h)
    elif sec.shape == "CHS":
        D, t = h, tw
        d = D - 2 * t
        A = math.pi / 4 * (D * D - d * d)
        Iy = Iz = math.pi / 64 * (D ** 4 - d ** 4)
        It = 2 * Iy
        Iw = 0.0
        Wply = Wplz = (D ** 3 - d ** 3) / 6
        Welz = Iz / (D / 2)
        iv = math.sqrt(Iz / A)
    else:
        raise ValueError("section %s (%s) not supported" % (name, sec.shape))
    return dict(name=name, shape=sec.shape, A=A, Iy=Iy, Iz=Iz, It=It, Iw=Iw, Wply=Wply, Wplz=Wplz, Welz=Welz,
                Wely=Iy / (h / 2), iy=math.sqrt(Iy / A), iz=math.sqrt(Iz / A), iv=iv, h=h, b=b, tw=tw, tf=tf,
                mass=A * RHO * 1000)


def chi(lam_bar, alpha):
    phi = 0.5 * (1 + alpha * (lam_bar - 0.2) + lam_bar ** 2)
    return min(1.0, 1.0 / (phi + math.sqrt(max(phi * phi - lam_bar * lam_bar, 0.0))))


# ------------------------------------------------------------------ 3D bar model


class Model:
    def __init__(self):
        self.nodes, self.elems, self.fix = [], [], {}

    def node(self, p, tol=1.0):
        for i, q in enumerate(self.nodes):
            if abs(q[0] - p[0]) < tol and abs(q[1] - p[1]) < tol and abs(q[2] - p[2]) < tol:
                return i
        self.nodes.append(tuple(p))
        return len(self.nodes) - 1

    def add(self, a, b, kind, sec, group, frame=False):
        self.elems.append(dict(a=a, b=b, kind=kind, sec=sec, group=group, frame=frame, active=True))

    def solve(self, loads):
        """loads: {node: [Fx,Fy,Fz,Mx,My,Mz]} -> (displacements, element end forces [N (+tension), M at a, M at b])."""
        n = len(self.nodes)
        K = np.zeros((6 * n, 6 * n))
        T_list = []
        used_rot = set()
        for e in self.elems:
            if not e["active"]:
                T_list.append(None)
                continue
            pa, pb = np.array(self.nodes[e["a"]]), np.array(self.nodes[e["b"]])
            L = np.linalg.norm(pb - pa)
            x = (pb - pa) / L
            ref = np.array([0, 0, 1.0]) if abs(x[2]) < 0.99 else np.array([1.0, 0, 0])
            y = np.cross(ref, x); y /= np.linalg.norm(y)
            z = np.cross(x, y)
            R = np.vstack([x, y, z])
            s = e["sec"]
            k = np.zeros((12, 12))
            EA = E * s["A"] / L
            k[0, 0] = k[6, 6] = EA; k[0, 6] = k[6, 0] = -EA
            if e["frame"]:
                GJ = G_MOD * s["It"] / L
                k[3, 3] = k[9, 9] = GJ; k[3, 9] = k[9, 3] = -GJ
                # vertical members: local y = global -Y, local z = global X. Columns have the section depth along Y,
                # so bending with displacements along local y uses the strong axis (section Iy)
                Iv, Iw_ = (s["Iy"], s["Iz"]) if abs(x[2]) > 0.99 else (s["Iz"], s["Iy"])
                for (I, v, th, sg) in ((Iv, 1, 5, 1), (Iw_, 2, 4, -1)):
                    EI = E * I
                    c1, c2, c3, c4 = 12 * EI / L ** 3, 6 * EI / L ** 2, 4 * EI / L, 2 * EI / L
                    ia, ib, ra, rb = v, v + 6, th, th + 6
                    k[ia, ia] = k[ib, ib] = c1; k[ia, ib] = k[ib, ia] = -c1
                    k[ra, ra] = k[rb, rb] = c3; k[ra, rb] = k[rb, ra] = c4
                    for (ii, rr, f) in ((ia, ra, 1), (ia, rb, 1), (ib, ra, -1), (ib, rb, -1)):
                        k[ii, rr] = k[rr, ii] = sg * f * c2
                used_rot.update([e["a"], e["b"]])
            T = np.zeros((12, 12))
            for i in range(4):
                T[3 * i:3 * i + 3, 3 * i:3 * i + 3] = R
            kg = T.T @ k @ T
            dofs = [6 * e["a"] + i for i in range(6)] + [6 * e["b"] + i for i in range(6)]
            K[np.ix_(dofs, dofs)] += kg
            T_list.append((T, k, L, dofs))
        F = np.zeros(6 * n)
        for nd, f in loads.items():
            F[6 * nd:6 * nd + 6] += f
        fixed = set()
        for nd, f in self.fix.items():
            fixed.update(6 * nd + i for i in f)
        for nd in range(n):
            if nd not in used_rot:
                fixed.update(6 * nd + i for i in (3, 4, 5))
        free = [i for i in range(6 * n) if i not in fixed]
        u = np.zeros(6 * n)
        u[free] = np.linalg.solve(K[np.ix_(free, free)], F[free])
        forces = []
        for e, t in zip(self.elems, T_list):
            if t is None:
                forces.append(None)
                continue
            T, k, L, dofs = t
            fl = k @ (T @ u[dofs])
            # N (+ tension), shear/moments local: My, Mz at both ends
            forces.append(dict(N=-fl[0], Mya=fl[4], Myb=-fl[10], Mza=fl[5], Mzb=-fl[11], Vy=fl[1], Vz=fl[2], L=L))
        return u, forces


# ------------------------------------------------------------------ the stair tower


def build(geom, P):
    """Model, groups of simply supported members and nodal loads per load case (G, Q, S, Wx, Wy)."""
    pts = lambda key: [tuple(p) for br in geom[key] for p in br]
    colB = pts("Column Base")

    def se(key):
        """Start and end points of the members 'key' (line output; older exports: 'key Start' / 'key End')."""
        if key + " Start" in geom:
            return pts(key + " Start"), pts(key + " End")
        ls = [l for br in geom.get(key, []) for l in br]
        if ls and isinstance(ls[0][0], (int, float)):
            # polyline tree (one branch of points per member, e.g. handrails with bends): consecutive segments
            brs = geom.get(key, [])
            ls = [(br[i], br[i + 1]) for br in brs for i in range(len(br) - 1)]
        return [tuple(l[0]) for l in ls], [tuple(l[1]) for l in ls]
    msS, msE = se("Main Beam")
    esS, esE = se("Edge Beam")
    stS, stE = se("Stringer")
    brS, brE = se("Brace")
    hb = P["beam"]["h"]
    rep = geom["Report"][0][0]
    levels_tos = sorted({round(p[2], 1) for p in msS})
    zTop = max(levels_tos)
    m = Model()
    cols = sorted({(round(p[0], 1), round(p[1], 1)) for p in colB})
    z0 = colB[0][2]
    W = max(c[1] for c in cols)
    # column nodes at the base and at every ring of its end (x position)
    ring_z = {}
    for s, e in zip(msS, msE):
        ring_z.setdefault(round(s[0], 1), set()).add(round(s[2] - hb / 2, 1))
    for s, e in zip(esS, esE):
        for p_ in (s, e):
            xc = min({c[0] for c in cols}, key=lambda x: abs(x - p_[0]))
            ring_z.setdefault(xc, set()).add(round(p_[2] - hb / 2, 1))
    col_nodes = {}
    for (x, y) in cols:
        zs = sorted({z0} | ring_z.get(x, set()) | {zTop - hb / 2})
        ids = [m.node((x, y, z)) for z in zs]
        col_nodes[(x, y)] = ids
        m.fix[ids[0]] = (0, 1, 2, 5)                            # pinned base, torsion held
        for a, b in zip(ids, ids[1:]):
            m.add(a, b, "column", P["column"], "column", frame=True)

    def colnode(x, y, z):
        best = min(m.nodes, key=lambda q: (q[0] - x) ** 2 + (q[1] - y) ** 2 + (q[2] - z) ** 2)
        return m.nodes.index(best)

    # ties (beams as pinned members in the global model)
    for s, e in zip(msS, msE):
        a_, b_ = colnode(s[0], 0, s[2] - hb / 2), colnode(e[0], W, e[2] - hb / 2)
        assert a_ != b_
        m.add(a_, b_, "main", P["beam"], "main")
    for s, e in zip(esS, esE):
        xs = min(cols, key=lambda c: abs(c[0] - s[0]))[0]
        xe = min(cols, key=lambda c: abs(c[0] - e[0]))[0]
        m.add(colnode(xs, s[1], s[2] - hb / 2), colnode(xe, e[1], e[2] - hb / 2), "edge", P["beam"], "edge")
    # bracing: snap to the column nodes of the brace plane (the drawn braces stop before the columns)
    brace_pairs = set()
    for s, e in zip(brS, brE):
        def snap(p, other):
            cands = [(i, q) for i, q in enumerate(m.nodes) if (q[0], q[1]) in [(c[0], c[1]) for c in cols]]
            # same face: nearest column line in plan, nearest node level
            return min(cands, key=lambda t: math.hypot(t[1][0] - p[0], t[1][1] - p[1]) * 3 + abs(t[1][2] - p[2]))[0]
        a, b = snap(s, e), snap(e, s)
        if a != b and (a, b) not in brace_pairs and (b, a) not in brace_pairs:
            brace_pairs.add((a, b))
            m.add(a, b, "brace", P["brace"], "brace")

    # horizontal bracing (one diagonal per ring, tension and compression): ring corner nodes
    for s, e in zip(*se("Plan Brace")):
        zr = s[2] + 10 + 40 + hb / 2     # plan brace = underside of the 10 mm gusset, 40 mm below the beams
        xs = min(cols, key=lambda c: abs(c[0] - s[0]))[0]
        xe = min(cols, key=lambda c: abs(c[0] - e[0]))[0]
        a_, b_ = colnode(xs, 0, zr), colnode(xe, W, zr)
        assert a_ != b_
        m.add(a_, b_, "pbrace", P["brace"], "pbrace")

    # ---- loads per case
    cases = {c: {} for c in ("G", "Q", "S", "Wx", "Wy")}

    def add(case, nd, f):
        cases[case].setdefault(nd, np.zeros(6))
        cases[case][nd] += np.array(f, dtype=float)

    span = []          # simply supported members for the local checks: (group, L, w per case, point loads per case)
    q, gg = LOADS["q_imposed"], LOADS["g_grating"]
    snow = LOADS["mu1"] * LOADS["s_k"]
    e_flange = P["column"]["h"] / 2 + 15.0
    # stringers: tributary width b/2 + inner/outer edge, horizontal projection
    b_clear = P["flight_width"]
    stringer_reac = {}  # (x, y, z) top end / bottom end -> reactions per case
    for s, e in zip(stS, stE):
        Lh = abs(e[0] - s[0])
        L = math.hypot(Lh, e[2] - s[2])
        trib = b_clear / 2 + P["stringer"]["b"] / 2
        w = {"G": P["stringer"]["mass"] * 9.81e-3 * L / Lh + gg * trib + LOADS["g_railing"], "Q": q * trib,
             "S": snow * trib if max(s[2], e[2]) > zTop - 2600 else 0.0}
        span.append(dict(group="stringer", L=L, Lh=Lh, w=w, P={}, sec="stringer"))
        for end in (s, e):
            if end[2] < 100:                               # foot on the ground: directly to the foundation
                continue
            stringer_reac.setdefault((round(end[0]), round(end[1]), round(end[2])), []).append({k: v * Lh / 2 for k, v in w.items()})
    # main beams: gratings span between the two main beams of a landing (bearing bars along X)
    lp = P["landing_depth"]
    for s, e in zip(msS, msE):
        L = abs(e[1] - s[1])
        top = abs(s[2] - zTop) < 1
        landing_here = any(abs(s[2] - (lv - P["floor"])) < 1 for lv in P["levels"])
        w = {"G": P["beam"]["mass"] * 9.81e-3 + (gg * lp / 2 if landing_here else 0) + LOADS["g_railing"] * 0.5,
             "Q": q * lp / 2 if landing_here else 0.0, "S": snow * lp / 2 if (landing_here and top) else 0.0}
        pl = {k: [] for k in ("G", "Q", "S")}
        for (x, y, z), rs in stringer_reac.items():
            if abs(x - s[0]) < P["beam"]["b"] / 2 + 40 and abs(z - s[2]) < 400:
                for r in rs:
                    for k in pl:
                        pl[k].append((y - s[1], r[k]))
        span.append(dict(group="main", L=L, Lh=L, w=w, P=pl, sec="beam"))
        # reactions -> columns, with the eccentricity of the end plate on the flange
        for k in ("G", "Q", "S"):
            tot = w[k] * L + sum(p for _, p in pl[k])
            mom = w[k] * L * L / 2 + sum(a * p for a, p in pl[k])
            Rb = mom / L
            Ra = tot - Rb
            na, nb = colnode(s[0], 0, s[2] - hb / 2), colnode(e[0], W, e[2] - hb / 2)
            add(k, na, [0, 0, -Ra, -Ra * e_flange, 0, 0])
            add(k, nb, [0, 0, -Rb, Rb * e_flange, 0, 0])
    for s, e in zip(esS, esE):
        L = abs(e[0] - s[0])
        w = {"G": P["beam"]["mass"] * 9.81e-3 + LOADS["g_railing"], "Q": 0.0, "S": 0.0}
        span.append(dict(group="edge", L=L, Lh=L, w=w, P={}, sec="beam"))
        for k in ("G",):
            R = w[k] * L / 2
            add(k, colnode(s[0], s[1], s[2] - hb / 2), [0, 0, -R, 0, 0, 0])
            add(k, colnode(e[0], e[1], e[2] - hb / 2), [0, 0, -R, 0, 0, 0])
    # self weight of columns and braces
    for el in m.elems:
        if el["kind"] in ("column", "brace", "pbrace"):
            pa, pb = m.nodes[el["a"]], m.nodes[el["b"]]
            L = math.dist(pa, pb)
            Wt = el["sec"]["mass"] * 9.81e-3 * L
            add("G", el["a"], [0, 0, -Wt / 2, 0, 0, 0]); add("G", el["b"], [0, 0, -Wt / 2, 0, 0, 0])
    # stringers on the ground: reactions not in the tower model

    # ---- wind: forces on every member, lumped to the nearest column nodes of its level
    def wind_members():
        items = []
        for s, e in zip(stS, stE):
            items.append((s, e, P["stringer"]["h"], LOADS["cf_sharp"]))
        for s, e in zip(msS + esS, msE + esE):
            items.append((s, e, P["beam"]["h"], LOADS["cf_sharp"]))
        for s, e in zip(brS, brE):
            items.append((s, e, P["brace"]["h"] * 1.41, LOADS["cf_sharp"]))
        for k in ("Handrail", "Knee Rail"):
            for s, e in zip(*se(k)):
                items.append((s, e, 42.4, LOADS["cf_round"]))
        for pb, ph in zip(pts("Post Base"), [v for br in geom["Post Height"] for v in br]):
            items.append((pb, (pb[0], pb[1], pb[2] + ph), 42.4, LOADS["cf_round"]))
        for br in geom["Tread Outline"] + geom["Landing Outline"] + geom["Toe Board Outline"]:
            xs_ = [p[0] for p in br]; ys_ = [p[1] for p in br]; zz = sum(p[2] for p in br) / len(br)
            items.append(((min(xs_), (min(ys_) + max(ys_)) / 2, zz), (max(xs_), (min(ys_) + max(ys_)) / 2, zz), 30.0, LOADS["cf_sharp"]))
            items.append((((min(xs_) + max(xs_)) / 2, min(ys_), zz), ((min(xs_) + max(xs_)) / 2, max(ys_), zz), 30.0, LOADS["cf_sharp"]))
        return items
    Lx = max(c[0] for c in cols)

    def shelter(p, d):
        """EN 1991-1-4, 7.4.2: members in the leeward half of the tower are sheltered (psi_s ~ 0.5 for solidity ~ 0.2–0.3)."""
        c = np.array([Lx / 2, W / 2, 0.0])
        return 1.0 if (np.array(p) - c).dot(d) <= 0 else LOADS["psi_s"]

    for case, d in (("Wx", np.array([1.0, 0, 0])), ("Wy", np.array([0, 1.0, 0]))):
        for s, e, width, cf in wind_members():
            v = np.array(e) - np.array(s)
            L = np.linalg.norm(v)
            if L < 1:
                continue
            proj = L * math.sqrt(max(0.0, 1 - (v.dot(d) / L) ** 2))
            mid = (np.array(s) + np.array(e)) / 2
            F = qp(mid[2]) * cf * width * proj * shelter(mid, d)
            add(case, colnode(*mid), list(d * F) + [0, 0, 0])
        # columns: distributed, lumped to their nodes
        for el in m.elems:
            if el["kind"] == "column":
                pa, pb = m.nodes[el["a"]], m.nodes[el["b"]]
                L = math.dist(pa, pb)
                width = P["column"]["h"] if case == "Wx" else P["column"]["b"]
                F = qp((pa[2] + pb[2]) / 2) * LOADS["cf_sharp"] * width * L * shelter(pa, d)
                add(case, el["a"], list(d * F / 2) + [0, 0, 0]); add(case, el["b"], list(d * F / 2) + [0, 0, 0])
                el.setdefault("w_wind", {})[case] = qp(pb[2]) * LOADS["cf_sharp"] * width
    return m, cases, span, col_nodes


COMBOS = [   # ULS, EN 1990 eq. 6.10 (ÖNORM B 1990-1): (name, factors)
    ("ULS1 Q lead + S + Wx", {"G": 1.35, "Q": 1.5, "S": 1.5 * PSI0["S"], "Wx": 1.5 * PSI0["W"]}),
    ("ULS2 Q lead + S + Wy", {"G": 1.35, "Q": 1.5, "S": 1.5 * PSI0["S"], "Wy": 1.5 * PSI0["W"]}),
    ("ULS3 Wx lead + Q + S", {"G": 1.35, "Wx": 1.5, "Q": 1.5 * PSI0["Q"], "S": 1.5 * PSI0["S"]}),
    ("ULS4 Wy lead + Q + S", {"G": 1.35, "Wy": 1.5, "Q": 1.5 * PSI0["Q"], "S": 1.5 * PSI0["S"]}),
    ("ULS5 S lead + Q + Wy", {"G": 1.35, "S": 1.5, "Q": 1.5 * PSI0["Q"], "Wy": 1.5 * PSI0["W"]}),
    ("ULS6 G fav + Wx", {"G": 1.0, "Wx": 1.5}),
    ("ULS7 G fav + Wy", {"G": 1.0, "Wy": 1.5}),
    ("ULS8 G fav - Wx", {"G": 1.0, "Wx": -1.5}),
    ("ULS9 G fav - Wy", {"G": 1.0, "Wy": -1.5}),
]


def analyse(m, cases, combo):
    loads = {}
    for c, f in combo.items():
        for nd, v in cases[c].items():
            loads.setdefault(nd, np.zeros(6))
            loads[nd] += f * v
    for el in m.elems:
        el["active"] = True
    # tension-only diagonals: of each cross only the compressed diagonal drops out (when both are compressed,
    # e.g. by column shortening, the less compressed one stays: the cross never becomes a mechanism)
    pairs = {}
    for el in m.elems:
        if el["kind"] == "brace":
            pa, pb = m.nodes[el["a"]], m.nodes[el["b"]]
            key = (frozenset([(pa[0], pa[1]), (pb[0], pb[1])]), min(pa[2], pb[2]), max(pa[2], pb[2]))
            pairs.setdefault(key, []).append(el)
    for _ in range(4):
        u, forces = m.solve(loads)
        fmap = {id(el): f for el, f in zip(m.elems, forces)}
        changed = False
        for group in pairs.values():
            act = [el for el in group if el["active"]]
            if len(act) < 2:
                continue
            worst = min(act, key=lambda el: fmap[id(el)]["N"])
            if fmap[id(worst)]["N"] < -10.0:
                worst["active"] = False
                changed = True
        if not changed:
            break
    return u, forces


def check(geom, P, fy):
    m, cases, span, col_nodes = build(geom, P)
    res = {g: dict(util=0.0, what="", combo="") for g in ("column", "main", "edge", "stringer", "brace", "post")}
    extra = {}

    def upd(g, u, what, combo):
        if u > res[g]["util"]:
            res[g].update(util=u, what=what, combo=combo)

    max_drift = 0.0
    col_N = []
    for name, cb in COMBOS:
        u, forces = analyse(m, cases, cb)
        for el, f in zip(m.elems, forces):
            if f is None:
                continue
            s = el["sec"]
            if el["kind"] == "column":
                fyc = fy["column"]
                L = f["L"]
                N = -f["N"]                                  # compression +
                # local z = global X: moments about local z bend the strong axis (depth along Y)
                My = max(abs(f["Mza"]), abs(f["Mzb"])); Mz = max(abs(f["Mya"]), abs(f["Myb"]))
                wy = abs(cb.get("Wy", 0)) * el.get("w_wind", {}).get("Wy", 0)     # wind along Y: strong axis
                wx = abs(cb.get("Wx", 0)) * el.get("w_wind", {}).get("Wx", 0)     # wind along X: weak axis
                My += wy * L * L / 8; Mz += wx * L * L / 8      # local wind bending (conservative add)
                Npl = s["A"] * fyc
                lam_y = L / s["iy"] / (93.9 * math.sqrt(235 / fyc)); lam_z = L / s["iz"] / (93.9 * math.sqrt(235 / fyc))
                cy, cz = chi(lam_y, 0.34), chi(lam_z, 0.49)    # HEA h/b <= 1.2, tf <= 100: curves b / c
                Mply, Mplz = s["Wply"] * fyc, s["Wplz"] * fyc
                ut = max(N, 0) / (min(cy, cz) * Npl / GAMMA_M1) + My / (Mply / GAMMA_M1) + Mz / (Mplz / GAMMA_M1)
                upd("column", ut, "N=%.1f kN, My=%.2f, Mz=%.2f kNm, Lcr=%.0f mm, chi=%.2f" % (N / 1e3, My / 1e6, Mz / 1e6, L, min(cy, cz)), name)
                col_N.append(f["N"])
            elif el["kind"] == "brace":
                N = f["N"]
                fyb = fy["brace"]
                Nt = (s["A"] - 1 * (18 * s["tw"])) * 0.9 * STEEL[P["mat_brace"]][1] / GAMMA_M2 if N > 0 else 1
                # angle connected by one leg with one bolt row: EN 1993-1-8 3.10.3, simplified beta = 0.5
                Nt = min(s["A"] * fyb / GAMMA_M0, 0.5 * (s["A"] - 18 * s["tw"]) * STEEL[P["mat_brace"]][1] / GAMMA_M2 * 2)
                lam = f["L"] / s["iv"]
                ut = max(N, 0) / Nt
                upd("brace", ut, "N=%.1f kN, slenderness %.0f" % (N / 1e3, lam), name)
                extra["brace_N"] = max(extra.get("brace_N", 0), N)
                extra["brace_lambda"] = max(extra.get("brace_lambda", 0), lam)
            elif el["kind"] == "pbrace":
                # horizontal diagonal: tension (net section, one leg) or compression (buckling about v, curve b,
                # EN 1993-1-1 BB.1.2 effective slenderness for angles 0.35 + 0.7 lambda)
                N = f["N"]
                fyb = fy["brace"]
                Nt = min(s["A"] * fyb / GAMMA_M0, 0.5 * (s["A"] - 18 * s["tw"]) * STEEL[P["mat_brace"]][1] / GAMMA_M2 * 2)
                lam = f["L"] / s["iv"]
                lb = 0.35 + 0.7 * lam / (93.9 * math.sqrt(235 / fyb))
                Nb = chi(lb, 0.34) * s["A"] * fyb / GAMMA_M1
                ut = N / Nt if N > 0 else -N / Nb
                upd("brace", ut, "horizontal, N=%.1f kN, slenderness %.0f" % (N / 1e3, lam), name)
                extra["pbrace_N"] = max(extra.get("pbrace_N", 0), abs(N))
                extra["brace_lambda"] = max(extra.get("brace_lambda", 0), lam)
        # drift: horizontal displacement at the top for the wind-leading combinations (characteristic ~ ULS/1.5)
        if "lead" in name and "W" in name.split()[1]:
            top = max(range(len(m.nodes)), key=lambda i: m.nodes[i][2])
            max_drift = max(max_drift, math.hypot(u[6 * top], u[6 * top + 1]) / 1.5)
    extra["drift"] = max_drift
    extra["H"] = max(n[2] for n in m.nodes)
    extra["col_N"] = (min(col_N), max(col_N))
    # ---- simply supported members (beams, stringers): bending, shear, LTB, deflection, frequency
    for sp in span:
        s = P[sp["sec"]]
        g = sp["group"]
        fyb = fy[g]
        L, Lh = sp["L"], sp["Lh"]
        worst = 0.0
        for name, cb in COMBOS:
            w = sum(cb.get(k, 0) * sp["w"].get(k, 0) for k in ("G", "Q", "S"))
            M = abs(w) * Lh * Lh / 8
            V = abs(w) * Lh / 2
            for k, pls in sp["P"].items():
                for a, p in pls:
                    M += abs(cb.get(k, 0)) * p * a * (L - a) / L
                    V += abs(cb.get(k, 0)) * p * max(a, L - a) / L
            Mcr = 1.13 * math.pi ** 2 * E * s["Iz"] / L ** 2 * math.sqrt(s["Iw"] / s["Iz"] + L ** 2 * G_MOD * s["It"] / (math.pi ** 2 * E * s["Iz"]))
            Mpl = s["Wply"] * fyb
            lam_lt = math.sqrt(Mpl / Mcr)
            chi_lt = 1.0 if lam_lt <= 0.4 else chi(lam_lt, 0.76)          # curve d (channels, general case)
            Vpl = (s["h"] - 2 * s["tf"]) * s["tw"] * fyb / math.sqrt(3)
            ut = max(M / (chi_lt * Mpl / GAMMA_M1), V / (Vpl / GAMMA_M0))
            if ut > res[g]["util"]:
                res[g].update(util=ut, what="M=%.2f kNm, V=%.1f kN, L=%.0f, chiLT=%.2f" % (M / 1e6, V / 1e3, L, chi_lt), combo=name)
            worst = max(worst, ut)
            extra.setdefault("V", {})[g] = max(extra.get("V", {}).get(g, 0), V)
        # SLS: deflection G + Q characteristic, limit L/300; natural frequency (G + 0.2Q mass) >= 5 Hz
        wq = sp["w"]["G"] + sp["w"]["Q"]
        d = 5 * wq * Lh ** 4 / (384 * E * s["Iy"])
        for k in ("G", "Q"):
            for a, p in sp["P"].get(k, []):
                b_ = L - a
                d += p * a * b_ * (L * L - a * a - b_ * b_) ** 0.5 / (9 * math.sqrt(3) * E * s["Iy"] * L) if L * L > a * a + b_ * b_ else p * L ** 3 / (48 * E * s["Iy"])
        ratio = d / (Lh / 300)
        mass = (sp["w"]["G"] + 0.2 * sp["w"]["Q"]) / 9.81e3                # t/mm
        # units: E [N/mm²] * I [mm⁴] / (m [t/mm] * L⁴ [mm⁴]) -> 1/s²  (w [N/mm] / 9810 mm/s² = t/mm)
        f = math.pi / 2 * math.sqrt(E * s["Iy"] / (mass * Lh ** 4)) if mass > 0 else 99
        extra.setdefault("sls", {}).setdefault(g, [0, 99])
        extra["sls"][g][0] = max(extra["sls"][g][0], ratio)
        extra["sls"][g][1] = min(extra["sls"][g][1], f)
        if g in ("main", "stringer"):
            upd(g, ratio, "deflection L/%.0f (limit L/300)" % (Lh / d), "SLS G+Q")
            if f < 5.0:
                upd(g, 5.0 / f, "natural frequency %.1f Hz (< 5 Hz)" % f, "SLS")
    # ---- railing post: cantilever, horizontal line load on the handrail
    ps = P["post"]
    Mp = 1.5 * LOADS["h_railing"] * P["post_spacing"] * 1100.0
    upd("post", Mp / (ps["Wply"] * fy["post"] / GAMMA_M0), "M=%.2f kNm (H=%.1f kN/m, spacing %.0f)" % (Mp / 1e6, LOADS["h_railing"], P["post_spacing"]), "ULS rail")
    extra["bolts"] = bolt_checks(P, extra)
    return res, extra, m, span


def bolt_checks(P, extra):
    """M16 8.8, shear plane in the thread (EN 1993-1-8, Table 3.4): utilisation of the most loaded bolt per joint.
    Bearing with e1 = 30 / d0 = 18 (alpha_b = 0.56, k1 = 2.5) on the thinnest connected part."""
    fub, As, d, d0 = 800.0, 157.0, 16.0, 18.0
    Fv = 0.6 * fub * As / GAMMA_M2

    def Fb(t, fu=360.0):
        return 2.5 * min(30 / (3 * d0), fub / fu, 1.0) * fu * d * t / GAMMA_M2
    out = {}
    V = extra.get("V", {})
    for key, n, t in (("main", 6, P["beam"]["tw"]), ("edge", 2, P["beam"]["tw"]), ("stringer", 2, P["stringer"]["tw"])):
        Fed = V.get(key, 0) / n
        out[key] = dict(n=n, F=Fed, util=Fed / min(Fv, Fb(t)))
    for key, nb in (("brace_N", 2), ("pbrace_N", 2)):
        Fed = extra.get(key, 0) / nb
        out[key.replace("_N", "")] = dict(n=nb, F=Fed, util=Fed / min(Fv, Fb(P["brace"]["tw"])))
    return out


CANDIDATES = {
    "column": ["HEA140", "HEA160", "HEA180", "HEA200", "HEA220", "HEA240", "HEA260"],
    "beam": ["UPE140", "UPE160", "UPE180", "UPE200", "UPE220", "UPE240", "UPE270"],
    "stringer": ["UPE160", "UPE180", "UPE200", "UPE220", "UPE240", "UPE270"],
    "brace": ["L50x5", "L60x6", "L70x7", "L80x8", "L90x9"],
    "post": ["CHS42.4x3.2", "CHS48.3x3.2", "CHS48.3x4", "CHS60.3x4"],
}
GROUP_SEC = {"column": "column", "main": "beam", "edge": "beam", "stringer": "stringer", "brace": "brace", "post": "post"}


def constructive(P, extra, key):
    """Detailing rules: end plate of the main beams (beam width + 2 x 25 + 2 x 30, at least 170 mm) fits on the
    column flange; tension diagonals not slenderer than 300 (sag, vibration); stringer at least as deep as needed for
    the tread connection ((riser + 50) cos(pitch), at least 160) and not deeper than the landing beam it is bolted to."""
    if key == "column":
        return P["column"]["b"] >= max(P["beam"]["b"] + 110, 170)
    if key == "beam":    # also: the stringer end plates sit on the landing beam web -> beam at least as deep as the stringer
        return max(P["beam"]["b"] + 110, 170) <= P["column"]["b"] and P["beam"]["h"] >= P["stringer"]["h"]
    if key == "brace":
        return extra.get("brace_lambda", 0) <= 300
    if key == "stringer":
        return max(160, P.get("tread_depth", 160)) <= P["stringer"]["h"] <= P["beam"]["h"]
    return True


def run(geom_file, out_file, iterations=3, start=None):
    geom = json.load(open(geom_file))
    names = dict(start or {"column": "HEA200", "beam": "UPE200", "stringer": "UPE200", "brace": "L70x7", "post": "CHS42.4x3.2"})
    mats = {"column": "S355J2", "beam": "S355J2", "stringer": "S355J2", "brace": "S235JR", "post": "S235JR"}
    rep = geom["Report"][0][0]
    levels = []
    # vertical depth the treads need on the stringer web: riser (rear end of a tread below the nosing line) + 50 mm
    # for the tread side plate / bolts, measured square to the stringer axis
    import re
    fl = [(float(a), float(b)) for a, b in re.findall(r"x ([0-9.]+), going [0-9.]+, pitch ([0-9.]+)", rep)]
    tread_depth = max((r + 50) * math.cos(math.radians(a)) for r, a in fl) if fl else 160.0
    for br in geom["Landing Outline"]:
        levels.append(br[0][2])
    history = []
    for it in range(1, iterations + 1):
        P = {k: props(v) for k, v in names.items()}
        P.update(flight_width=float(os.environ.get("ST_B", 800)), landing_depth=float(os.environ.get("ST_LP", 1200)),
                 levels=sorted(levels), floor=30.0, post_spacing=float(os.environ.get("ST_PS", 1500)), mat_brace=mats["brace"],
                 tread_depth=tread_depth)
        fy = {g: STEEL[mats[GROUP_SEC[g]]][0] for g in GROUP_SEC}
        res, extra, m, span = check(geom, P, fy)
        mass = sum(el["sec"]["mass"] * math.dist(m.nodes[el["a"]], m.nodes[el["b"]]) / 1000 for el in m.elems if el["kind"] in ("column", "brace", "main", "edge"))
        mass += sum(P["stringer"]["mass"] * sp["L"] / 1000 for sp in span if sp["group"] == "stringer")
        history.append(dict(iteration=it, sections=dict(names), results=res, extra={k: v for k, v in extra.items()}, mass=mass))
        print("Iteration %d: %s, steel %.0f kg" % (it, names, mass))
        for g, r in res.items():
            print("   %-9s %-12s util %.2f  %s (%s)" % (g, names[GROUP_SEC[g]], r["util"], r["what"], r["combo"]))
        # optimisation: lightest candidate per section group with utilisation <= 0.95 (forces of this iteration,
        # self weight and stiffness are updated in the next iteration)
        new = dict(names)
        for sec_key, cands in CANDIDATES.items():
            groups = [g for g, s in GROUP_SEC.items() if s == sec_key]
            for cand in cands:
                trial = dict(names); trial[sec_key] = cand
                Pt = {k: props(v) for k, v in trial.items()}
                Pt.update({k: P[k] for k in ("flight_width", "landing_depth", "levels", "floor", "post_spacing", "mat_brace", "tread_depth")})
                rt, et, _, _ = check(geom, Pt, fy)
                if all(rt[g]["util"] <= 0.95 for g in groups) and constructive(Pt, et, sec_key):
                    new[sec_key] = cand
                    break
            else:
                new[sec_key] = cands[-1]
        if new == names and it >= 2:
            history[-1]["converged"] = True
        names = new
    json.dump(dict(history=history, loads=LOADS, combos=[c[0] for c in COMBOS], materials=mats,
                   qp_top=qp(history[-1]["extra"]["H"])), open(out_file, "w"), indent=1, default=float)
    return history


if __name__ == "__main__":
    run(sys.argv[1], sys.argv[2], int(sys.argv[3]) if len(sys.argv) > 3 else 3)
