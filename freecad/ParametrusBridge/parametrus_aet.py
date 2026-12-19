# Copyright (c) 2026 Lukas Wieser
# SPDX-License-Identifier: MPL-2.0
#
# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.

"""Commands that use the AET4FreeCAD addon (github.com/Lukas-Wieser/AET4FreeCAD, MIT).

AET4FreeCAD places bolt assemblies (bolt, washers, nuts; length from the clamped parts) with the Fasteners
workbench. Parametrus only calls its public functions (FstGarnitur.create / rebuild / remove); nothing of AET is copied.

Holes: AET cuts holes into PartDesign bodies itself. Parametrus parts are BIM (Arch) structures, so the bridge keeps one
hidden hole solid per bolt group ("BoltHoles", with the parts it drills) and one hidden collected hole solid per drilled
structure ("PartHoles": all bolt groups of that part in one compound) as its only Parametrus entry in "Subtractions": Arch
cuts every subtraction on its own, so a column with many bolt groups runs one boolean instead of one per group. Shared parts (App::Link) cannot
get their own holes: they are reported, the user switches off sharing for that node.
"""

import math
import time

import FreeCAD as App

HOLES = "ParametrusHoles"          # property on the AET data object: name of the hole solid made by Parametrus
TARGETS = "ParametrusTargets"      # property on a bolt group's hole solid: the structures it drills
PART_HOLES = "ParametrusHoleTarget"  # property on a collected hole solid: the structure it is subtracted from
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
    """Bolt group with its holes (AET) and the hole solid of Parametrus."""
    G = _aet()
    data = G.dataOf(part)
    holes = d.getObject(getattr(data, HOLES, "") or "") if data is not None and HOLES in data.PropertiesList else None
    G.remove(part)
    if holes is not None:
        _drop_holes(d, holes)


def _drop_holes(d, holes):
    targets = _hole_targets(holes)
    for o in list(holes.InList):
        if hasattr(o, "Subtractions") and holes in o.Subtractions:     # files before collected holes
            o.Subtractions = [s for s in o.Subtractions if s != holes]
    d.removeObject(holes.Name)
    _apply_targets(d, targets)          # also outside a solution (e.g. a deleted bolt group)


def _hole_targets(holes):
    """Names of the structures a bolt group's hole solid drills."""
    if TARGETS in holes.PropertiesList:
        return list(getattr(holes, TARGETS))
    # files before collected holes: the structures that subtract it
    return [o.Name for o in holes.InList if hasattr(o, "Subtractions") and holes in o.Subtractions]


def _hide(o):
    # hidden also without GUI: AET's clamp measurement ignores hidden parts (a visible new part makes it walk the
    # whole model tree again for the next bolt group)
    try:
        o.Visibility = False
    except Exception:
        pass
    if App.GuiUp:
        try:
            o.ViewObject.Visibility = False
        except Exception:
            pass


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


def bolts(a, doc_fn, find_fn, put_fn=None, recompute_fn=None, unshare_fn=None, shared_fn=None):
    """Bolt group at a planar face (bolt heads on that face, pointing along 'normal').

    args: target (object of the head face), point (pattern centre on that face), normal (out of the face, head side),
    xdir (direction of the pattern X axis), pattern_x / pattern_y (spacings '70', '2*70', ''), screw, diameter,
    clearance ('fein' | 'mittel' | 'grob' or the clearance in mm), holes (bool), head_side / nut_side (lists),
    reverse (bool), distance (checking distance), simplified (AET's simplified display, default true), name (bolt group to update).
    """
    import time
    t0 = time.time()
    G = _aet()
    d = doc_fn(a)
    target = find_fn(d, a["target"])
    if target is None:
        raise ValueError("Bolts: object '%s' not found" % a["target"])
    # AET measures the clamped parts: all parts need their current shape. Parametrus recomputes the document only at the end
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
        data.addProperty("App::PropertyString", HOLES, "Parametrus", "Hole solid made by Parametrus")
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
    simple = bool(a.get("simplified", True))
    if "Simplified" in data.PropertiesList and bool(data.Simplified) != simple:
        data.Simplified = simple      # before the rebuild: AET builds simple solids instead of Fasteners parts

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

    if unshare_fn is not None and data.MakeHoles:
        _unshare_drilled(d, G, data, point, _vec(a["normal"]).normalize(), unshare_fn, shared_fn or (lambda o: True))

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


