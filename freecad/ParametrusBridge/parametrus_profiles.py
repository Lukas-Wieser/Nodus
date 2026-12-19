# Copyright (c) 2026 Lukas Wieser
# SPDX-License-Identifier: MPL-2.0
#
# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Steel section tables for the Parametrus bridges (shared by Blender and FreeCAD; keep both copies identical:
blender/parametrus_bridge/profiles.py and freecad/ParametrusBridge/parametrus_profiles.py).

Entered by hand for Parametrus from the nominal dimensions of the European standards, cross-checked against public steel
producer section tables:
  I/H   HE A, HE B, HE M, IPE     EN 10365:2017 (former DIN 1025-2/-3/-4/-5)
  U     UPN (tapered flanges)     EN 10365:2017 (former DIN 1026-1)
        UPE (parallel flanges)    EN 10365:2017 (former DIN 1026-2)
  L     equal and unequal angles  EN 10056-1:2017
  CFRHS cold-formed square/rectangular hollow sections, EN 10219-2:2019 (corner radii ro = 2t / 2.5t / 3t, ri = ro - t)
  HFRHS hot-finished square/rectangular hollow sections, EN 10210-2:2019 (corner radii ro = 1.5t, ri = t)
  CHS   circular hollow sections, EN 10210-2 / EN 10219-2 (common outside diameters and wall thicknesses)
  C, Z, KU, KL  cold-formed (press-braked) sections: common sizes of purlin/rail producers and steel stockists;
        there is no European size standard, any other dimensions can be given parametrically (same name pattern).
  CFU, CFC, CFS, CFO, CFL  cold-formed sections, parametric only (no table): U, lipped C (also KC), sigma, omega,
        angle. Sigma web stiffener (Parametrus model, no standard): outer web parts 0.2 h, sloped parts 0.1 h high,
        stiffener depth e = 0.15 b (at least 2 t, at most b / 3). Omega: hat open to -y, b = hat width (outside),
        foot flanges f = b / 4 unless given (CFO h x b x f x t).
All dimensions in mm. I/U/L and cold-formed sections are modelled with straight edges (root, toe and bending radii
ignored; UPN flanges parallel with the mean flange thickness tf). Hollow sections are modelled with their corner radii.

Names (case and spaces ignored, x or *):
  HEA200, HE 200 A, IPE300, UPN200, U200, UPE200, L100x10, L100x100x10, L100x65x8,
  CFRHS100x100x5, CFRHS100x5 (square), HFRHS200x100x8, CHS114.3x5,
  C200x70x20x2 (lipped C: h x b x lip x t), Z200x70x20x2 (lipped Z), KU200x80x3 (cold-formed U: h x b x t),
  KL80x60x4 (cold-formed angle: a x b x t), CFU200x80x3, CFC60*40*15*3 (h x b x lip x t, KC60*40*15*3 alike),
  CFS180*60*20*2 (sigma: h x b x lip x t), CFO140*120*4 (omega: h x b x t), CFL80x60x4.
Other parametric shapes: R200x100 / FL / BL (rectangle b x h), PL20*200 (plate t x b), RHS200x100x8, CHS114.3x6,
D60 (round bar), I300x150x7x10 (h x b x tw x tf); see section().

Part placement (member_frame, polybeam_rings, plate_solid) follows the position rules of the Tekla nodes, so a .prmtrs
file gives the same parts in every host. Work plane = global XY. For a member from start to end (x = unit axis):
  depth direction F = global Z made perpendicular to x (vertical members: -X, or +X when pointing down),
  plane direction L = F x x (left of the member, seen from above).
  Rotation TOP: profile top (+y of the section) = F, FRONT: -L, BACK: +L, BELOW: -F. Members use member_section():
  the section seen from the start point looking to the end, as in Tekla (section +x on the right of the member).
  Position Plane LEFT/RIGHT moves the section by half its extent to +L/-L, Position Depth FRONT/BEHIND to +F/-F;
  Plane Offset adds along +L, Depth Offset along +F. Rotation Offset (degrees, right-handed about x) turns the
  positioned section about the reference line.
