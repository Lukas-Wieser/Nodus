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
import time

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
    _pending.get(d.Name, {}).pop(holes.Name, None)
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


def _create_takes_build(G):
    """AET with create(..., build=False) (patch aet-garnituren-schneller): skips the build with the default settings (measure + parts)."""
    try:
        import inspect
        return "build" in inspect.signature(G.create).parameters
    except Exception:
        return False


def bolts(a, doc_fn, find_fn, put_fn=None, recompute_fn=None):
    """Bolt group at a planar face (bolt heads on that face, pointing along 'normal').

    args: target (object of the head face), point (pattern centre on that face), normal (out of the face, head side),
    xdir (direction of the pattern X axis), pattern_x / pattern_y (spacings '70', '2*70', ''), screw, diameter,
    clearance ('fein' | 'mittel' | 'grob' or the clearance in mm), holes (bool), head_side / nut_side (lists),
    reverse (bool), distance (checking distance), name (bolt group to update).
    """
    import time
    t0 = time.time()
    G = _aet()
    d = doc_fn(a)
    target = find_fn(d, a["target"])
    if target is None:
        raise ValueError("Bolts: object '%s' not found" % a["target"])
    # AET measures the clamped parts: all parts need their current shape. Nodus recomputes the document only at the end
    # of a solution, so parts made earlier in this solution are still touched -> one recompute here (the first group of a
    # node; afterwards only AET's own objects are touched). The holes of the BIM parts are applied once per node (flush()).
    if _begin_batch(d, G):
        _recompute_inputs(d, G)     # batch: AET's own objects wait for flush(), only the parts to clamp are recomputed
    elif recompute_fn is not None:
        recompute_fn(d)
    if "Touched" in target.State or "Invalid" in target.State or target.Shape.isNull():
        d.recompute([target])
    point, normal = _vec(a["point"]), _vec(a["normal"]).normalize()
    face_sub, _ = _find_face(target, point, normal)

    part = find_fn(d, a.get("name"))
    if part is not None and not is_bolt_group(part):
        part = None
    if part is None:
        if _create_takes_build(G):
            part = G.create(d, target.Name, face_sub, build=False)    # built once below, with the real settings
        else:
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

    if mm is not None and list(data.ClampedTargets):
        # update: the clamped parts are known, so the overrides go in before the (only) rebuild
        data.HoleOverrides = ["%s=%g" % (t, mm) for t in data.ClampedTargets]
    G.rebuild(part, refresh=False)
    if mm is not None:
        # clearance in mm for every clamped part (EN 1090-2 table 11: normal round holes d + 2 mm up to M24). A new group
        # only learns its clamped parts in the rebuild: store the overrides without a second rebuild (each rebuild
        # recomputes the whole document). The BIM holes below use mm directly; AET applies the overrides to its own
        # hole tools at the next update.
        ov = ["%s=%g" % (t, mm) for t in data.ClampedTargets]
        if list(data.HoleOverrides) != ov:
            data.HoleOverrides = ov

    warnings = _bim_holes(d, part, data, G, mm, put_fn and (lambda o: put_fn(o, a.get("owner"), a.get("group"))))
    status = getattr(data, "Status", "")
    res = {"doc": d.Name, "name": part.Name, "label": part.Label, "type": part.TypeId,
           "screw_length": getattr(data, "ScrewLength", ""), "clamp": data.ClampLength.Value,
           "clamped": list(data.ClampedTargets), "status": status, "warnings": warnings,
           "count": len(G.boltPositions(data)), "hole": data.HoleDiameter.Value, "ms": round((time.time() - t0) * 1000)}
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
    key = "%s|%.3f|%.3f|%s" % (sorted(G.boltPositions(data)), r, clamp, frame)
    if "NodusKey" not in holes.PropertiesList:
        holes.addProperty("App::PropertyString", "NodusKey", "Nodus", "Hole geometry key")
        holes.setEditorMode("NodusKey", 2)
    if holes.NodusKey != key:                       # unchanged holes do not touch the drilled parts
        holes.Shape = shape
        holes.NodusKey = key
    # the Subtractions of the drilled parts are set in flush(): every change touches the part (a column with many
    # bolt groups would otherwise run its boolean once per group, and AET recomputes the document per group)
    _pending.setdefault(d.Name, {})[holes.Name] = [o.Name for o in targets]
    return warnings