def _unshare_drilled(d, G, data, point, normal, unshare_fn, shared_fn):
    """Shared members (App::Links on one master, see the bridge's member()) can't get holes of their own: the members the
    bolts go through become parts of their own before AET measures (so AET clamps the new parts and every bolt group
    of this solution sees them)."""
    import Part
    dist = data.CheckingDistance.Value
    frame = G.garniturFrame(data)
    rays = []
    for x, y in G.boltPositions(data):
        p = frame.multVec(App.Vector(x, y, 0))
        rays.append(Part.LineSegment(p + normal * 0.5, p - normal * dist).toShape())
    if not rays:
        return []
    box = Part.makeCompound(rays).BoundBox
    box.enlarge(1.0)
    made = []
    for o in [o for o in d.Objects if o.TypeId == "App::Link"]:
        try:
            if not shared_fn(o):
                continue
            m = o.LinkedObject
            mb = m.Shape.BoundBox
            if not mb.isValid() or not mb.transformed(o.Placement.toMatrix()).intersect(box):
                continue                         # cheap test first (bounding box of the master, placed)
            sh = Part.getShape(o)
            if sh.isNull() or not sh.BoundBox.intersect(box):
                continue
            if not any(sh.distToShape(r)[0] < 1e-3 for r in rays):
                continue
        except Exception:
            continue
        n = unshare_fn(d, o)
        if n is not None:
            made.append(n)
    for o in made:
        o.recompute(True)       # only the new parts (a document recompute shows FreeCAD's own progress bar)
    return made


def _aet_bim():
    """FstHole of an AET that drills BIM structures itself (AET 0.6.2+: one hole feature per structure in its
    Subtractions, kept up to date by AET also without Parametrus), else None."""
    try:
        import FstHole
    except Exception:
        return None
    return FstHole if getattr(FstHole, "BIM_HOLES", False) and hasattr(FstHole, "refreshBim") else None


def _drop_own_holes(d, data):
    """Remove the hole solid Parametrus made for this bolt group (older AET); AET's own holes replace it."""
    holes = d.getObject(getattr(data, HOLES, "") or "") if HOLES in data.PropertiesList else None
    if HOLES in data.PropertiesList and getattr(data, HOLES):
        setattr(data, HOLES, "")
    if holes is not None:
        _drop_holes(d, holes)
        return True
    return False


_migrated = set()             # documents already checked by migrate()


def migrate(d):
    """Drop the hole solids Parametrus made (older AET) for bolt groups that AET drills itself now (HoleBims set), so no
    part is drilled twice. Groups AET has not rebuilt since keep the Parametrus holes until their next rebuild."""
    if _aet_bim() is None:
        return 0
    datas = [o for o in d.Objects if HOLES in o.PropertiesList and getattr(o, HOLES, "")
             and list(getattr(o, "HoleBims", []) or [])]
    return sum(_drop_own_holes(d, o) for o in datas)       # removes objects: not while walking d.Objects


def _migrate_restored(docname):
    if docname in App.listDocuments():
        d = App.getDocument(docname)
        _migrated.add(docname)
        if migrate(d):
            d.recompute()


def _bim_holes(d, part, data, G, mm, put=None):
    """Hole solid (global coordinates) in the Subtractions of every clamped BIM structure."""
    import Part
    warnings = []
    H = _aet_bim()
    if H is not None:
        # AET drills the BIM structures itself (its rebuild above made the holes): drop holes of older bridges and
        # apply the clearance overrides set after the rebuild
        if d.Name not in _migrated:
            _migrated.add(d.Name)
            migrate(d)
        _drop_own_holes(d, data)
        H.refreshBim(part)
        for name in data.ClampedTargets:
            o = d.getObject(name)
            if o is not None and "NodusShareKey" in o.PropertiesList:
                users = [x.Label for x in o.InList if x.TypeId == "App::Link"]
                warnings.append("%s is a shared part (%s): no holes. Switch off 'Share identical parts' for its "
                                "node." % (o.Label, ", ".join(users[:3]) or o.Label))
        return warnings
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
    shape, key = _hole_shape(G, part, data, targets[0].Name, mm)
    if holes is None:
        holes = d.addObject("Part::Feature", "BoltHoles")
        holes.Label = "Holes " + part.Label
        setattr(data, HOLES, holes.Name)
        _hide(holes)
        if put is not None:
            put(holes)
    if "NodusKey" not in holes.PropertiesList:
        holes.addProperty("App::PropertyString", "NodusKey", "Parametrus", "Hole geometry key")
        holes.setEditorMode("NodusKey", 2)
    if holes.NodusKey != key:                       # unchanged holes do not touch the drilled parts
        holes.Shape = shape
        holes.NodusKey = key
    # the collected holes and Subtractions of the drilled parts are set in flush(): every change touches the part
    names = [o.Name for o in targets]
    old = _hole_targets(holes)
    if TARGETS not in holes.PropertiesList:
        holes.addProperty("App::PropertyStringList", TARGETS, "Parametrus", "Structures drilled by these holes")
        holes.setEditorMode(TARGETS, 2)
    if list(getattr(holes, TARGETS)) != names:
        setattr(holes, TARGETS, names)
    _pending.setdefault(d.Name, set()).update(old + names)
    return warnings


