# Copyright (c) 2026 Lukas Wieser
# SPDX-License-Identifier: MPL-2.0
#
# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Compares the Tekla measurement of tools/tekla-orientation-probe (tekla-orientation.json) with the placement rules of
the FreeCAD/Blender bridges (member_frame in freecad/ParametrusBridge/parametrus_profiles.py).

For every test part the area centroid and the bounding box of the start face are compared. For a mismatch the script
names the section transformation that would fit (mirror u, mirror v, 180 deg, 90 deg ...).
Usage: python3 tools/tekla-orientation-compare.py tekla-orientation.json"""

import json
import math
import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "freecad", "ParametrusBridge"))
import parametrus_profiles as P  # noqa: E402


def sub(a, b): return tuple(x - y for x, y in zip(a, b))
def dot(a, b): return sum(x * y for x, y in zip(a, b))


def centroid2(pts):
    a = cx = cy = 0.0
    for i in range(len(pts)):
        x0, y0 = pts[i]
        x1, y1 = pts[(i + 1) % len(pts)]
        c = x0 * y1 - x1 * y0
        a += c
        cx += (x0 + x1) * c
        cy += (y0 + y1) * c
    if abs(a) < 1e-9:
        return sum(p[0] for p in pts) / len(pts), sum(p[1] for p in pts) / len(pts)
    return cx / (3 * a), cy / (3 * a)


CANDIDATES = {
    "same": lambda x, y: (x, y), "mirror u": lambda x, y: (-x, y), "mirror v": lambda x, y: (x, -y),
    "180 deg": lambda x, y: (-x, -y), "+90 deg": lambda x, y: (-y, x), "-90 deg": lambda x, y: (y, -x),
    "swap": lambda x, y: (y, x), "swap -": lambda x, y: (-y, -x),
}


def main(path):
    data = json.load(open(path, encoding="utf-8"))
    print("Tekla", data.get("tekla"), "-", len(data["cases"]), "cases")
    bad = 0
    summary = {}
    for c in data["cases"]:
        outer, _ = P.section(c["profile"].replace("*", "x"))
        o, u, v, w, length = P.member_frame(tuple(c["start"]), tuple(c["end"]), outer, c["rotation"], c["rotationOffset"],
                                            c["plane"], 0.0, c["depth"], 0.0)
        # Tekla face in our frame (section coordinates)
        tf = [(dot(sub(p, o), u), dot(sub(p, o), v)) for p in c["face"]]
        tc = centroid2(tf)
        oc = centroid2(outer)
        tb = (min(p[0] for p in tf), max(p[0] for p in tf), min(p[1] for p in tf), max(p[1] for p in tf))
        fits = []
        for name, f in CANDIDATES.items():
            m = [f(*p) for p in outer]
            mc = centroid2(m)
            mb = (min(p[0] for p in m), max(p[0] for p in m), min(p[1] for p in m), max(p[1] for p in m))
            err = math.hypot(mc[0] - tc[0], mc[1] - tc[1]) + sum(abs(a - b) for a, b in zip(mb, tb)) / 4
            fits.append((err, name))
        fits.sort()
        best = fits[0]
        same = dict((n, e) for e, n in fits)["same"]
        ok = same < 3.0
        key = (c["line"], c["rotation"], c["plane"], c["depth"], c["rotationOffset"])
        summary.setdefault(best[1] if best[0] < 3.0 else "no fit", []).append(key)
        if not ok:
            bad += 1
        print("%-4s %-10s %-8s %-6s %-6s %-6s off=%-4g  best=%-9s (%.1f)  same=%.1f  tekla c=(%.1f, %.1f) ours c=(%.1f, %.1f)  cs.y=%s"
              % ("ok" if ok else "DIFF", c["profile"], c["line"], c["rotation"], c["plane"], c["depth"], c["rotationOffset"],
                 best[1], best[0], same, tc[0], tc[1], oc[0], oc[1], c["cs"]["y"]))
    print()
    for k, v in summary.items():
        print("%-10s %d cases" % (k, len(v)))
    print("%d of %d differ" % (bad, len(data["cases"])))
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1]))
