# Copyright (c) 2026 Lukas Wieser
# SPDX-License-Identifier: MPL-2.0
#
# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Generates examples/stair-tower-frame-exc2.prmtrs: stair tower with connections for FreeCAD (AET4FreeCAD bolts).

    python3 tools/gen-stair-tower-frame.py examples/stair-tower-frame-exc2.prmtrs [--run]

--run switches 'In FreeCAD erzeugen' on (for tests). Profiles: change PROFILES below (result of the static check in
docs/stair-tower-statics.md).
"""

import hashlib
import json
import pathlib
import re
import sys
import uuid

# ------------------------------------------------------------------ profiles / materials (see statics report)
PROFILES = {
    # result of tools/stair-tower-statics.py (docs/stair-tower-statics.md): columns, beams and stringers are governed by
    # detailing (tread connection -> stringer UPE200 -> landing beam UPE200 -> column flange HEA200), not by strength
    "column": "HEA200", "beam": "UPE200", "stringer": "UPE200", "brace": "L60*6",
    "handrail": "RO42.4*3.2", "knee": "RO33.7*3.2", "post": "RO48.3*3.2",
    "endplate": "PL15", "gusset": "PL10", "finplate": "PL10", "baseplate": "PL20", "tread": "PL30", "grating": "PL30", "toe": "PL5", "postplate": "PL20",
}
SECTION = {   # dimensions the frame node needs (from the section tables, EN 10365)
    "HEA160": dict(h=152, tw=6), "HEA180": dict(h=171, tw=6), "HEA200": dict(h=190, tw=6.5), "HEA220": dict(h=210, tw=7), "HEA240": dict(h=230, tw=7.5), "HEB200": dict(h=200, tw=9),
    "UPE140": dict(h=140, b=65, tf=9), "UPE160": dict(h=160, b=70, tf=9.5), "UPE180": dict(h=180, b=75, tf=10.5), "UPE200": dict(h=200, b=80, tf=11),
    "UPE220": dict(h=220, b=85, tf=12), "UPE240": dict(h=240, b=90, tf=12.5),
}
MAT_MAIN, MAT_SEC, FINISH = "S355J2", "S235JR", "FEUERVERZINKT"

RUN = "--run" in sys.argv

# ports of the Stair Tower Frame node, read from its source (no second list to keep in step)
_SRC = (pathlib.Path(__file__).resolve().parent.parent / "src/Parametrus.Nodes.Standard/StairTowerFrameNode.cs").read_text(encoding="utf-8")
FRAME_IN = re.findall(r'AddInput<[^>]+>\("([^"]+)"', _SRC)
FRAME_OUT = re.findall(r'AddOutput<[^>]+>\("([^"]+)"', _SRC)

PORTS = {
    "freecad.bim.beamfromline": ["Line", "Profile", "Attributes", "Position", "Run"],
    "freecad.part.attributes": ["Name", "Profile", "Material", "Finish", "Class", "Phase", "User Attributes"],
    "freecad.part.positionsettings": ["Plane", "Plane Offset", "Rotation", "Rotation Offset", "Depth", "Depth Offset"],
    "freecad.bim.beam": ["Start", "End", "Profile", "Material", "Class", "Name", "Part Prefix", "Assembly Prefix", "Finish",
                         "Position Plane", "Plane Offset", "Rotation", "Rotation Offset", "Position Depth", "Depth Offset", "Run"],
    "freecad.bim.polybeam": ["Points", "Chamfer Radius", "Profile", "Material", "Class", "Name", "Part Prefix", "Assembly Prefix", "Finish",
                             "Position Plane", "Plane Offset", "Rotation", "Rotation Offset", "Position Depth", "Depth Offset", "Run"],
    "freecad.bim.column": ["Base", "Height", "Profile", "Material", "Class", "Name", "Part Prefix", "Assembly Prefix", "Finish",
                           "Position Plane", "Plane Offset", "Rotation", "Rotation Offset", "Position Depth", "Depth Offset", "Run"],
    "freecad.bim.plate": ["Outline", "Chamfer", "Profile", "Material", "Class", "Name", "Part Prefix", "Assembly Prefix", "Finish",
                          "Position Depth", "Depth Offset", "Run"],
    "freecad.aet.bolts": ["Part", "Point", "Normal", "X Direction", "Spacing X", "Spacing Y", "Size", "Standard", "Hole Clearance",
                          "Holes", "Checking Distance", "Run"],
    "freecad.model.setprop": ["Object", "Name", "Value", "Run"],
    "std.struct.stairtowerframe": FRAME_IN,
    "std.tree.combine": None, "core.input.textbox": ["Input"], "core.input.slider": [], "core.input.toggle": [],
    "core.component.input": ["Default"], "core.component.output": ["Data"],
    "std.text.split": ["Text", "Separators", "Remove Empty"], "std.text.tonumber": ["Text"],
}
OUT = FRAME_OUT
O = {k: i for i, k in enumerate(OUT)}


def val(v):
    tag = "bool" if isinstance(v, bool) else "num" if isinstance(v, float) else "int" if isinstance(v, int) else "str"
    return {"{0}": [{"t": tag, "v": ("1" if v else "0") if isinstance(v, bool) else str(v)}]}


class Graph:
    def __init__(self, seed):
        self.nodes, self.wires, self.seed, self.n = [], [], seed, 0

    def nid(self):
        self.n += 1
        return str(uuid.uuid5(uuid.NAMESPACE_URL, "parametrus-stairtowerframe/%s/%d" % (self.seed, self.n)))

    def add(self, t, x, y, label=None, state=None, data=None, extra=None):
        i = self.nid()
        o = {"id": i, "type": t, "x": x, "y": y}
        if label:
            o["label"] = label
        if state:
            o["state"] = state
        names = PORTS.get(t)
        if names:
            ins = [{"name": nm} for nm in names]
            for k, v in (data or {}).items():
                ins[names.index(k)]["data"] = val(v)
            o["inputs"] = ins
        if extra:
            o.update(extra)
        self.nodes.append(o)
        return i

    def w(self, a, ao, b, bi, btype=None):
        if isinstance(ao, str):
            ao = O[ao]
        if isinstance(bi, str):
            bi = PORTS[btype].index(bi)
        self.wires.append({"from": a, "output": ao, "to": b, "input": bi})

    def json(self, desc=None):
        g = {"format": "parametrus-graph", "version": 1, "nodes": self.nodes, "wires": self.wires}
        if desc:
            g["meta"] = {"description": desc}
        return g


def component(cid, name, desc, build):
    g = Graph(cid)
    build(g)
    # The id ends with a hash of the content: a definition with the same id, but other content, that is already known
    # (older version in the components folder or from a file opened before) would otherwise replace this one on load.
    body = json.dumps([name, desc, g.json()], sort_keys=True, ensure_ascii=False)
    cid = cid + "." + hashlib.sha1(body.encode("utf-8")).hexdigest()[:10]
    return {"format": "parametrus-component", "id": cid, "name": name, "category": "Custom", "subcategory": "Treppenturm",
            "description": desc, "keywords": "stair tower treppenturm", "symbol": "", "revision": 1, "kind": "component",
            "graph": g.json()}


def cin(g, label, y, x=0, optional=False):
    return g.add("core.component.input", x, y, label, state={"optional": "1"} if optional else None)


def cout(g, label, y, x=1400):
    return g.add("core.component.output", x, y, label)


NO_SHARE = {"share": "0", "deleteOnRemove": "1"}

# ------------------------------------------------------------------ component: member with bolted connection plates


def beam_from_line(g, x, y, label, line, prof, mat, fin, name, cls, run, rot=None, depth="MIDDLE", pof=None, dof=None, share=False):
    """Beam From Line with 'Part Attributes' and 'Position Settings' (one bundle per line when rotation/offsets are lists)."""
    ta, tp, tb = "freecad.part.attributes", "freecad.part.positionsettings", "freecad.bim.beamfromline"
    a = g.add(ta, x, y + 250, "Attribute " + label)
    for src, port in [(name, "Name"), (prof, "Profile"), (mat, "Material"), (fin, "Finish"), (cls, "Class")]:
        if src is not None:
            g.w(src, 0, a, port, ta)
    p = g.add(tp, x, y + 450, "Lage " + label, data={"Plane": "MIDDLE", "Depth": depth})
    for src, port in [(rot, "Rotation"), (pof, "Plane Offset"), (dof, "Depth Offset")]:
        if src is not None:
            g.w(src, 0, p, port, tp)
    b = g.add(tb, x + 250, y, label, state={"deleteOnRemove": "1"} if share else dict(NO_SHARE))
    g.w(line, 0, b, "Line", tb)
    g.w(a, 0, b, "Attributes", tb)
    g.w(p, 0, b, "Position", tb)
    g.w(run, 0, b, "Run", tb)
    return b


def build_member(g, poly=False, brace=False):
    """Beam (or mitred polybeam) + plates + bolt groups: inputs in this order (sorted by y).
    brace: angles with plane/depth offset, gusset outlines in the plate mid-plane."""
    ys = iter(range(0, 3000, 100))
    if poly:
        S, R = cin(g, "Points", next(ys)), cin(g, "Rotation", next(ys))
        E = None
    else:
        S, R = cin(g, "Line", next(ys)), cin(g, "Rotation", next(ys))
    PO, BP, BN, BX = cin(g, "Plate Outline", next(ys)), cin(g, "Bolt Point", next(ys)), cin(g, "Bolt Normal", next(ys)), cin(g, "Bolt X", next(ys))
    PR, PPR = cin(g, "Profile", next(ys)), cin(g, "Plate Profile", next(ys))
    SX, SY, SZ = cin(g, "Spacing X", next(ys)), cin(g, "Spacing Y", next(ys), optional=True), cin(g, "Bolt Size", next(ys))
    MAT, FIN, NAME, CLS = cin(g, "Material", next(ys)), cin(g, "Finish", next(ys)), cin(g, "Name", next(ys)), cin(g, "Class", next(ys))
    RUN_ = cin(g, "Run", next(ys))
    RUNC = cin(g, "Run Connections", next(ys))
    RUNB = cin(g, "Run Bolts", next(ys))
    if brace:
        POF, DOF = cin(g, "Plane Offset", next(ys), optional=True), cin(g, "Depth Offset", next(ys), optional=True)
    if poly:
        t = "freecad.bim.polybeam"
        b = g.add(t, 500, 0, "Wange (Polybeam, Gehrung)", state=dict(NO_SHARE),
                  data={"Position Plane": "MIDDLE", "Position Depth": "BEHIND", "Part Prefix": "B", "Assembly Prefix": "A"})
        for src, port in [(S, "Points"), (R, "Rotation"), (PR, "Profile"), (MAT, "Material"), (FIN, "Finish"), (NAME, "Name"), (CLS, "Class"), (RUN_, "Run")]:
            g.w(src, 0, b, port, t)
    else:
        b = beam_from_line(g, 500, 0, "Verbände" if brace else "Träger", S, PR, MAT, FIN, NAME, CLS, RUN_, R,
                           "MIDDLE" if brace else "BEHIND", POF if brace else None, DOF if brace else None)
    t = "freecad.bim.plate"
    p = g.add(t, 500, 700, "Knotenbleche" if brace else "Anschlussbleche", state={"deleteOnRemove": "1"},
              data={"Position Depth": "MIDDLE" if brace else "FRONT", "Class": "99", "Name": "KNOTENBLECH" if brace else "BLECH", "Part Prefix": "P"})
    for src, port in [(PO, "Outline"), (PPR, "Profile"), (MAT, "Material"), (FIN, "Finish"), (RUNC, "Run")]:
        g.w(src, 0, p, port, t)
    t = "freecad.aet.bolts"
    bo = g.add(t, 950, 700, "Schrauben", state={"deleteOnRemove": "1"}, data={"Standard": "ISO4014", "Hole Clearance": "2", "Holes": True})
    for src, port in [(BP, "Point"), (BN, "Normal"), (BX, "X Direction"), (SX, "Spacing X"), (SY, "Spacing Y"), (SZ, "Size"), (RUNB, "Run")]:
        g.w(src, 0, bo, port, t)
    g.w(p, 0, bo, "Part", t)
    g.w(b, 0, cout(g, "Members", 0), 0)
    g.w(p, 0, cout(g, "Plates", 100), 0)
    g.w(bo, 0, cout(g, "Bolts", 200), 0)
    g.w(bo, 1, cout(g, "Bolt Length", 300), 0)


def build_column(g):
    B, H, PO = cin(g, "Base", 0), cin(g, "Height", 100), cin(g, "Base Plate Outline", 200)
    PR, PPR, MAT, FIN, RUN_ = cin(g, "Profile", 300), cin(g, "Plate Profile", 400), cin(g, "Material", 500), cin(g, "Finish", 600), cin(g, "Run", 700)
    RUNC = cin(g, "Run Connections", 800)
    t = "freecad.bim.column"
    # Rotation FRONT: section depth along global Y (main beams on the flanges, edge beams on the web)
    c = g.add(t, 500, 0, "Stützen", state=dict(NO_SHARE), data={"Rotation": "FRONT", "Class": "4", "Name": "STUETZE", "Part Prefix": "C", "Assembly Prefix": "S"})
    for src, port in [(B, "Base"), (H, "Height"), (PR, "Profile"), (MAT, "Material"), (FIN, "Finish"), (RUN_, "Run")]:
        g.w(src, 0, c, port, t)
    t = "freecad.bim.plate"
    p = g.add(t, 500, 600, "Fußplatten", state={"deleteOnRemove": "1"}, data={"Position Depth": "BEHIND", "Class": "99", "Name": "FUSSPLATTE", "Part Prefix": "P"})
    for src, port in [(PO, "Outline"), (PPR, "Profile"), (MAT, "Material"), (FIN, "Finish"), (RUNC, "Run")]:
        g.w(src, 0, p, port, t)
    g.w(c, 0, cout(g, "Columns", 0, 1000), 0)
    g.w(p, 0, cout(g, "Base Plates", 100, 1000), 0)


def build_railing(g):
    ys = iter(range(0, 3000, 100))
    HL, KL = cin(g, "Handrail", next(ys)), cin(g, "Knee Rail", next(ys))
    PB, PH, TB = cin(g, "Post Base", next(ys)), cin(g, "Post Height", next(ys)), cin(g, "Toe Board Outline", next(ys))
    PO, BP, BN, BX_ = cin(g, "Post Plate Outline", next(ys)), cin(g, "Bolt Point", next(ys)), cin(g, "Bolt Normal", next(ys)), cin(g, "Bolt X", next(ys))
    PHR, PKN, PPO, PTO = cin(g, "Handrail Profile", next(ys)), cin(g, "Knee Rail Profile", next(ys)), cin(g, "Post Profile", next(ys)), cin(g, "Toe Board Profile", next(ys))
    PPL, SX, SZ, BR = cin(g, "Plate Profile", next(ys)), cin(g, "Spacing X", next(ys)), cin(g, "Bolt Size", next(ys)), cin(g, "Bend Radius", next(ys))
    MAT, FIN, RUN_ = cin(g, "Material", next(ys)), cin(g, "Finish", next(ys)), cin(g, "Run", next(ys))
    RUNC, RUNB = cin(g, "Run Connections", next(ys)), cin(g, "Run Bolts", next(ys))
    outs = []
    # handrails: polybeams with arcs (pipe bends) where they turn down into the end posts
    t = "freecad.bim.polybeam"
    n = g.add(t, 500, 0, "Handlauf (Rohrbögen)", state={"deleteOnRemove": "1"},
              data={"Position Plane": "MIDDLE", "Position Depth": "MIDDLE", "Class": "12", "Name": "HANDLAUF", "Part Prefix": "R", "Assembly Prefix": "G"})
    for src, port in [(HL, "Points"), (BR, "Chamfer Radius"), (PHR, "Profile"), (MAT, "Material"), (FIN, "Finish"), (RUN_, "Run")]:
        g.w(src, 0, n, port, t)
    outs.append(n)
    nm = g.add("core.input.textbox", 200, 2500, "Name KNIELEISTE", {"text": "KNIELEISTE", "multiline": "0"})
    cl = g.add("core.input.textbox", 200, 2550, "Klasse KNIELEISTE", {"text": "12", "multiline": "0"})
    outs.append(beam_from_line(g, 500, 700, "Knieleiste", KL, PKN, MAT, FIN, nm, cl, RUN_, share=True))
    t = "freecad.bim.column"
    n = g.add(t, 500, 1400, "Pfosten", state={"deleteOnRemove": "1"}, data={"Class": "12", "Name": "PFOSTEN", "Part Prefix": "R"})
    for src, port in [(PB, "Base"), (PH, "Height"), (PPO, "Profile"), (MAT, "Material"), (FIN, "Finish"), (RUN_, "Run")]:
        g.w(src, 0, n, port, t)
    outs.append(n)
    t = "freecad.bim.plate"
    n = g.add(t, 500, 2000, "Fußleisten", state={"deleteOnRemove": "1"}, data={"Position Depth": "MIDDLE", "Class": "12", "Name": "FUSSLEISTE", "Part Prefix": "R"})
    for src, port in [(TB, "Outline"), (PTO, "Profile"), (MAT, "Material"), (FIN, "Finish"), (RUN_, "Run")]:
        g.w(src, 0, n, port, t)
    outs.append(n)
    # post foot plates (welded to the posts) bolted to the top flanges
    p = g.add(t, 500, 2500, "Pfosten-Fußplatten", state={"deleteOnRemove": "1"},
              data={"Position Depth": "FRONT", "Class": "12", "Name": "PFOSTENPLATTE", "Part Prefix": "P"})
    for src, port in [(PO, "Outline"), (PPL, "Profile"), (MAT, "Material"), (FIN, "Finish"), (RUNC, "Run")]:
        g.w(src, 0, p, port, t)
    t = "freecad.aet.bolts"
    bo = g.add(t, 950, 2500, "Schrauben Pfosten", state={"deleteOnRemove": "1"}, data={"Standard": "ISO4014", "Hole Clearance": "2", "Holes": True})
    for src, port in [(BP, "Point"), (BN, "Normal"), (BX_, "X Direction"), (SX, "Spacing X"), (SZ, "Size"), (RUNB, "Run")]:
        g.w(src, 0, bo, port, t)
    g.w(p, 0, bo, "Part", t)
    comb = g.add("std.tree.combine", 950, 600, "Alle", extra={"inputCount": len(outs), "inputs": [{"name": "D%d" % (k + 1)} for k in range(len(outs))]})
    for k, o in enumerate(outs):
        g.w(o, 0, comb, k)
    g.w(comb, 0, cout(g, "Parts", 0, 1300), 0)
    g.w(p, 0, cout(g, "Plates", 100, 1300), 0)
    g.w(bo, 0, cout(g, "Bolts", 200, 1300), 0)


COMP_MEMBER = component("custom.treppenturm-traeger-anschluss", "Träger mit Anschlussblechen",
                        "Träger (Rotation je Stück vom Treppenturm-Node) mit Anschlussblechen und Schraubengarnituren (AET4FreeCAD): "
                        "Stirnplatten, Fahnenbleche. Die Bleche sind mit dem Träger bzw. der Stütze verschweißt gedacht.", build_member)
COMP_STRINGER = component("custom.treppenturm-wange", "Treppenwange mit Stirnplatten",
                          "Treppenwange als Polybeam: geneigtes Stück und horizontale Stücke gleichen Profils an den Podesten, "
                          "auf Gehrung geschnitten und verschweißt; Stirnplatten am Podestträgersteg mit Schraubengarnituren (AET4FreeCAD).",
                          lambda g: build_member(g, poly=True))
COMP_BRACE = component("custom.treppenturm-verband", "Verband mit Knotenblechen",
                       "Winkelverbände (Rotation und Ebenen-Versatz je Stab vom Treppenturm-Node: angeschlossener Schenkel am Knotenblech) "
                       "mit Knotenblechen und je 2 Schrauben pro Ende (AET4FreeCAD). Die Knotenbleche sind an Stütze bzw. Träger geschweißt.",
                       lambda g: build_member(g, brace=True))
COMP_COLUMN = component("custom.treppenturm-stuetze", "Stütze mit Fußplatte",
                        "Stützen (Profilhöhe in Y-Richtung) mit Fußplatten.", build_column)
COMP_RAIL = component("custom.treppenturm-gelaender", "Geländer EN ISO 14122-3",
                      "Handlauf, Knieleiste, Pfosten und Fußleisten nach EN ISO 14122-3.", build_railing)

# ------------------------------------------------------------------ main graph
G = Graph("main")
Y = 0
S = {}
for key, label, mn, mx, v in [("Height", "Höhe oberstes Podest [mm]", 2000, 30000, 9000), ("Flights", "Anzahl Läufe", 2, 20, 4),
                              ("Flight Width", "Laufbreite lichte [mm]", 600, 1600, 800), ("Flight Gap", "Treppenauge [mm]", 0, 1000, 200),
                              ("Landing Depth", "Podesttiefe Achsmaß [mm]", 1000, 2500, 1200), ("Target Rise", "Ziel-Steigung [mm]", 150, 220, 190),
                              ("Rotation", "Drehung [Grad]", 0, 360, 0), ("Post Spacing", "Pfostenabstand max. [mm]", 800, 1500, 1500)]:
    S[key] = G.add("core.input.slider", 0, Y, label, {"min": str(mn), "max": str(mx), "decimals": "0", "value": str(v)})
    Y += 120
LV = G.add("core.input.textbox", 0, Y, "Podesthöhen einzeln [mm] (leer = gleichmäßig), z. B. 2000;4250;6500;9000",
           {"text": "", "multiline": "0", "w": "420", "h": "28"})
SPL = G.add("std.text.split", 250, Y + 60, "Podesthöhen", data={"Separators": ";", "Remove Empty": True})
TON = G.add("std.text.tonumber", 450, Y + 60)
G.w(LV, 0, SPL, "Text", "std.text.split")
G.w(SPL, 0, TON, "Text", "std.text.tonumber")

BRACE_LEG = int(PROFILES["brace"][1:].split("*")[0])
col, beam, strg = SECTION[PROFILES["column"]], SECTION[PROFILES["beam"]], SECTION[PROFILES["stringer"]]
FR = G.add("std.struct.stairtowerframe", 700, 300, "Treppenturm mit Anschlüssen", data={
    "Step Rule": 630.0, "Column Clearance": 235.0, "Column Depth": float(col["h"]), "Column Web": float(col["tw"]),
    "Beam Depth": float(beam["h"]), "Beam Width": float(beam["b"]), "Beam Flange": float(beam["tf"]),
    "Stringer Depth": float(strg["h"]), "Stringer Width": float(strg["b"]), "Floor Thickness": 30.0, "Plate Thickness": 15.0,
    "Fin Plate Thickness": 10.0, "Base Plate": 300.0, "Base Plate Thickness": 20.0, "Handrail Height": 1100.0,
    "Stair Handrail Height": 1000.0, "Toe Board": 100.0, "Brace Every": 1, "Brace Leg": float(BRACE_LEG), "Gusset Thickness": 10.0})
for k, s in S.items():
    G.w(s, 0, FR, k, "std.struct.stairtowerframe")
G.w(TON, 0, FR, "Landing Levels", "std.struct.stairtowerframe")
REP = G.add("core.input.textbox", 700, 1500, "Kontrolle EN ISO 14122-3", {"text": "", "multiline": "1", "w": "560", "h": "190"})
G.w(FR, "Report", REP, 0)

TX = 1250
ty = [0]


def text(label, v):
    i = G.add("core.input.textbox", TX, ty[0], label, {"text": v, "multiline": "0"})
    ty[0] += 90
    return i


MAT1, MAT2, FIN = text("Material tragend", MAT_MAIN), text("Material Geländer / Roste", MAT_SEC), text("Oberfläche", FINISH)
RUN_T = G.add("core.input.toggle", TX, ty[0], "In FreeCAD erzeugen", {"value": "1" if RUN else "0"})
ty[0] += 90
# separate switch: plates, gussets and bolt assemblies (AET4FreeCAD) take most of the FreeCAD time
RUN_C = G.add("core.input.toggle", TX, ty[0], "Verbindungen erzeugen (Bleche)", {"value": "1" if RUN else "0"})
ty[0] += 90
# bolts last: switch on when members and plates are correct (the bolt groups take most of the FreeCAD time)
RUN_B = G.add("core.input.toggle", TX, ty[0], "Schrauben erzeugen", {"value": "1" if RUN else "0"})
ty[0] += 90
BOLT = text("Schraubengröße (Festigkeitsklasse 8.8)", "M16")
P = {k: text("Profil " + k, v) for k, v in [("Stützen", PROFILES["column"]), ("Podestträger", PROFILES["beam"]), ("Treppenwangen", PROFILES["stringer"]),
                                            ("Verbände", PROFILES["brace"]), ("Handlauf", PROFILES["handrail"]), ("Knieleiste", PROFILES["knee"]),
                                            ("Pfosten", PROFILES["post"]), ("Stirnplatten", PROFILES["endplate"]), ("Fahnenbleche", PROFILES["finplate"]),
                                            ("Fußplatten", PROFILES["baseplate"]), ("Stufen", PROFILES["tread"]), ("Gitterroste", PROFILES["grating"]),
                                            ("Fußleisten", PROFILES["toe"]), ("Knotenbleche", PROFILES["gusset"]),
                                            ("Pfostenplatten", PROFILES["postplate"])]}
EXC_N, EXC_V = text("Eigenschaft Ausführungsklasse", "ExecutionClass"), text("Wert Ausführungsklasse", "EN 1090-2 EXC2")

BX, by = 1750, [0]
parts = []


def inst(comp, label, wires, h=700):
    names = [n["label"] for n in sorted([n for n in comp["graph"]["nodes"] if n["type"] == "core.component.input"], key=lambda n: (n["y"], n["x"]))]
    i = G.add(comp["id"], BX, by[0], label, state={"revision": "1"}, extra={"inputs": [{"name": nm} for nm in names]})
    for src, so, port in wires:
        G.wires.append({"from": src, "output": O[so] if isinstance(so, str) else so, "to": i, "input": names.index(port)})
    by[0] += h
    parts.append(i)
    return i


def consts(**kv):
    return [(text(k, v), 0, port) for port, (k, v) in kv.items()]


inst(COMP_COLUMN, "Stützen mit Fußplatten", [(FR, "Column Base", "Base"), (FR, "Column Height", "Height"), (FR, "Base Plate Outline", "Base Plate Outline"),
                                             (P["Stützen"], 0, "Profile"), (P["Fußplatten"], 0, "Plate Profile"), (MAT1, 0, "Material"), (FIN, 0, "Finish"), (RUN_T, 0, "Run"),
                                             (RUN_C, 0, "Run Connections")])


def member(label, prefix, prof, pplate, sx, sy, name, cls):
    sxn, syn = text("Lochbild X " + label, sx), text("Lochbild Y " + label, sy)
    nm, cl = text("Name " + label, name), text("Klasse " + label, cls)
    inst(COMP_MEMBER, label, [(FR, prefix, "Line"), (FR, prefix + " Rotation", "Rotation"),
                              (FR, PL[prefix] + " Outline", "Plate Outline"), (FR, PL[prefix] + " Bolt Point", "Bolt Point"),
                              (FR, PL[prefix] + " Bolt Normal", "Bolt Normal"), (FR, PL[prefix] + " Bolt X", "Bolt X"),
                              (P[prof], 0, "Profile"), (P[pplate], 0, "Plate Profile"), (sxn, 0, "Spacing X"), (syn, 0, "Spacing Y"),
                              (BOLT, 0, "Bolt Size"), (MAT1, 0, "Material"), (FIN, 0, "Finish"), (nm, 0, "Name"), (cl, 0, "Class"), (RUN_T, 0, "Run"), (RUN_C, 0, "Run Connections"), (RUN_B, 0, "Run Bolts")])


PL = {"Main Beam": "End Plate", "Edge Beam": "Fin Plate", "Stringer": "Stringer Plate"}
gauge = max(beam["b"] + 50, 110)
member("Podestträger mit Stirnplatten", "Main Beam", "Podestträger", "Stirnplatten", "%g" % gauge, "%g" % max(70, beam["h"] - 100), "PODESTTRAEGER", "3")
member("Randträger mit Fahnenblechen", "Edge Beam", "Podestträger", "Fahnenbleche", "70", "", "RANDTRAEGER", "3")
inst(COMP_STRINGER, "Treppenwangen mit Stirnplatten", [(FR, "Stringer Polyline", "Points"), (FR, "Stringer Polyline Rotation", "Rotation"),
                    (FR, "Stringer Plate Outline", "Plate Outline"), (FR, "Stringer Plate Bolt Point", "Bolt Point"),
                    (FR, "Stringer Plate Bolt Normal", "Bolt Normal"), (FR, "Stringer Plate Bolt X", "Bolt X"),
                    (P["Treppenwangen"], 0, "Profile"), (P["Stirnplatten"], 0, "Plate Profile"), (text("Lochbild X Wangen", "140"), 0, "Spacing X"),
                    (text("Lochbild Y Wangen", ""), 0, "Spacing Y"), (BOLT, 0, "Bolt Size"), (MAT1, 0, "Material"), (FIN, 0, "Finish"),
                    (text("Name Wangen", "TREPPENWANGE"), 0, "Name"), (text("Klasse Wangen", "6"), 0, "Class"), (RUN_T, 0, "Run"), (RUN_C, 0, "Run Connections"), (RUN_B, 0, "Run Bolts")])


def plate(label, outline, prof, mat, cls, name, depth, run=None):
    t = "freecad.bim.plate"
    i = G.add(t, BX, by[0], label, state={"deleteOnRemove": "1"}, data={"Class": cls, "Name": name, "Position Depth": depth, "Part Prefix": "P"})
    G.w(FR, outline, i, "Outline", t)
    G.w(P[prof], 0, i, "Profile", t)
    G.w(mat, 0, i, "Material", t)
    G.w(FIN, 0, i, "Finish", t)
    G.w(run or RUN_T, 0, i, "Run", t)
    by[0] += 450
    parts.append(i)


plate("Fußplatten Treppenwangen", "Stringer Foot Outline", "Fußplatten", MAT1, "99", "FUSSPLATTE", "BEHIND", RUN_C)
plate("Stufen (Gitterrost)", "Tread Outline", "Stufen", MAT2, "10", "STUFE", "BEHIND")
plate("Podestbelag (Gitterrost)", "Landing Outline", "Gitterroste", MAT2, "11", "GITTERROST", "BEHIND")
inst(COMP_BRACE, "Verbände mit Knotenblechen", [(FR, "Brace", "Line"), (FR, "Brace Rotation", "Rotation"),
                (FR, "Brace Plane Offset", "Plane Offset"), (FR, "Brace Gusset Outline", "Plate Outline"), (FR, "Brace Gusset Bolt Point", "Bolt Point"),
                (FR, "Brace Gusset Bolt Normal", "Bolt Normal"), (FR, "Brace Gusset Bolt X", "Bolt X"), (P["Verbände"], 0, "Profile"),
                (P["Knotenbleche"], 0, "Plate Profile"), (text("Lochbild X Verbände", "60"), 0, "Spacing X"), (text("Lochbild Y Verbände", ""), 0, "Spacing Y"),
                (BOLT, 0, "Bolt Size"), (MAT2, 0, "Material"), (FIN, 0, "Finish"), (text("Name Verbände", "VERBAND"), 0, "Name"),
                (text("Klasse Verbände", "8"), 0, "Class"), (RUN_T, 0, "Run"), (RUN_C, 0, "Run Connections"), (RUN_B, 0, "Run Bolts")])
# horizontal bracing: connected leg on top (under the gusset), outstanding leg down -> rotation FRONT (BACK before 2026-12-08: leg at the bottom in FreeCAD), depth offset -leg/2
inst(COMP_BRACE, "Horizontalverbände mit Knotenblechen", [(FR, "Plan Brace", "Line"),
                (text("Rotation Horizontalverbände", "FRONT"), 0, "Rotation"), (text("Tiefenversatz Horizontalverbände", "%g" % (-BRACE_LEG / 2)), 0, "Depth Offset"),
                (FR, "Plan Gusset Outline", "Plate Outline"), (FR, "Plan Gusset Bolt Point", "Bolt Point"),
                (FR, "Plan Gusset Bolt Normal", "Bolt Normal"), (FR, "Plan Gusset Bolt X", "Bolt X"), (P["Verbände"], 0, "Profile"),
                (P["Knotenbleche"], 0, "Plate Profile"), (text("Lochbild X Horizontalverbände", "60"), 0, "Spacing X"),
                (text("Lochbild Y Horizontalverbände", ""), 0, "Spacing Y"), (BOLT, 0, "Bolt Size"), (MAT2, 0, "Material"), (FIN, 0, "Finish"),
                (text("Name Horizontalverbände", "VERBAND"), 0, "Name"), (text("Klasse Horizontalverbände", "8"), 0, "Class"),
                (RUN_T, 0, "Run"), (RUN_C, 0, "Run Connections"), (RUN_B, 0, "Run Bolts")])
inst(COMP_RAIL, "Geländer mit verschraubten Pfosten", [(FR, "Handrail", "Handrail"), (FR, "Knee Rail", "Knee Rail"), (FR, "Post Base", "Post Base"),
                            (FR, "Post Height", "Post Height"), (FR, "Toe Board Outline", "Toe Board Outline"),
                            (FR, "Post Plate Outline", "Post Plate Outline"), (FR, "Post Plate Bolt Point", "Bolt Point"),
                            (FR, "Post Plate Bolt Normal", "Bolt Normal"), (FR, "Post Plate Bolt X", "Bolt X"),
                            (P["Handlauf"], 0, "Handrail Profile"), (P["Knieleiste"], 0, "Knee Rail Profile"),
                            (P["Pfosten"], 0, "Post Profile"), (P["Fußleisten"], 0, "Toe Board Profile"), (P["Pfostenplatten"], 0, "Plate Profile"),
                            (text("Lochbild X Pfosten", "100"), 0, "Spacing X"), (text("Schraube Pfosten", "M12"), 0, "Bolt Size"),
                            (text("Biegeradius Handlauf [mm]", "80"), 0, "Bend Radius"), (MAT2, 0, "Material"), (FIN, 0, "Finish"), (RUN_T, 0, "Run"),
                            (RUN_C, 0, "Run Connections"), (RUN_B, 0, "Run Bolts")])

COMB = G.add("std.tree.combine", BX + 500, 2000, "Alle Teile", extra={"inputCount": len(parts), "inputs": [{"name": "D%d" % (k + 1)} for k in range(len(parts))]})
for k, p in enumerate(parts):
    G.w(p, 0, COMB, k)
t = "freecad.model.setprop"
SP = G.add(t, BX + 800, 2000, "Ausführungsklasse setzen")
G.w(COMB, 0, SP, "Object", t); G.w(EXC_N, 0, SP, "Name", t); G.w(EXC_V, 0, SP, "Value", t); G.w(RUN_T, 0, SP, "Run", t)

desc = ("Vorlage: freistehender Industrie-Treppenturm (zweiläufig gegenläufig) mit Anschlüssen für FreeCAD. "
        "Podesthöhen gleichmäßig (Höhe/Läufe) oder einzeln als Liste. Geometrie und Kontrollen nach EN ISO 14122-3 "
        "(Steigungswinkel 30–38°, 600 ≤ 2s+a ≤ 660, Lauf ≤ 3 m, lichte Breite ≥ 800, Geländer 1100 mit Knieleiste und Fußleiste, "
        "Handlauf 1000 über Stufenvorderkante, Pfosten ≤ 1500). Anschlüsse: Podestträger mit Stirnplatten an den Stützenflanschen, "
        "Randträger mit Fahnenblechen an den Stützenstegen, Treppenwangen mit Stirnplatten an den Podestträgerstegen, Fußplatten. "
        "Schrauben M16 8.8 als Garnituren von AET4FreeCAD (benötigt die FreeCAD-Addons AET4FreeCAD und Fasteners), Lochspiel 2 mm "
        "(EN 1090-2), Bohrungen werden in alle geklemmten Teile geschnitten. Ausführungsklasse EN 1090-2 EXC2 als Eigenschaft. "
        "Profile nach statischer Vorbemessung (docs/stair-tower-statics.md) – ersetzt keine prüffähige Statik. "
        "Geländerpfosten auf verschraubten Fußplatten (M12) auf Wangen und Podestträgern, Handläufe mit Rohrbögen in die Endpfosten. "
        "Nicht modelliert: Schweißnähte, Anker.")
g = G.json(desc)
g["components"] = [COMP_MEMBER, COMP_STRINGER, COMP_BRACE, COMP_COLUMN, COMP_RAIL]
json.dump(g, open(sys.argv[1], "w", encoding="utf-8"), indent=1, ensure_ascii=False)
print(len(G.nodes), "nodes", len(G.wires), "wires")