def _hole_shape(G, part, data, target, mm=None):
    """Global hole cylinders of a bolt group and a key of their geometry: the same cylinders AET cuts into PartDesign
    bodies (G.holeTool: every copy of the bolt group, depth per bolt, hole clearance of the drilled part). AET's own
    'Bohrungskörper' for other parts lies inside the bolt group's App::Part (local coordinates); BIM Subtractions use an
    object's shape without the placement of its container, so Parametrus keeps this global copy."""
    import Part
    if hasattr(G, "holeTool"):
        shape = G.holeTool(part, None, target) or Part.Shape()
        return shape, G.holeKey(part, None, target)
    frame = part.getGlobalPlacement() if hasattr(part, "getGlobalPlacement") else part.Placement
    clamp = max([data.ClampLength.Value] + list(getattr(data, "BoltClamps", []) or []))
    r = (data.HoleDiameter.Value if mm is None else G.nominal(data.Diameter) + mm) / 2.0
    shape = Part.makeCompound([Part.makeCylinder(r, clamp + 2.0, App.Vector(x, y, -clamp - 1.0)) for x, y in G.boltPositions(data)])
    shape.Placement = frame
    return shape, "%s|%.3f|%.3f|%s" % (sorted(G.boltPositions(data)), r, clamp, frame)


# --- bolt groups changed by hand (AET panel / properties): the Parametrus holes follow -----------------------------------
# AET updates its own hole tool (Bohrungskörper) whenever the holes of a bolt group change. Outside a Parametrus solution
# that means the user changed the bolt group: the Parametrus hole solid and the Subtractions of the drilled BIM parts are
# brought up to date afterwards (timer, not inside FreeCAD's recompute), then the document is recomputed once.

_manual = {}                  # document name -> names of AET data objects whose holes changed by hand
bridge_busy = [0]             # > 0 while the bridge runs a command: changes then come from Parametrus, not by hand


class _HoleToolObserver(object):
    def slotFinishRestoreDocument(self, d):
        if App.GuiUp and _aet_bim() is not None:
            from PySide import QtCore
            QtCore.QTimer.singleShot(0, lambda n=d.Name: _migrate_restored(n))

    def slotChangedObject(self, obj, prop):
        if prop == "HoleBims":                           # AET 0.6.2+ drills the parts of a group itself now
            try:
                d = obj.Document
                if bridge_busy[0] or d.Name in _batch or not getattr(obj, HOLES, "") or not list(obj.HoleBims):
                    return
            except Exception:
                return
            self._later(d, [obj])
            return
        if prop != "Shape" or obj.TypeId != "Part::Feature":
            return
        try:
            d = obj.Document
            if bridge_busy[0] or d.Name in _batch or getattr(d, "Restoring", False):
                return                                   # a Parametrus solution: bolts() updates the holes itself
            if not obj.Name.startswith("Bohrungskoerper"):
                return
            datas = []
            for part in obj.InList:                     # the tool lies in the bolt group's App::Part
                if part.TypeId == "App::Part":
                    data = next((x for x in part.Group if HOLES in x.PropertiesList), None)
                    if data is not None and getattr(data, HOLES, "") and getattr(data, "HoleTool", None) == obj:
                        datas.append(data)
        except Exception:
            return
        if not datas:
            return
        self._later(d, datas)

    @staticmethod
    def _later(d, datas):
        first = d.Name not in _manual
        _manual.setdefault(d.Name, set()).update(x.Name for x in datas)
        if first and App.GuiUp:
            from PySide import QtCore
            QtCore.QTimer.singleShot(0, lambda n=d.Name: refresh_manual(n))


