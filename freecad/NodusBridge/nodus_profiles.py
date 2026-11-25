"""Steel section tables for the Nodus bridges (shared by Blender and FreeCAD; keep both copies identical:
blender/nodus_bridge/profiles.py and freecad/NodusBridge/nodus_profiles.py).

Entered by hand for Nodus from the nominal dimensions of the European standards, cross-checked against public steel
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
All dimensions in mm. I/U/L and cold-formed sections are modelled with straight edges (root, toe and bending radii
ignored; UPN flanges parallel with the mean flange thickness tf). Hollow sections are modelled with their corner radii.

Names (case and spaces ignored, x or *):
  HEA200, HE 200 A, IPE300, UPN200, U200, UPE200, L100x10, L100x100x10, L100x65x8,
  CFRHS100x100x5, CFRHS100x5 (square), HFRHS200x100x8, CHS114.3x5,
  C200x70x20x2 (lipped C: h x b x lip x t), Z200x70x20x2 (lipped Z), KU200x80x3 (cold-formed U: h x b x t),
  KL80x60x4 (cold-formed angle: a x b x t).
Other parametric shapes (rectangles, plates, round bars, ...) are handled by the bridges.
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
    n = ("%s%sX%sX%sX%s" % (series, _fmt(h), _fmt(b), _fmt(c), _fmt(t))) if series in ("C", "Z") else ("%s%sX%sX%s" % (series, _fmt(h), _fmt(b), _fmt(t)))
    return Section(n, series, h, b, t, t, c, 0.0)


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
    for p in ("CFRHS", "HFRHS", "CHS", "KU", "KL", "C", "Z", "L"):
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
    """Section for a catalogue name or a parametric cold-formed / hollow name (C, Z, KU, KL, CFRHS, HFRHS, CHS with
    any dimensions), else None."""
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
    for series, count in (("KU", 3), ("KL", 3), ("C", 4), ("Z", 4)):
        if k.startswith(series):
            v = _nums(k[len(series):])
            if v and len(v) == count and v[-1] > 0:
                return cold(series, v[0], v[1], v[2] if count == 4 else 0.0, v[-1])
            return None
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


def loops(s, corner_segments=4):
    """(outer, inner or None): closed outlines (x, y) in mm, centred on the bounding box. Inner has the same point count
    as outer. I: web along y. U, C, KU: web on the left (-x), flanges open to +x. L, KL: long leg along y on the left,
    short leg along x at the bottom. Z: top flange to +x, bottom flange to -x."""
    h, b, tw, tf = s.h, s.b, s.tw, s.tf
    x0, y0 = -b / 2.0, -h / 2.0
    if s.shape == "I":
        return [(-b / 2, -h / 2), (b / 2, -h / 2), (b / 2, -h / 2 + tf), (tw / 2, -h / 2 + tf), (tw / 2, h / 2 - tf), (b / 2, h / 2 - tf),
                (b / 2, h / 2), (-b / 2, h / 2), (-b / 2, h / 2 - tf), (-tw / 2, h / 2 - tf), (-tw / 2, -h / 2 + tf), (-b / 2, -h / 2 + tf)], None
    if s.shape in ("U", "KU"):
        return [(x0, y0), (x0 + b, y0), (x0 + b, y0 + tf), (x0 + tw, y0 + tf), (x0 + tw, y0 + h - tf), (x0 + b, y0 + h - tf),
                (x0 + b, y0 + h), (x0, y0 + h)], None
    if s.shape in ("L", "KL"):
        t = tw
        return [(x0, y0), (x0 + b, y0), (x0 + b, y0 + t), (x0 + t, y0 + t), (x0 + t, y0 + h), (x0, y0 + h)], None
    if s.shape == "C":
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
    if s.shape in ("KU", "C", "Z"):
        return (s.h + 2 * (s.b - t) + (2 * (s.r - t) if s.shape != "KU" else 0)) * t
    if s.shape == "KL":
        return (s.h + s.b - t) * t
    if s.shape in ("CF", "HF"):
        return 2 * t * (s.b + s.h - 2 * t) - (4 - math.pi) * (s.r * s.r - s.r2 * s.r2)
    if s.shape == "CHS":
        return math.pi / 4 * (s.h ** 2 - (s.h - 2 * t) ** 2)
    raise ValueError("unknown shape " + s.shape)