_pending = {}


def flush(d):
    """Apply the hole solids of all bolt groups changed since the last call to the Subtractions of the drilled parts
    and end the AET batch of this solution (called by the bridge before its document recompute)."""
    todo = _pending.pop(d.Name, None)
    n = 0
    if todo:
        n = _apply_holes(d, todo)
    _end_batch(d)
    return n


# --- AET batch: one recompute per solution instead of up to three per bolt group --------------------------------------
# AET 0.4.0+ (FstGarnitur.beginBatch / endBatch): create() and rebuild() then leave the document recompute to
# endBatch(), which recomputes once and syncs the copies and helper joints of all changed bolt groups. The batch opens
# with the first bolt group of a solution and ends in flush() (bridge "doc.recompute" at the end of the solution). A
# cancelled solution sends no recompute: in the GUI a timer ends a batch after BATCH_IDLE seconds without bolt groups,
# so the open model never stays without recompute.

BATCH_IDLE = 3.0
_batch = {}                   # document name -> time of the last bolt group


def _begin_batch(d, G):
    if not hasattr(G, "beginBatch"):
        return False          # AET before 0.4.0: every bolt group recomputes the document itself
    if d.Name not in _batch:
        G.beginBatch(d)
        if App.GuiUp:
            _watch_later()
    _batch[d.Name] = time.time()
    return True


def _end_batch(d):
    if _batch.pop(d.Name, None) is None:
        return
    try:
        _aet().endBatch(d)
    except Exception as e:
        App.Console.PrintWarning("Nodus bridge: AET batch: %s\n" % e)


def _watch_later():
    from PySide import QtCore
    QtCore.QTimer.singleShot(int(BATCH_IDLE * 1000), _watch)


def _bridge_idle():
    """Seconds without a bridge command (0 while one runs). A solution sends parts long after its last bolt group, and
    this timer also fires inside long commands (FreeCAD's progress bar processes events): ending the batch there
    recomputed the whole document in the middle of the solution."""
    try:
        import nodus_bridge
        return nodus_bridge.idle_for()
    except Exception:
        return BATCH_IDLE


def _watch():
    now = time.time()
    idle = _bridge_idle()
    for name, last in list(_batch.items()):
        if now - last < BATCH_IDLE or idle < BATCH_IDLE:
            continue
        if name in App.listDocuments():
            d = App.getDocument(name)
            flush(d)          # also applies pending holes: as if the solution had ended
            try:
                d.recompute()
            except Exception:
                pass
        else:
            _batch.pop(name, None)
    if _batch:
        _watch_later()


def _aet_object(o, G):
    """Object made or driven by AET (bolt groups, fasteners, holes, joints): it waits for the end of the batch."""
    try:
        if G.isFastener(o) or G.isGarniturPart(o) or is_bolt_group(o):
            return True
        if type(getattr(o, "Proxy", None)).__module__ in ("FstGarnitur", "FstHole", "DofCore", "DofPattern", "JointObject"):
            return True
        for x in o.InList:
            if x.TypeId == "Assembly::JointGroup" or is_bolt_group(x):
                return True
    except Exception:
        pass
    return False


def _recompute_inputs(d, G):
    """Recompute the touched parts Nodus made in this solution (AET measures their shape), not AET's own objects."""
    todo = [o for o in d.Objects if "Touched" in o.State and not _aet_object(o, G)]
    if todo:
        d.recompute(todo)


def _apply_holes(d, todo):
    n = 0
    for hname, tnames in todo.items():
        holes = d.getObject(hname)
        if holes is None:
            continue
        targets = [o for o in (d.getObject(t) for t in tnames) if o is not None]
        for o in list(holes.InList):
            if hasattr(o, "Subtractions") and holes in o.Subtractions and o not in targets:
                o.Subtractions = [x for x in o.Subtractions if x != holes]
                n += 1
        for o in targets:
            if holes not in o.Subtractions:
                o.Subtractions = list(o.Subtractions) + [holes]
                n += 1
    return n