def refresh_manual(docname):
    """Parametrus holes of bolt groups changed by hand (see _HoleToolObserver)."""
    names = _manual.pop(docname, set())
    if not names or docname not in App.listDocuments() or docname in _batch:
        return 0
    d = App.getDocument(docname)
    G = _aet()
    native = _aet_bim() is not None
    dropped = 0
    for n in sorted(names):
        data = d.getObject(n)
        part = G.partOf(data) if data is not None and hasattr(G, "partOf") else None
        if part is None:
            continue
        if native:
            dropped += _drop_own_holes(d, data)     # AET drills these parts itself now: no second hole solid
        else:
            _bim_holes(d, part, data, G, None)
    todo = _pending.pop(d.Name, None)
    changed = _apply_targets(d, todo) if todo else 0
    if changed or dropped or any("Touched" in o.State for o in d.Objects if HOLES in o.PropertiesList):
        d.recompute()
    return changed + dropped


_hole_observer = None


def install_observer():
    global _hole_observer
    if _hole_observer is None:
        _hole_observer = _HoleToolObserver()
        App.addDocumentObserver(_hole_observer)


_pending = {}                 # document name -> names of the structures whose collected holes are out of date


def flush(d):
    """Apply the hole solids of all bolt groups changed since the last call to the Subtractions of the drilled parts
    and end the AET batch of this solution (called by the bridge before its document recompute)."""
    todo = _pending.pop(d.Name, None)
    n = 0
    if todo:
        n = _apply_targets(d, todo)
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
        App.Console.PrintWarning("Parametrus bridge: AET batch: %s\n" % e)


def _watch_later():
    from PySide import QtCore
    QtCore.QTimer.singleShot(int(BATCH_IDLE * 1000), _watch)


def _bridge_idle():
    """Seconds without a bridge command (0 while one runs). A solution sends parts long after its last bolt group, and
    this timer also fires inside long commands (FreeCAD's progress bar processes events): ending the batch there
    recomputed the whole document in the middle of the solution."""
    try:
        import parametrus_bridge
        return parametrus_bridge.idle_for()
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
    """Recompute the touched parts Parametrus made in this solution (AET measures their shape), not AET's own objects."""
    todo = [o for o in d.Objects if "Touched" in o.State and not _aet_object(o, G)]
    if todo:
        d.recompute(todo)


def _apply_targets(d, names):
    """Collected hole solid of each named structure: compound of the hole solids of all bolt groups that drill it, the
    structure's only Parametrus entry in Subtractions (one boolean per structure). Unchanged holes touch nothing."""
    import Part
    by_target, collected, bolt_holes = {}, {}, set()
    for o in d.Objects:
        props = o.PropertiesList
        if TARGETS in props:
            bolt_holes.add(o)
            if not o.Shape.isNull():
                for t in getattr(o, TARGETS):
                    by_target.setdefault(t, []).append(o)
        elif PART_HOLES in props:
            collected[getattr(o, PART_HOLES)] = o
    n = 0
    # collected holes of deleted structures
    for t, c in list(collected.items()):
        if d.getObject(t) is None:
            d.removeObject(c.Name)
            del collected[t]
    for t in set(names):
        o = d.getObject(t)
        if o is None or not hasattr(o, "Subtractions"):
            continue
        hs = sorted(by_target.get(t, []), key=lambda h: h.Name)
        c = collected.get(t)
        subs = list(o.Subtractions)
        keep = [x for x in subs if x not in bolt_holes and x is not c]   # files before collected holes: drop BoltHoles
        if not hs:
            if keep != subs:
                o.Subtractions = keep
                n += 1
            if c is not None:
                d.removeObject(c.Name)
            continue
        if c is None:
            c = d.addObject("Part::Feature", "PartHoles")
            c.addProperty("App::PropertyString", PART_HOLES, "Parametrus", "Structure these holes are subtracted from")
            c.setEditorMode(PART_HOLES, 2)
            c.addProperty("App::PropertyString", "NodusKey", "Parametrus", "Hole geometry key")
            c.setEditorMode("NodusKey", 2)
            setattr(c, PART_HOLES, t)
            _hide(c)
            g = hs[0].getParentGroup() if hasattr(hs[0], "getParentGroup") else None
            if g is not None:
                g.addObject(c)
        label = "Holes " + o.Label
        if c.Label != label:
            c.Label = label
        key = "|".join("%s:%s" % (h.Name, getattr(h, "NodusKey", "")) for h in hs)
        if c.NodusKey != key:
            c.Shape = Part.makeCompound([h.Shape for h in hs])
            c.NodusKey = key
            o.touch()            # a new shape of a Subtractions entry does not touch the BIM part by itself
            n += 1
        if keep + [c] != subs:
            o.Subtractions = keep + [c]
            n += 1
    return n
