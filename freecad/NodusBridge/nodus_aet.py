# Copyright (c) 2026 Lukas Wieser
# SPDX-License-Identifier: MPL-2.0
#
# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Commands that use the AET4FreeCAD addon (github.com/Lukas-Wieser/AET4FreeCAD, MIT).

AET4FreeCAD places bolt assemblies (bolt, washers, nuts; length from the clamped parts) with the Fasteners
workbench. Nodus only calls its public functions (FstGarnitur.create / rebuild / remove); nothing of AET is copied.

Holes: AET cuts holes into PartDesign bodies itself. Nodus parts are BIM (Arch) structures, so the bridge adds one
hidden hole solid per bolt group to the "Subtractions" of every clamped structure. Shared parts (App::Link) cannot
get their own holes: they are reported, the user switches off sharing for that node.
"""

import math

import FreeCAD as App

HOLES = "NodusHoles"          # property on the AET data object: name of the hole solid made by Nodus
DEFAULT_SCREW = "ISO4014"     # hexagon head bolt, partly threaded (non-preloaded structural bolting, EN 15048 / ISO 4014)
DEFAULT_NUT = "ISO4032"
DEFAULT_WASHER = "ISO7089"


def _aet():
    """FstGarnitur module of AET4FreeCAD, or an error that says what is missing."""
    try:
        import FstHook
        FstHook.install()
    except Exception:
        pass
    try:
        import FstGarnitur
    except Exception as e:
        raise RuntimeError("AET4FreeCAD is not installed (Addon Manager: github.com/Lukas-Wieser/AET4FreeCAD): %s" % e)
    try:
        FstGarnitur.fasteners()
    except Exception as e:
        raise RuntimeError("AET4FreeCAD needs the Fasteners workbench (Addon Manager: 'fasteners'): %s" % e)
    return FstGarnitur


def available(a=None):
    try:
        G = _aet()
    except Exception as e:
        return {"ok": False, "error": str(e)}
    return {"ok": True, "screws": G.screwTypes(), "nuts": G.nutTypes(), "washers": G.washerTypes()}


def is_bolt_group(o):
    try:
        return o is not None and o.TypeId == "App::Part" and any(
            type(getattr(x, "Proxy", None)).__name__ == "GarniturData" for x in o.Group)
    except Exception:
        return False


def remove(d, part):
    """Bolt group with its holes (AET) and the hole solid of Nodus."""
    G = _aet()
    data = G.dataOf(part)
    holes = d.getObject(getattr(data, HOLES, "") or "") if data is not None and HOLES in data.PropertiesList else None
    G.remove(part)
    if holes is not None:
        _drop_holes(d, holes)


def _drop_holes(d, holes):
    for o in list(holes.InList):
        if hasattr(o, "Subtractions") and holes in o.Subtractions:
            o.Subtractions = [s for s in o.Subtractions if s != holes]
    d.removeObject(holes.Name)


def _vec(p):
    return App.Vector(float(p[0]), float(p[1]), float(p[2]))


def _find_face(o, point, normal, tol=0.6):
    """Planar face of o through point whose outward normal is parallel to normal: ('FaceN', face)."""
    import Part
    shape = o.Shape
    best = None
    v = Part.Vertex(point)
    for i, f in enumerate(shape.Faces, 1):
        if f.Surface.TypeId != "Part::GeomPlane":
            continue
        try:
            u, w = f.Surface.parameter(point)
            n = f.normalAt(u, w)
        except Exception:
            continue
        if abs(n.dot(normal)) < 0.999:
            continue
        dist = f.distToShape(v)[0]
        if dist < tol and (best is None or dist < best[0]):
            best = (dist, i, f)
    if best is None:
        raise ValueError("No planar face of '%s' at (%.1f, %.1f, %.1f) with normal (%.2f, %.2f, %.2f)"
                         % (o.Label, point.x, point.y, point.z, normal.x, normal.y, normal.z))
    return "Face%d" % best[1], best[2]


def _clearance_mm(text):
    try:
        return max(0.0, float(str(text).replace(",", ".")))
    except (TypeError, ValueError):
        return None


def bolts(a, doc_fn, find_fn, put_fn=None):
    """Bolt group at a planar face (bolt heads on that face, pointing along 'normal').

    args: target (object of the head face), point (pattern centre on that face), normal (out of the face, head side),
    xdir (direction of the pattern X axis), pattern_x / pattern_y (spacings '70', '2*70', ''), screw, diameter,
    clearance ('fein' | 'mittel' | 'grob' or the clearance in mm), holes (bool), head_side / nut_side (lists),
    reverse (bool), distance (checking distance), name (bolt group to update).
    """
    G = _aet()
    d = doc_fn(a)
    target = find_fn(d, a["target"])
    if target is None:
        raise ValueError("Bolts: object '%s' not found" % a["target"])
    d.recompute()                                           # current geometry of the parts (holes of other groups)
    point, normal = _vec(a["point"]), _vec(a["normal"]).normalize()
    face_sub, _ = _find_face(target, point, normal)

    part = find_fn(d, a.get("name"))
    if part is not None and not is_bolt_group(part):
        part = None
    if part is None:
        part = G.create(d, target.Name, face_sub)
        data = G.dataOf(part)
        data.addProperty("App::PropertyString", HOLES, "Nodus", "Hole solid made by Nodus")
        data.setEditorMode(HOLES, 2)
    data = G.dataOf(part)
    if data.FaceRoot != target.Name:
        data.FaceRoot = target.Name
    if data.FaceSub != face_sub:
        data.FaceSub = face_sub
    data.PointSub = ""
    data.DirectionSub = ""
    G.refreshFrame(data)

    screw = a.get("screw") or DEFAULT_SCREW
    G.setScrewType(data, screw, a.get("diameter") or "M16")
    clear = a.get("clearance", "2")
    mm = _clearance_mm(clear)
    if mm is None:
        data.HoleClearance = clear if clear in G.CLEARANCES else "mittel"
    data.MakeHoles = bool(a.get("holes", True))
    data.HeadSide = list(a.get("head_side") or [DEFAULT_WASHER])
    data.NutSide = list(a.get("nut_side") or [DEFAULT_WASHER, DEFAULT_NUT])
    data.Reverse = bool(a.get("reverse", False))
    data.CheckingDistance = float(a.get("distance", 100.0))
    data.PatternX = str(a.get("pattern_x") or "")
    data.PatternY = str(a.get("pattern_y") or "")
    data.PatternCentered = True

    # pattern centre at 'point', pattern X along 'xdir'
    data.Angle = 0
    data.OffsetX, data.OffsetY = 0, 0
    base = G.baseFrame(data)
    lx, ly = G.offsetsFromPoint(data, point)
    data.OffsetX, data.OffsetY = lx, ly
    xd = _vec(a.get("xdir") or (1, 0, 0))
    n = base.Rotation.multVec(App.Vector(0, 0, 1))
    xd = xd - n * xd.dot(n)
    if xd.Length > 1e-9:
        bx = base.Rotation.multVec(App.Vector(1, 0, 0))
        data.Angle = math.degrees(math.atan2(n.dot(bx.cross(xd)), bx.dot(xd)))

    G.rebuild(part, refresh=False)
    if mm is not None:
        # clearance in mm for every clamped part (EN 1090-2 table 11: normal round holes d + 2 mm up to M24)
        data.HoleOverrides = ["%s=%g" % (t, mm) for t in data.ClampedTargets]
        G.rebuild(part, refresh=False, measure=False)

    warnings = _bim_holes(d, part, data, G, mm, put_fn and (lambda o: put_fn(o, a.get("owner"), a.get("group"))))
    status = getattr(data, "Status", "")
    res = {"doc": d.Name, "name": part.Name, "label": part.Label, "type": part.TypeId,
           "screw_length": getattr(data, "ScrewLength", ""), "clamp": data.ClampLength.Value,
           "clamped": list(data.ClampedTargets), "status": status, "warnings": warnings,
           "count": len(G.boltPositions(data)), "hole": data.HoleDiameter.Value}
    return res


def _bim_holes(d, part, data, G, mm, put=None):
    """Hole solid (global coordinates) in the Subtractions of every clamped BIM structure."""
    import Part
    warnings = []
    holes = d.getObject(getattr(data, HOLES, "") or "")
    targets = []
    for name in data.ClampedTargets:
        o = d.getObject(name)
        if o is None:
            continue
        if "NodusShareKey" in o.PropertiesList:
            users = [x.Label for x in o.InList if x.TypeId == "App::Link"]
            warnings.append("%s is a shared part (%s): no holes. Switch off 'Share identical parts' for its node."
                            % (o.Label, ", ".join(users[:3]) or o.Label))
            continue
        if hasattr(o, "Subtractions") and o.TypeId == "Part::FeaturePython":
            targets.append(o)
    if not data.MakeHoles or not targets:
        if holes is not None:
            _drop_holes(d, holes)
            setattr(data, HOLES, "")
        return warnings
    frame = part.getGlobalPlacement() if hasattr(part, "getGlobalPlacement") else part.Placement
    clamp = max([data.ClampLength.Value] + list(getattr(data, "BoltClamps", []) or []))
    r = (data.HoleDiameter.Value if mm is None else G.nominal(data.Diameter) + mm) / 2.0
    cyl = [Part.makeCylinder(r, clamp + 2.0, App.Vector(x, y, -clamp - 1.0)) for x, y in G.boltPositions(data)]
    shape = Part.makeCompound(cyl)
    shape.Placement = frame
    if holes is None:
        holes = d.addObject("Part::Feature", "BoltHoles")
        holes.Label = "Holes " + part.Label
        setattr(data, HOLES, holes.Name)
        if App.GuiUp:
            try:
                holes.ViewObject.Visibility = False
            except Exception:
                pass
        if put is not None:
            put(holes)
    holes.Shape = shape
    for o in list(holes.InList):
        if hasattr(o, "Subtractions") and holes in o.Subtractions and o not in targets:
            o.Subtractions = [s for s in o.Subtractions if s != holes]
    for o in targets:
        if holes not in o.Subtractions:
            o.Subtractions = list(o.Subtractions) + [holes]
    return warnings