"""

import math
from collections import namedtuple

# shape: I, U, L, C (lipped C), Z (lipped Z), KU, KL (cold-formed U/angle), CF / HF (hollow, cold-formed / hot-finished),
# CHS (h = b = D, tw = tf = t). I/U: h, b, tw, tf, r (r2 = toe radius, UPN only). L: h = long leg, b = short leg,
# tw = tf = t. C/Z: r = lip length c, tw = tf = t. CF/HF: r = outside corner radius, r2 = inside corner radius.
Section = namedtuple("Section", "name shape h b tw tf r r2")

_I_SERIES = {
    # size    h      b     tw     tf     r
    "HEA": """
    100      96    100    5.0    8.0   12
    120     114    120    5.0    8.0   12
    140     133    140    5.5    8.5   12
    160     152    160    6.0    9.0   15
    180     171    180    6.0    9.5   15
    200     190    200    6.5   10.0   18
    220     210    220    7.0   11.0   18
    240     230    240    7.5   12.0   21
    260     250    260    7.5   12.5   24
    280     270    280    8.0   13.0   24
    300     290    300    8.5   14.0   27
    320     310    300    9.0   15.5   27
    340     330    300    9.5   16.5   27
    360     350    300   10.0   17.5   27
    400     390    300   11.0   19.0   27
    450     440    300   11.5   21.0   27
    500     490    300   12.0   23.0   27
    550     540    300   12.5   24.0   27
    600     590    300   13.0   25.0   27
    650     640    300   13.5   26.0   27
    700     690    300   14.5   27.0   27
    800     790    300   15.0   28.0   30
    900     890    300   16.0   30.0   30
    1000    990    300   16.5   31.0   30
    """,
    "HEB": """
    100     100    100    6.0   10.0   12
    120     120    120    6.5   11.0   12
    140     140    140    7.0   12.0   12
    160     160    160    8.0   13.0   15
    180     180    180    8.5   14.0   15
    200     200    200    9.0   15.0   18
    220     220    220    9.5   16.0   18
    240     240    240   10.0   17.0   21
    260     260    260   10.0   17.5   24
    280     280    280   10.5   18.0   24
    300     300    300   11.0   19.0   27
    320     320    300   11.5   20.5   27
    340     340    300   12.0   21.5   27
    360     360    300   12.5   22.5   27
    400     400    300   13.5   24.0   27
    450     450    300   14.0   26.0   27
    500     500    300   14.5   28.0   27
    550     550    300   15.0   29.0   27
    600     600    300   15.5   30.0   27
    650     650    300   16.0   31.0   27
    700     700    300   17.0   32.0   27
    800     800    300   17.5   33.0   30
    900     900    300   18.5   35.0   30
    1000   1000    300   19.0   36.0   30
    """,
    "HEM": """
    100     120    106   12.0   20.0   12
    120     140    126   12.5   21.0   12
    140     160    146   13.0   22.0   12
    160     180    166   14.0   23.0   15
    180     200    186   14.5   24.0   15
    200     220    206   15.0   25.0   18
    220     240    226   15.5   26.0   18
    240     270    248   18.0   32.0   21
    260     290    268   18.0   32.5   24
    280     310    288   18.5   33.0   24
    300     340    310   21.0   39.0   27
    320     359    309   21.0   40.0   27
    340     377    309   21.0   40.0   27
    360     395    308   21.0   40.0   27
    400     432    307   21.0   40.0   27
    450     478    307   21.0   40.0   27
    500     524    306   21.0   40.0   27
    550     572    306   21.0   40.0   27
    600     620    305   21.0   40.0   27
    650     668    305   21.0   40.0   27
    700     716    304   21.0   40.0   27
    800     814    303   21.0   40.0   30
    900     910    302   21.0   40.0   30
    1000   1008    302   21.0   40.0   30
    """,
    "IPE": """
    80       80     46    3.8    5.2    5
    100     100     55    4.1    5.7    7
    120     120     64    4.4    6.3    7
    140     140     73    4.7    6.9    7
    160     160     82    5.0    7.4    9
    180     180     91    5.3    8.0    9
    200     200    100    5.6    8.5   12
    220     220    110    5.9    9.2   12
    240     240    120    6.2    9.8   15
    270     270    135    6.6   10.2   15
    300     300    150    7.1   10.7   15
    330     330    160    7.5   11.5   18
    360     360    170    8.0   12.7   18
    400     400    180    8.6   13.5   21
    450     450    190    9.4   14.6   21
    500     500    200   10.2   16.0   21
    550     550    210   11.1   17.2   24
    600     600    220   12.0   19.0   24
    """,
}


# U channels: size, h, b, tw, tf, r1, r2
_U_SERIES = {
    "UPN": """
    50       50     38    5.0    7.0    7.0   3.5
    65       65     42    5.5    7.5    7.5   4.0
    80       80     45    6.0    8.0    8.0   4.0
    100     100     50    6.0    8.5    8.5   4.5
    120     120     55    7.0    9.0    9.0   4.5
    140     140     60    7.0   10.0   10.0   5.0
    160     160     65    7.5   10.5   10.5   5.5
    180     180     70    8.0   11.0   11.0   5.5
    200     200     75    8.5   11.5   11.5   6.0
    220     220     80    9.0   12.5   12.5   6.5
    240     240     85    9.5   13.0   13.0   6.5
    260     260     90   10.0   14.0   14.0   7.0
    280     280     95   10.0   15.0   15.0   7.5
    300     300    100   10.0   16.0   16.0   8.0
    320     320    100   14.0   17.5   17.5   8.75
    350     350    100   14.0   16.0   16.0   8.0
    380     380    102   13.5   16.0   16.0   8.0
    400     400    110   14.0   18.0   18.0   9.0
    """,
    "UPE": """
    80       80     50    4.0    7.0   10      0
    100     100     55    4.5    7.5   10      0
    120     120     60    5.0    8.0   12      0
    140     140     65    5.0    9.0   12      0
    160     160     70    5.5    9.5   12      0
    180     180     75    5.5   10.5   12      0
    200     200     80    6.0   11.0   13      0
    220     220     85    6.5   12.0   13      0
    240     240     90    7.0   12.5   15      0
    270     270     95    7.5   13.5   15      0
    300     300    100    9.5   15.0   15      0
    330     330    105   11.0   16.0   18      0
    360     360    110   12.0   17.0   18      0
    400     400    115   13.5   18.0   18      0
    """,
}

# Equal angles: leg a, thicknesses t..., root radius r1 (toe radius r2 = r1 / 2)
_L_EQUAL = """
    20     3              3.5
    25     3 4            3.5
    30     3 4            5
    35     4              5
    40     4 5            6
    45     4.5            7
    50     4 5 6          7
    60     5 6 8          8
    65     7              9
    70     6 7            9
    75     6 8            9
    80     8 10          10
    90     7 8 9 10      11
    100    8 10 12       12
    120    10 12         13
    130    12            14
    150    10 12 15      16
    160    15            17
    180    16 18         18
    200    16 18 20 24   18
    250    28 35         18
"""

# Unequal angles: long leg a, short leg b, thicknesses t..., root radius r1 (r2 = r1 / 2)
_L_UNEQUAL = """
    30   20    3              4
    40   20    4              4
    40   25    4              4
    45   30    4              4.5
    50   30    5              5
    60   30    5              5
    60   40    5 6            6
    65   50    5              6
    70   50    6              7
    75   50    6 8            7
    80   40    6 8            7
    80   60    7              8
    100  50    6 8            8
    100  65    7 8 10        10
    100  75    8 10 12       10
    120  80    8 10 12       11
    125  75    8 10 12       11
    135  65    8 10          11
    150  75    9 10 12 15    12
    150  90    10 12 15      12
    150  100   10 12         12
    200  100   10 12 15      15
    200  150   12 15         15
"""


def _fmt(v):
    return ("%g" % v)


def _build():
    table = {}
    for series, rows in _I_SERIES.items():
        for line in rows.strip().splitlines():
            size, h, b, tw, tf, r = line.split()
            table[series + size] = Section(series + size, "I", float(h), float(b), float(tw), float(tf), float(r), 0.0)
    for series, rows in _U_SERIES.items():
        for line in rows.strip().splitlines():
            size, h, b, tw, tf, r1, r2 = line.split()
            table[series + size] = Section(series + size, "U", float(h), float(b), float(tw), float(tf), float(r1), float(r2))
    for line in _L_EQUAL.strip().splitlines():
        p = line.split()
        a, ts, r = float(p[0]), [float(x) for x in p[1:-1]], float(p[-1])
        for t in ts:
            n = "L%sX%sX%s" % (_fmt(a), _fmt(a), _fmt(t))
            table[n] = Section(n, "L", a, a, t, t, r, r / 2)
    for line in _L_UNEQUAL.strip().splitlines():
        p = line.split()
        a, b, ts, r = float(p[0]), float(p[1]), [float(x) for x in p[2:-1]], float(p[-1])
        for t in ts:
            n = "L%sX%sX%s" % (_fmt(a), _fmt(b), _fmt(t))
            table[n] = Section(n, "L", a, b, t, t, r, r / 2)
    return table


# Hollow sections (sizes common to EN 10219-2 and EN 10210-2): H, B, wall thicknesses. Hot-finished from t = 3 mm.
_RHS = """
    40    40    2 2.5 3 4
    50    50    2.5 3 4 5
    60    60    3 4 5 6
    70    70    3 4 5 6
    80    80    3 4 5 6 8
    90    90    4 5 6 8
    100   100   4 5 6 8 10
    120   120   4 5 6 8 10
    140   140   5 6 8 10
    150   150   5 6 8 10 12.5
    160   160   5 6 8 10 12.5
    180   180   6 8 10 12.5
    200   200   6 8 10 12.5 16
    250   250   8 10 12.5 16
    300   300   8 10 12.5 16
    50    30    2.5 3 4
    60    40    3 4 5
    80    40    3 4 5
    80    60    3 4 5
    100   50    3 4 5 6
    100   60    3 4 5 6
    120   60    4 5 6 8
    120   80    4 5 6 8
    140   80    4 5 6 8
    150   100   5 6 8 10
    160   80    5 6 8 10
    200   100   5 6 8 10
    200   120   6 8 10
    250   150   6 8 10 12.5
    300   200   8 10 12.5 16
"""

_CHS = """
    21.3   2 2.6 3.2
    26.9   2 2.6 3.2
    33.7   2.6 3.2 4
    42.4   2.6 3.2 4
    48.3   2.6 3.2 4 5
    60.3   2.9 3.2 4 5
    76.1   2.9 3.2 4 5 6.3
    88.9   3.2 4 5 6.3
    101.6  4 5 6.3 8
    114.3  3.6 4 5 6.3 8
    139.7  4 5 6.3 8 10
    168.3  4 5 6.3 8 10
    193.7  5 6.3 8 10 12.5
    219.1  5 6.3 8 10 12.5
    244.5  6.3 8 10 12.5
    273    6.3 8 10 12.5
    323.9  6.3 8 10 12.5
    355.6  8 10 12.5 16
    406.4  8 10 12.5 16
    457    10 12.5 16
    508    10 12.5 16
"""

# Cold-formed sections: series, h, b, lip c (0 = none), thicknesses
_COLD = """
    C    100  50  15   1.5 2 2.5
    C    120  50  15   1.5 2 2.5
    C    140  60  20   1.5 2 2.5 3
    C    150  65  20   1.5 2 2.5 3
    C    160  65  20   1.5 2 2.5 3
    C    180  70  20   2 2.5 3
    C    200  70  20   2 2.5 3
    C    200  75  20   2 2.5 3
    C    250  75  20   2 2.5 3
    C    300  90  25   2.5 3
    Z    100  50  15   1.5 2 2.5
    Z    120  50  15   1.5 2 2.5
    Z    140  60  20   1.5 2 2.5 3
    Z    160  65  20   1.5 2 2.5 3
    Z    180  70  20   2 2.5 3
    Z    200  70  20   2 2.5 3
    Z    250  75  20   2 2.5 3
    Z    300  90  25   2.5 3
    KU   100  50  0    2 3 4
    KU   120  50  0    2 3 4
    KU   140  60  0    2 3 4 5
    KU   160  60  0    2 3 4 5
    KU   200  80  0    3 4 5
    KU   250  80  0    3 4 5
    KU   300  100 0    4 5 6
    KL   40   40  0    2 3 4
    KL   50   50  0    2 3 4 5
    KL   60   60  0    2 3 4 5
    KL   80   80  0    3 4 5
    KL   100  100 0    3 4 5 6
    KL   60   40  0    2 3 4
    KL   80   60  0    3 4 5
    KL   100  60  0    3 4 5
"""


def _cf_radius(t):
    """Outside corner radius of cold-formed hollow sections (EN 10219-2)."""
    return 2.0 * t if t <= 6 else 2.5 * t if t <= 10 else 3.0 * t


def hollow(kind, h, b, t):
    ro = _cf_radius(t) if kind == "CF" else 1.5 * t
    ri = ro - t if kind == "CF" else t
    n = "%sRHS%sX%sX%s" % (kind, _fmt(h), _fmt(b), _fmt(t))
    return Section(n, kind, h, b, t, t, ro, ri)


def cold(series, h, b, c, t):
    if series in ("C", "Z", "CFC", "CFS") or (series == "CFO" and c > 0 and abs(c - b / 4.0) > 1e-9):
        n = "%s%sX%sX%sX%s" % (series, _fmt(h), _fmt(b), _fmt(c), _fmt(t))
    else:
        n = "%s%sX%sX%s" % (series, _fmt(h), _fmt(b), _fmt(t))
    if series == "CFO" and c <= 0:
        c = b / 4.0
    return Section(n, series, h, b, t, t, c, 0.0)


# parametric cold-formed series: prefix -> number of values (CFO: 3 or 4)
_COLD_PARAM = (("CFU", (3,)), ("CFC", (4,)), ("CFS", (4,)), ("CFO", (3, 4)), ("CFL", (3,)),
               ("KU", (3,)), ("KL", (3,)), ("C", (4,)), ("Z", (4,)))


def _build_more(table):
    for line in _RHS.strip().splitlines():
        p = [float(x) for x in line.split()]
        for t in p[2:]:
            for kind in ("CF", "HF"):
                if kind == "HF" and t < 3:
                    continue
                s = hollow(kind, p[0], p[1], t)
                table[s.name] = s
    for line in _CHS.strip().splitlines():
        p = [float(x) for x in line.split()]
        for t in p[1:]:
            n = "CHS%sX%s" % (_fmt(p[0]), _fmt(t))
            table[n] = Section(n, "CHS", p[0], p[0], t, t, 0.0, 0.0)
    for line in _COLD.strip().splitlines():
        p = line.split()
        h, b, c = float(p[1]), float(p[2]), float(p[3])
        for t in p[4:]:
            s = cold(p[0], h, b, c, float(t))
            table[s.name] = s


SECTIONS = _build()
_build_more(SECTIONS)


def _key(text):
    k = (text or "").replace(" ", "").upper().replace("*", "X").replace(",", ".")
    if k.startswith("HE") and k[-1:] in ("A", "B", "M") and k[2:-1].isdigit():
        k = "HE" + k[-1] + k[2:-1]                    # HE200A -> HEA200
    elif k.startswith("U") and k[1:].isdigit():
        k = "UPN" + k[1:]                             # U200 -> UPN200
    elif k.startswith("L") and k.count("X") == 1:
        a, t = k[1:].split("X")
        k = "L%sX%sX%s" % (a, a, t)                   # L100X10 -> L100X100X10
    elif k.startswith(("CFRHS", "HFRHS")) and k.count("X") == 1:
        a, t = k[5:].split("X")
        k = "%s%sX%sX%s" % (k[:5], a, a, t)           # CFRHS100X5 -> CFRHS100X100X5
    elif k.startswith("KC") and k[2:3].isdigit():
        k = "CFC" + k[2:]                             # KC60X40X15X3 -> CFC60X40X15X3
    for p in ("CFRHS", "HFRHS", "CHS", "CFU", "CFC", "CFS", "CFO", "CFL", "KU", "KL", "C", "Z", "L"):
        if k.startswith(p):                           # normalise numbers: 2.0 -> 2
            try:
                k = p + "X".join(_fmt(float(x)) for x in k[len(p):].split("X"))
            except ValueError:
                pass
            break
    return k


def lookup(text):
    """Section for a catalogue name (see module doc), else None."""
    return SECTIONS.get(_key(text))


def _nums(text):
    try:
        return [float(x) for x in text.split("X")]
    except ValueError:
        return None


def resolve(text):
    """Section for a catalogue name or a parametric cold-formed / hollow name (C, Z, KU, KL, CFU, CFC, CFS, CFO, CFL,
    CFRHS, HFRHS, CHS with any dimensions), else None."""
    s = lookup(text)
    if s is not None:
        return s
    k = _key(text)
    for prefix, kind in (("CFRHS", "CF"), ("HFRHS", "HF")):
        if k.startswith(prefix):
            v = _nums(k[len(prefix):])
            if v and len(v) == 2:
                v = [v[0], v[0], v[1]]
            if v and len(v) == 3 and v[2] > 0 and 2 * v[2] < min(v[0], v[1]):
                return hollow(kind, v[0], v[1], v[2])
            return None
    if k.startswith("CHS"):
        v = _nums(k[3:])
        if v and len(v) == 2 and 0 < 2 * v[1] < v[0]:
            return Section("CHS%sX%s" % (_fmt(v[0]), _fmt(v[1])), "CHS", v[0], v[0], v[1], v[1], 0.0, 0.0)
        return None
    for series, counts in _COLD_PARAM:
        if k.startswith(series):
            v = _nums(k[len(series):])
            if not v or len(v) not in counts or min(v) <= 0:
                return None
            h, b, t = v[0], v[1], v[-1]
            c = v[2] if len(v) == 4 else 0.0
            if 2 * t >= h or t >= b or (len(v) == 4 and series != "CFO" and (c <= t or c > h / 2)):
                return None
            if series == "CFS" and (0.15 * b <= t or b <= 3 * t):
                return None
            return cold(series, h, b, c, t)
    return None


def names(shape=None):
    return sorted(n for n, s in SECTIONS.items() if shape is None or s.shape == shape)


def _arc(cx, cy, r, a0, n):
    return [(cx + r * math.cos(a0 + (math.pi / 2) * i / n), cy + r * math.sin(a0 + (math.pi / 2) * i / n)) for i in range(n + 1)]


def _rounded_rect(w, h, r, n):
    """Rectangle w x h centred at 0 with corner radius r; always 4 * (n + 1) points (r = 0 gives repeated corners)."""
    pts = []
    for cx, cy, a0 in ((w / 2 - r, -h / 2 + r, -math.pi / 2), (w / 2 - r, h / 2 - r, 0.0),
                       (-w / 2 + r, h / 2 - r, math.pi / 2), (-w / 2 + r, -h / 2 + r, math.pi)):
        pts += _arc(cx, cy, r, a0, n)
    return pts


def _circle(d, n=48):
    r = d / 2.0
    return [(r * math.cos(2 * math.pi * i / n), r * math.sin(2 * math.pi * i / n)) for i in range(n)]


def _thick(line, t):
    """Closed outline of an open centre line (x, y) drawn with thickness t (mitred corners, square ends)."""
    def side(sign):
        pts = []
        n = len(line)
        for i in range(n):
            normals = []
            for j in (i - 1, i):
                if 0 <= j < n - 1:
                    (ax, ay), (bx, by) = line[j], line[j + 1]
                    ln = math.hypot(bx - ax, by - ay)
                    normals.append((-(by - ay) / ln, (bx - ax) / ln))
            if len(normals) == 1:
                nx, ny = normals[0]
                k = 1.0
            else:
                nx, ny = normals[0][0] + normals[1][0], normals[0][1] + normals[1][1]
                ln = math.hypot(nx, ny)
                nx, ny = nx / ln, ny / ln
                k = 1.0 / (nx * normals[0][0] + ny * normals[0][1])
            pts.append((line[i][0] + sign * nx * k * t / 2, line[i][1] + sign * ny * k * t / 2))
        return pts
    return side(1.0) + side(-1.0)[::-1]


def _sigma_line(h, b, c, t):
    x0, y0, e = -b / 2.0, -h / 2.0, min(max(0.15 * b, 2 * t), b / 3.0)
    xl, xr, yb, yt = x0 + t / 2, x0 + b - t / 2, y0 + t / 2, y0 + h - t / 2
    a, d = 0.2 * h, 0.1 * h
    return [(xr, y0 + c), (xr, yb), (xl, yb), (xl, y0 + a), (xl + e, y0 + a + d), (xl + e, y0 + h - a - d),
            (xl, y0 + h - a), (xl, yt), (xr, yt), (xr, y0 + h - c)]


def _omega_line(h, b, f, t):
    xo, yb, yt = b / 2.0 - t / 2, -h / 2.0 + t / 2, h / 2.0 - t / 2
    return [(-(b / 2.0 + f), yb), (-xo, yb), (-xo, yt), (xo, yt), (xo, yb), (b / 2.0 + f, yb)]


def _poly_area(pts):
    return abs(sum(pts[i - 1][0] * pts[i][1] - pts[i][0] * pts[i - 1][1] for i in range(len(pts)))) / 2.0


def loops(s, corner_segments=4):
    """(outer, inner or None): closed outlines (x, y) in mm, centred on the bounding box. Inner has the same point count
    as outer. I: web along y. U, C, KU, CFU, CFC, CFS: web on the left (-x), flanges open to +x. L, KL, CFL: long leg
    along y on the left, short leg along x at the bottom. Z: top flange to +x, bottom flange to -x. CFO: hat open to -y,
    feet to -x and +x (width b + 2 f)."""
    h, b, tw, tf = s.h, s.b, s.tw, s.tf
    x0, y0 = -b / 2.0, -h / 2.0
    if s.shape == "CFS":
        return _thick(_sigma_line(h, b, s.r, tw), tw), None
    if s.shape == "CFO":
        return _thick(_omega_line(h, b, s.r, tw), tw), None
    if s.shape == "I":
        return [(-b / 2, -h / 2), (b / 2, -h / 2), (b / 2, -h / 2 + tf), (tw / 2, -h / 2 + tf), (tw / 2, h / 2 - tf), (b / 2, h / 2 - tf),
                (b / 2, h / 2), (-b / 2, h / 2), (-b / 2, h / 2 - tf), (-tw / 2, h / 2 - tf), (-tw / 2, -h / 2 + tf), (-b / 2, -h / 2 + tf)], None
    if s.shape in ("U", "KU", "CFU"):
        return [(x0, y0), (x0 + b, y0), (x0 + b, y0 + tf), (x0 + tw, y0 + tf), (x0 + tw, y0 + h - tf), (x0 + b, y0 + h - tf),
                (x0 + b, y0 + h), (x0, y0 + h)], None
    if s.shape in ("L", "KL", "CFL"):
        t = tw
        return [(x0, y0), (x0 + b, y0), (x0 + b, y0 + t), (x0 + t, y0 + t), (x0 + t, y0 + h), (x0, y0 + h)], None
    if s.shape in ("C", "CFC"):
        t, c = tw, s.r
        return [(x0, y0), (x0 + b, y0), (x0 + b, y0 + c), (x0 + b - t, y0 + c), (x0 + b - t, y0 + t), (x0 + t, y0 + t),
                (x0 + t, y0 + h - t), (x0 + b - t, y0 + h - t), (x0 + b - t, y0 + h - c), (x0 + b, y0 + h - c),
                (x0 + b, y0 + h), (x0, y0 + h)], None
    if s.shape == "Z":
        # web centred on x = 0; each flange is b wide over the web (top to +x, bottom to -x), lips turned inwards
        t, c = tw, s.r
        xl, xr = -t / 2, t / 2
        pts = [(xr, -h / 2), (xr, h / 2 - t), (xl + b - t, h / 2 - t), (xl + b - t, h / 2 - c), (xl + b, h / 2 - c), (xl + b, h / 2),
               (xl, h / 2), (xl, -h / 2 + t), (xr - b + t, -h / 2 + t), (xr - b + t, -h / 2 + c), (xr - b, -h / 2 + c), (xr - b, -h / 2)]
        return pts, None
    if s.shape in ("CF", "HF"):
        n = corner_segments
        return _rounded_rect(b, h, s.r, n), _rounded_rect(b - 2 * tw, h - 2 * tw, s.r2, n)
    if s.shape == "CHS":
        return _circle(h), _circle(h - 2 * tw)
    raise ValueError("unknown shape " + s.shape)


def outline(s):
    return loops(s)[0]


def area(s, with_radius=True):
    """Cross-section area in mm2 (I/U/L with root/toe radii as in the producer tables, or sharp-cornered as modelled)."""
    k = 1 - math.pi / 4
    t = s.tw
    if s.shape == "I":
        a = 2 * s.b * s.tf + (s.h - 2 * s.tf) * s.tw
        return a + (4 * k * s.r * s.r if with_radius else 0)
    if s.shape == "U":
        a = 2 * s.b * s.tf + (s.h - 2 * s.tf) * s.tw
        return a + (2 * k * (s.r * s.r - s.r2 * s.r2) if with_radius else 0)
    if s.shape == "L":
        a = (s.h + s.b - t) * t
        return a + (k * (s.r * s.r - 2 * s.r2 * s.r2) if with_radius else 0)
    if s.shape in ("KU", "CFU", "C", "CFC", "Z"):
        return (s.h + 2 * (s.b - t) + (2 * (s.r - t) if s.shape not in ("KU", "CFU") else 0)) * t
    if s.shape in ("CFS", "CFO"):
        return _poly_area(loops(s)[0])
    if s.shape in ("KL", "CFL"):
        return (s.h + s.b - t) * t
    if s.shape in ("CF", "HF"):
        return 2 * t * (s.b + s.h - 2 * t) - (4 - math.pi) * (s.r * s.r - s.r2 * s.r2)
    if s.shape == "CHS":
        return math.pi / 4 * (s.h ** 2 - (s.h - 2 * t) ** 2)
    raise ValueError("unknown shape " + s.shape)


# ---------------------------------------------------------------- parametric names and part placement (shared by all hosts)

def _rect(w, h):
    return [(-w / 2.0, -h / 2.0), (w / 2.0, -h / 2.0), (w / 2.0, h / 2.0), (-w / 2.0, h / 2.0)]


def _ishape(b, h, tw, tf):
    return [(-b / 2, -h / 2), (b / 2, -h / 2), (b / 2, -h / 2 + tf), (tw / 2, -h / 2 + tf), (tw / 2, h / 2 - tf), (b / 2, h / 2 - tf),
            (b / 2, h / 2), (-b / 2, h / 2), (-b / 2, h / 2 - tf), (-tw / 2, h / 2 - tf), (-tw / 2, -h / 2 + tf), (-b / 2, -h / 2 + tf)]


def section(text, corner_segments=4):
    """(outer, inner or None) loops in mm, centred on the bounding box, for a catalogue name or a parametric name."""
    import re
    sec = resolve(text)
    if sec is not None:
        return loops(sec, corner_segments)
    key = (text or "").replace(" ", "").upper().replace(",", ".")
    num = r"(\d+(?:\.\d+)?)"
    m = re.match(r"^(R|RECT|FL|BL)" + num + "[X*]" + num + "$", key)
    if m:
        return _rect(float(m.group(2)), float(m.group(3))), None
    m = re.match(r"^(PL|PLT)" + num + "[X*]" + num + "$", key)
    if m:
        return _rect(float(m.group(3)), float(m.group(2))), None
    m = re.match(r"^(RHS|SHS|RR|P)" + num + "[X*]" + num + "[X*]" + num + "$", key)
    if m:
        w, h, t = float(m.group(2)), float(m.group(3)), float(m.group(4))
        return _rect(w, h), _rect(w - 2 * t, h - 2 * t)
    m = re.match(r"^(RO|PIPE|PD)" + num + "[X*]" + num + "$", key)
    if m:
        d, t = float(m.group(2)), float(m.group(3))
        return _circle(d), _circle(d - 2 * t)
    m = re.match(r"^(D|ROD|RD)" + num + "$", key)
    if m:
        return _circle(float(m.group(2))), None
    m = re.match(r"^I" + num + "[X*]" + num + "[X*]" + num + "[X*]" + num + "$", key)
    if m:
        h, b, tw, tf = (float(m.group(i)) for i in range(1, 5))
        return _ishape(b, h, tw, tf), None
    raise ValueError("Unknown profile '%s' (HEA200, IPE300, UPN200, L100x10, CFRHS100x5, CHS114.3x5, C200x70x20x2, ... "
                     "or R200x100, PL20*200, RHS200x100x8, D60, I300x150x7x10)" % text)


def member_section(text, corner_segments=4):
    """section() as placed on a member (beam, column, polybeam) in the member_frame: mirrored in x, because Tekla shows
    the section as seen from the start point looking to the end (the frame's u axis points to the left of that view).
    With TOP the web of a U lies on the left of the member (+L), the flanges open to the right."""
    outer, inner = section(text, corner_segments)
    m = lambda loop: [(-x, y) for x, y in reversed(loop)] if loop else loop
    return m(outer), m(inner)


def section_name(text):
    """Table name for a catalogue profile (HEA200, L100X100X10, ...), else the text as given."""
    sec = resolve(text)
    return sec.name if sec is not None else (text or "").strip()


def extents(outer):
    xs = [p[0] for p in outer]
    ys = [p[1] for p in outer]
    return max(xs) - min(xs), max(ys) - min(ys)


def plate_thickness(profile):
    """PL20, PLT20, PL20*200 or 20 -> 20."""
    import re
    m = re.match(r"^(PLT|PL)?(\d+(?:\.\d+)?)", (profile or "").replace(" ", "").upper().replace(",", "."))
    if not m:
        raise ValueError("Plate profile '%s' not understood (e.g. PL20)" % profile)
    return float(m.group(2))


def _add(a, b): return (a[0] + b[0], a[1] + b[1], a[2] + b[2])
def _sub(a, b): return (a[0] - b[0], a[1] - b[1], a[2] - b[2])
def _mul(a, k): return (a[0] * k, a[1] * k, a[2] * k)
def _dot(a, b): return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]
def _cross(a, b): return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])


def _unit(a):
    n = math.sqrt(_dot(a, a))
    if n < 1e-12:
        raise ValueError("zero length")
    return _mul(a, 1.0 / n)


def _rot(v, axis, deg):
    """v rotated about the unit axis by deg (right-handed)."""
    if not deg:
        return v
    t = math.radians(deg)
    c, s = math.cos(t), math.sin(t)
    return _add(_add(_mul(v, c), _mul(_cross(axis, v), s)), _mul(axis, _dot(axis, v) * (1 - c)))


def work_axes(x):
    """(F, L) depth and plane directions for a member with unit axis x (see module doc)."""
    if abs(x[2]) < 1.0 - 1e-9:
        f = _unit(_sub((0.0, 0.0, 1.0), _mul(x, x[2])))
    else:
        f = (-1.0, 0.0, 0.0) if x[2] > 0 else (1.0, 0.0, 0.0)
    return f, _cross(f, x)


def member_frame(start, end, outer, rotation="TOP", rotation_offset=0.0, plane="MIDDLE", plane_offset=0.0,
                 depth="MIDDLE", depth_offset=0.0):
    """(origin, u, v, w, length): a section point (x, y) lies at origin + x*u + y*v; w = unit axis start -> end.
    All in mm and global coordinates."""
    d = _sub(end, start)
    length = math.sqrt(_dot(d, d))
    if length < 1e-9:
        raise ValueError("Start and end point are equal")
    x = _mul(d, 1.0 / length)
    f, l = work_axes(x)
    rot = (rotation or "TOP").upper()
    v = {"TOP": f, "FRONT": _mul(l, -1), "BACK": l, "BELOW": _mul(f, -1)}.get(rot)
    if v is None:
        raise ValueError("Rotation '%s' (FRONT, TOP, BACK, BELOW)" % rotation)
    u = _cross(v, x)
    w, h = extents(outer)
    ext_f, ext_l = (h, w) if rot in ("TOP", "BELOW") else (w, h)
    pl = (plane or "MIDDLE").upper()
    off_l = {"MIDDLE": 0.0, "LEFT": ext_l / 2.0, "RIGHT": -ext_l / 2.0}.get(pl)
    dp = (depth or "MIDDLE").upper()
    off_f = {"MIDDLE": 0.0, "FRONT": ext_f / 2.0, "BEHIND": -ext_f / 2.0}.get(dp)
    if off_l is None:
        raise ValueError("Position Plane '%s' (LEFT, MIDDLE, RIGHT)" % plane)
    if off_f is None:
        raise ValueError("Position Depth '%s' (MIDDLE, FRONT, BEHIND)" % depth)
    off = _add(_mul(l, off_l + float(plane_offset or 0.0)), _mul(f, off_f + float(depth_offset or 0.0)))
    a = float(rotation_offset or 0.0)
    off, u, v = _rot(off, x, a), _rot(u, x, a), _rot(v, x, a)
    return _add(start, off), u, v, x, length


def _fillets(pts, radius):
    """Arc of the given radius at each inner point (None where there is none: radius 0, straight on or reversing):
    dict(t1, t2 tangent points, c centre, axis unit, turn deg). The tangent length is limited to half the shorter
    segment."""
    res = [None] * len(pts)
    if radius <= 0 or len(pts) < 3:
        return res
    for i in range(1, len(pts) - 1):
        p, a, b = pts[i], pts[i - 1], pts[i + 1]
        d1, d2 = _sub(p, a), _sub(b, p)
        l1, l2 = math.sqrt(_dot(d1, d1)), math.sqrt(_dot(d2, d2))
        d1, d2 = _mul(d1, 1 / l1), _mul(d2, 1 / l2)
        turn = math.acos(max(-1.0, min(1.0, _dot(d1, d2))))
        if turn < 1e-6 or turn > math.pi - 1e-6:
            continue
        r = min(radius, 0.5 * min(l1, l2) / math.tan(turn / 2))
        tl = r * math.tan(turn / 2)
        t1, t2 = _sub(p, _mul(d1, tl)), _add(p, _mul(d2, tl))
        n = _unit(_sub(d2, _mul(d1, _dot(d1, d2))))   # perpendicular to d1 in the bend plane, towards the arc centre
        res[i] = dict(t1=t1, t2=t2, c=_add(t1, _mul(n, r)), axis=_unit(_cross(d1, d2)), turn=math.degrees(turn))
    return res


def fillet_points(points, radius, segments=8):
    """Polyline with arcs of the given radius at the inner points (tangent length limited to half the shorter segment)."""
    pts = [tuple(float(c) for c in p) for p in points]
    fil = _fillets(pts, radius)
    out = [pts[0]]
    for i in range(1, len(pts) - 1):
        f = fil[i]
        if f is None:
            out.append(pts[i])
            continue
        r1 = _sub(f["t1"], f["c"])
        for k in range(segments + 1):
            out.append(_add(f["c"], _rot(r1, f["axis"], f["turn"] * k / segments)))
    out.append(pts[-1])
    return out


def _mitre_vertex(a, wa, b, wb):
    """Corner of two member axes (offset lines of the section origin): the point of line a + t*wa closest to line
    b + s*wb. The mitre plane goes through it, so an offset section (e.g. Depth BEHIND) is mitred at its own corner."""
    r = _sub(a, b)
    c = _dot(wa, wb)
    den = 1.0 - c * c
    if den < 1e-12:
        return a
    t = (c * _dot(r, wb) - _dot(r, wa)) / den
    return _add(a, _mul(wa, t))


def polybeam_rings(points, outer, inner=None, radius=0.0, rotation="TOP", rotation_offset=0.0, plane="MIDDLE",
                   plane_offset=0.0, depth="MIDDLE", depth_offset=0.0):
    """Rings of section points (global mm) at every vertex of the polyline, mitred at the corners:
    (outer_rings, inner_rings or None)."""
    pts = [tuple(float(c) for c in p) for p in points]
    clean = [pts[0]]
    for p in pts[1:]:
        if _dot(_sub(p, clean[-1]), _sub(p, clean[-1])) > 1e-12:
            clean.append(p)
    pts = fillet_points(clean, float(radius or 0.0))
    pts = [p for k, p in enumerate(pts) if k == 0 or _dot(_sub(p, pts[k - 1]), _sub(p, pts[k - 1])) > 1e-12]   # arcs that meet
    if len(pts) < 2:
        raise ValueError("At least 2 different points required")
    # first segment as a beam; the following frames are parallel-transported (rotated by the bend only), so the section
    # does not twist between segments (round sections, out-of-plane polylines) and planar polylines keep their side
    o0, u0, v0, w0, l0 = member_frame(pts[0], pts[1], outer, rotation, rotation_offset, plane, plane_offset, depth, depth_offset)
    off = _sub(o0, pts[0])
    ou, ov = _dot(off, u0), _dot(off, v0)
    frames = [(o0, u0, v0, w0, l0)]
    for i in range(1, len(pts) - 1):
        _, u, v, w, _ = frames[-1]
        d = _sub(pts[i + 1], pts[i])
        ln = math.sqrt(_dot(d, d))
        x = _mul(d, 1.0 / ln)
        ax = _cross(w, x)
        s = math.sqrt(_dot(ax, ax))
        if s > 1e-12:
            ang = math.degrees(math.atan2(s, _dot(w, x)))
            ax = _mul(ax, 1.0 / s)
            u, v = _rot(u, ax, ang), _rot(v, ax, ang)
        elif _dot(w, x) < 0:
            u = _mul(u, -1)
        frames.append((_add(pts[i], _add(_mul(u, ou), _mul(v, ov))), u, v, x, ln))

    def ring(loop, k):
        if loop is None:
            return None
        seg = frames[min(k, len(frames) - 1)] if k == 0 else frames[k - 1]
        o, u, v, w, length = seg
        base = o if k == 0 else _add(o, _mul(w, length))
        res = []
        for x, y in loop:
            p = _add(base, _add(_mul(u, x), _mul(v, y)))
            if 0 < k < len(pts) - 1:
                n = _unit(_add(w, frames[k][3]))    # mitre plane: normal = mean direction
                vertex = _mitre_vertex(base, w, frames[k][0], frames[k][3])
                s = -_dot(_sub(p, vertex), n) / _dot(w, n)
                p = _add(p, _mul(w, s))
            res.append(p)
        return res

    outer_rings = [ring(outer, k) for k in range(len(pts))]
    inner_rings = [ring(inner, k) for k in range(len(pts))] if inner else None
    return outer_rings, inner_rings


def polybeam_pieces(points, outer, radius=0.0, rotation="TOP", rotation_offset=0.0, plane="MIDDLE",
                    plane_offset=0.0, depth="MIDDLE", depth_offset=0.0):
    """Exact solid description of a poly beam (same placement as polybeam_rings), for CAD hosts: a list of
      ("straight", origin, u, v, w, length, start_mitre, end_mitre)  section at origin (x -> u, y -> v) extruded along
          w by length, cut by the mitre planes (point, normal pointing along the member) or None
      ("bend", origin, u, v, centre, axis, angle)  section at origin revolved about the arc axis by angle (degrees)."""
    pts = [tuple(float(c) for c in p) for p in points]
    clean = [pts[0]]
    for p in pts[1:]:
        if _dot(_sub(p, clean[-1]), _sub(p, clean[-1])) > 1e-12:
            clean.append(p)
    pts = clean
    if len(pts) < 2:
        raise ValueError("At least 2 different points required")
    fil = _fillets(pts, float(radius or 0.0))
    o0, u, v, w, _ = member_frame(pts[0], pts[1], outer, rotation, rotation_offset, plane, plane_offset, depth, depth_offset)
    off = _sub(o0, pts[0])
    ou, ov = _dot(off, u), _dot(off, v)
    at = lambda p, u, v: _add(p, _add(_mul(u, ou), _mul(v, ov)))
    res = []
    start, mitre = pts[0], None
    for i in range(1, len(pts)):
        f = fil[i] if i < len(pts) - 1 else None
        end = f["t1"] if f else pts[i]
        d = _sub(end, start)
        ln = math.sqrt(_dot(d, d))
        end_mitre = None
        if i < len(pts) - 1 and f is None:
            x = _unit(_sub(pts[i + 1], pts[i]))
            if _dot(w, x) > -1 + 1e-9:
                n = _unit(_add(w, x))
                end_mitre = (at(pts[i], u, v), n)
        if ln > 1e-9:
            if end_mitre is not None:
                # mitre through the corner of the offset axes (as polybeam_rings)
                ax = _cross(w, x)
                s = math.sqrt(_dot(ax, ax))
                u2, v2 = (u, v) if s < 1e-12 else (_rot(u, _mul(ax, 1 / s), math.degrees(math.atan2(s, _dot(w, x)))),
                                                   _rot(v, _mul(ax, 1 / s), math.degrees(math.atan2(s, _dot(w, x)))))
                end_mitre = (_mitre_vertex(at(pts[i], u, v), w, at(pts[i], u2, v2), x), end_mitre[1])
            res.append(("straight", at(start, u, v), u, v, w, ln, mitre, end_mitre))
        if i == len(pts) - 1:
            break
        if f is not None:
            res.append(("bend", at(f["t1"], u, v), u, v, f["c"], f["axis"], f["turn"]))
            u, v = _rot(u, f["axis"], f["turn"]), _rot(v, f["axis"], f["turn"])
            w = _unit(_sub(pts[i + 1], pts[i]))
            start, mitre = f["t2"], None
        else:
            x = _unit(_sub(pts[i + 1], pts[i]))
            ax = _cross(w, x)
            s = math.sqrt(_dot(ax, ax))
            if s > 1e-12:
                ang = math.degrees(math.atan2(s, _dot(w, x)))
                ax = _mul(ax, 1.0 / s)
                u, v = _rot(u, ax, ang), _rot(v, ax, ang)
            elif _dot(w, x) < 0:
                u = _mul(u, -1)
            w = x
            start, mitre = pts[i], end_mitre
    return res


def round_section(text):
    """(outer diameter, inner diameter or None) for round sections (CHS, RO, PIPE, D, ...), else None: CAD hosts build
    them from true circles instead of the polygon loops."""
    import re
    sec = resolve(text)
    if sec is not None:
        return (sec.h, sec.h - 2 * sec.tw) if sec.shape == "CHS" else None
    key = (text or "").replace(" ", "").upper().replace(",", ".")
    num = r"(\d+(?:\.\d+)?)"
    m = re.match(r"^(RO|PIPE|PD)" + num + "[X*]" + num + "$", key)
    if m:
        d, t = float(m.group(2)), float(m.group(3))
        return d, d - 2 * t
    m = re.match(r"^(D|ROD|RD)" + num + "$", key)
    if m:
        return float(m.group(2)), None
    return None


def chamfer_outline(points, chamfers):
    """Corner points with straight chamfers (size per corner, the list repeats its last value)."""
    pts = [tuple(float(c) for c in p) for p in points]
    ch = [float(c) for c in (chamfers or [])]
    if not ch or all(c <= 0 for c in ch):
        return pts
    out = []
    n = len(pts)
    for i, p in enumerate(pts):
        c = ch[min(i, len(ch) - 1)]
        if c <= 0:
            out.append(p)
            continue
        a, b = pts[i - 1], pts[(i + 1) % n]
        da, db = _sub(a, p), _sub(b, p)
        la, lb = math.sqrt(_dot(da, da)), math.sqrt(_dot(db, db))
        out.append(_add(p, _mul(da, min(c, la / 2) / la)))
        out.append(_add(p, _mul(db, min(c, lb / 2) / lb)))
    return out


def plate_solid(points, chamfers, thickness, depth="MIDDLE", depth_offset=0.0):
    """(base points, extrusion vector) in global mm. Plate normal: global +Z for horizontal plates, otherwise from the
    point order (right hand). Depth FRONT = plate on the normal side of the outline, BEHIND = opposite, MIDDLE = centred."""
    pts = [tuple(float(c) for c in p) for p in points]
    if len(pts) > 3 and _dot(_sub(pts[0], pts[-1]), _sub(pts[0], pts[-1])) < 1e-12:
        pts = pts[:-1]
    if len(pts) < 3:
        raise ValueError("A plate needs at least 3 points")
    n = [0.0, 0.0, 0.0]
    for i in range(len(pts)):                       # Newell normal
        c, d = pts[i], pts[(i + 1) % len(pts)]
        n[0] += (c[1] - d[1]) * (c[2] + d[2])
        n[1] += (c[2] - d[2]) * (c[0] + d[0])
        n[2] += (c[0] - d[0]) * (c[1] + d[1])
    n = _unit(tuple(n))
    if abs(n[2]) > 1e-6 and n[2] < 0:
        n = _mul(n, -1)
    t = float(thickness)
    dp = (depth or "MIDDLE").upper()
    shift = {"MIDDLE": -t / 2.0, "FRONT": 0.0, "BEHIND": -t}.get(dp)
    if shift is None:
        raise ValueError("Position Depth '%s' (MIDDLE, FRONT, BEHIND)" % depth)
    shift += float(depth_offset or 0.0)
    base = [_add(p, _mul(n, shift)) for p in chamfer_outline(pts, chamfers)]
    return base, _mul(n, t)

