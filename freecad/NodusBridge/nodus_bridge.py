# Copyright (c) 2026 Lukas Wieser
# SPDX-License-Identifier: MPL-2.0
#
# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.

# Nodus bridge for FreeCAD
# A small JSON-over-TCP server that lets Nodus create, change, query and delete objects
# in the running FreeCAD. One request per line: {"id":1,"cmd":"beam","args":{...}}
# answer per line: {"id":1,"ok":true,"result":...} or {"id":1,"ok":false,"error":"..."}.
#
# GUI: the socket runs in a thread, commands run on the Qt main thread (QTimer).
# Console (freecadcmd): serve_forever() handles commands directly in the main thread.
# Listens on 127.0.0.1 only. Port: env NODUS_FREECAD_PORT or 47800.

import json
import math
import os
import socket
import threading
import traceback
import queue
import fnmatch

import FreeCAD as App

import nodus_profiles as profiles
import nodus_aet

VERSION = "0.6.1"
DEFAULT_PORT = 47800
_server = None


def default_port():
    try:
        return int(os.environ.get("NODUS_FREECAD_PORT", DEFAULT_PORT))
    except ValueError:
        return DEFAULT_PORT


def _port_owner(port):
    """Linux: the process listening on the port, as 'name (PID n)'; None when unknown or not Linux."""
    try:
        inodes = set()
        for fn in ("/proc/net/tcp", "/proc/net/tcp6"):
            try:
                with open(fn) as f:
                    next(f)
                    for line in f:
                        p = line.split()
                        if int(p[1].rsplit(":", 1)[1], 16) == port and p[3] == "0A":
                            inodes.add(p[9])
            except (OSError, StopIteration, ValueError, IndexError):
                pass
        if not inodes:
            return None
        for pid in os.listdir("/proc"):
            if not pid.isdigit():
                continue
            try:
                for fd in os.listdir("/proc/%s/fd" % pid):
                    link = os.readlink("/proc/%s/fd/%s" % (pid, fd))
                    if link.startswith("socket:[") and link[8:-1] in inodes:
                        with open("/proc/%s/comm" % pid) as f:
                            name = f.read().strip()
                        return "%s (PID %s%s)" % (name, pid, ", this %s" % "FreeCAD" if pid == str(os.getpid()) else "")
            except OSError:
                continue
    except Exception:
        pass
    return None


def _bind(port):
    """Listening socket on 127.0.0.1:port; a clear message when the port is taken."""
    s = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    try:
        s.bind(("127.0.0.1", port))
        s.listen(4)
        return s
    except OSError as e:
        s.close()
        if e.errno not in (98, 48, 10048):   # EADDRINUSE on Linux, macOS, Windows
            raise
        who = _port_owner(port)
        raise OSError(e.errno, "port %d is already in use%s. Is another FreeCAD with the Nodus bridge running? "
                      "Close it, or use another port (env NODUS_FREECAD_PORT here and in Nodus)." % (port, " by " + who if who else ""))


# ---------------------------------------------------------------- helpers

def V(p):
    return App.Vector(float(p[0]), float(p[1]), float(p[2]))


def L(v):
    return [v.x, v.y, v.z]


def doc(args=None, create=True):
    name = (args or {}).get("doc")
    if name:
        d = App.getDocument(name) if name in App.listDocuments() else None
        if d is None:
            raise ValueError("Document '%s' is not open" % name)
        return d
    d = App.ActiveDocument
    if d is None and create:
        d = App.newDocument("Nodus")
    if d is None:
        raise ValueError("No active document")
    return d


def find(d, name):
    if not name:
        return None
    if "#" in name:
        dn, on = name.split("#", 1)
        if dn:
            if dn not in App.listDocuments():
                return None          # object of a document that is no longer open
            d = App.getDocument(dn)
        name = on
    return d.getObject(name)


def _target(o):
    """The object itself, or for an App::Link (identical parts shared, see member) the linked master."""
    if o is not None and o.TypeId == "App::Link":
        t = o.getLinkedObject(True)
        return t if t is not None else o
    return o


def _shape(o):
    """Shape in global coordinates, also for links."""
    if o.TypeId == "App::Link":
        import Part
        return Part.getShape(o)
    return getattr(o, "Shape", None)


def info(o):
    r = {"doc": o.Document.Name, "name": o.Name, "label": o.Label, "type": o.TypeId}
    t = _target(o)
    if hasattr(t, "IfcType"):
        r["ifc"] = t.IfcType
        r["kind"] = t.IfcType
    return r


def _set(o, prop, value):
    """Assigns only when the value differs: every assignment marks the object touched and costs a recompute."""
    try:
        old = getattr(o, prop)
        if isinstance(value, App.Placement):
            if old.isSame(value, 1e-7):
                return
        elif isinstance(value, App.Vector):
            if (old - value).Length < 1e-9:
                return
        elif isinstance(value, float) or hasattr(old, "Value"):
            if abs(float(getattr(old, "Value", old)) - float(value)) < 1e-9:
                return
        elif old == value:
            return
    except Exception:
        pass
    setattr(o, prop, value)


def placement(origin, xaxis, yaxis):
    """Placement whose local X/Y axes are xaxis/yaxis (Z = X x Y)."""
    x = V(xaxis).normalize()
    y = V(yaxis)
    z = x.cross(y).normalize()
    y = z.cross(x).normalize()
    m = App.Matrix(x.x, y.x, z.x, 0, x.y, y.y, z.y, 0, x.z, y.z, z.z, 0, 0, 0, 0, 1)
    return App.Placement(V(origin), App.Rotation(m))


def plane_placement(pl):
    if not pl:
        return App.Placement()
    return placement(pl["o"], pl["x"], pl["y"])


# ---------------------------------------------------------------- profiles

_presets = None


def presets():
    global _presets
    if _presets is None:
        try:
            import ArchProfile
            _presets = {}
            for p in ArchProfile.readPresets():
                _presets[p[2].replace(" ", "").upper()] = p
        except Exception:
            _presets = {}
    return _presets


def _num(s):
    return float(s.replace(",", "."))


def parse_profile(text):
    """Section for a profile name: [0, "Nodus", name, "NODUS", (outer, inner)] from the shared section table
    (nodus_profiles.section, same loops as every other host), else the FreeCAD profile catalogue as fallback."""
    t = (text or "").strip()
    try:
        return [0, "Nodus", profiles.section_name(t), "NODUS", profiles.member_section(t, corner_segments=6)]
    except ValueError:
        p = presets().get(t.replace(" ", "").upper())
        if p is not None:
            return list(p)
        raise


# ---------------------------------------------------------------- object building

_materials = {}


def _is_material(o):
    """Arch/BIM material (the type differs between FreeCAD versions: App::MaterialObjectPython, FeaturePython ...)."""
    if "Material" in o.TypeId:
        return True
    proxy = getattr(o, "Proxy", None)
    return proxy is not None and "Material" in type(proxy).__name__ and "Material" in o.PropertiesList


def material(d, name):
    """One material object per grade and document, reused by every part and every solution. Found by the hidden
    property NodusMaterial (the label alone is not reliable: FreeCAD renames a label that is already taken), else by label."""
    if not name:
        return None
    k = (d.Name, name)
    m = _materials.get(k)
    try:
        if m is not None and d.getObject(m.Name) is m:
            return m
    except Exception:
        pass                                    # deleted meanwhile
    found = None
    for o in d.Objects:
        if "NodusMaterial" in o.PropertiesList:
            if o.NodusMaterial == name:
                found = o
                break
        elif found is None and o.Label == name and _is_material(o):
            found = o
    m = found
    if m is None:
        import Arch
        m = Arch.makeMaterial(name)
        if m.Label != name:
            try:
                m.Label = name
            except Exception:
                pass
    if "NodusMaterial" not in m.PropertiesList:
        m.addProperty("App::PropertyString", "NodusMaterial", "Nodus", "Material grade this object stands for")
        try:
            m.setEditorMode("NodusMaterial", 2)
        except Exception:
            pass
        m.NodusMaterial = name
    _materials[k] = m
    return m


def _remove(d, o):
    if o is None:
        return
    if nodus_aet.is_bolt_group(o):
        nodus_aet.remove(d, o)
        return
    try:
        if hasattr(o, "Base") and o.Base is not None and o.Base.Name.startswith("Profile"):
            base = o.Base
            o.Base = None
            d.removeObject(base.Name)
    except Exception:
        pass
    d.removeObject(o.Name)


def _apply_common(d, o, a):
    if a.get("label"):
        _set(o, "Label", a["label"])
    if a.get("material") and hasattr(o, "Material"):
        m = material(d, a["material"])
        if m is not None and o.Material != m:
            o.Material = m
    if a.get("ifcType") and hasattr(o, "IfcType"):
        try:
            _set(o, "IfcType", a["ifcType"])
        except Exception:
            pass
    if a.get("color") and App.GuiUp:
        try:
            c = a["color"]
            _set(o.ViewObject, "ShapeColor", (c[0] / 255.0, c[1] / 255.0, c[2] / 255.0))
        except Exception:
            pass
    for k, v in (a.get("props") or {}).items():
        if k not in o.PropertiesList:
            o.addProperty("App::PropertyString", k, "Nodus", "Part attribute from Nodus")
        _set(o, k, str(v))


# section geometry version of member profiles: "start" = mirrored as seen from the start point (Tekla), bridge 0.6.1;
# profile objects and shared masters of older bridges are rebuilt
SECTION_VIEW = "start"


def _profile_name(base):
    if base is None:
        return None
    if hasattr(base, "NodusProfile"):
        return base.NodusProfile
    prof = getattr(getattr(base, "Proxy", None), "Profile", None)
    return prof[2] if prof else None


def _make_profile_base(d, prof):
    """Profile object for Arch.makeStructure: FreeCAD Arch profile, or a Part face from the Nodus section table."""
    import Arch
    if prof[3] != "NODUS":
        return Arch.makeProfile(prof)
    import Part
    outer, inner = prof[4]
    def wire(loop):
        pts = [App.Vector(x, y, 0) for x, y in loop]
        clean = [p for i, p in enumerate(pts) if (p - pts[i - 1]).Length > 1e-9]
        return Part.makePolygon(clean + [clean[0]])
    face = Part.Face(wire(outer))
    if inner:
        face = face.cut(Part.Face(wire(inner))).Faces[0]     # hole (wire orientation handled by the boolean)
    o = d.addObject("Part::Feature", "Profile")
    o.Shape = face
    o.addProperty("App::PropertyString", "NodusProfile", "Nodus", "Section name (Nodus section table)")
    o.NodusProfile = prof[2]
    o.addProperty("App::PropertyString", "NodusSectionView", "Nodus", "Section seen from the member start (Tekla)")
    o.NodusSectionView = SECTION_VIEW
    o.Label = prof[2]
    return o


def _position(a):
    return dict(rotation=a.get("rotation", "TOP"), rotation_offset=float(a.get("rotation_offset", 0.0)),
                plane=a.get("plane", "MIDDLE"), plane_offset=float(a.get("plane_offset", 0.0)),
                depth=a.get("depth", "MIDDLE"), depth_offset=float(a.get("depth_offset", 0.0)))


def _outer_loop(prof, base):
    """Outer loop (or bounding rectangle for catalogue profiles) for the placement rules."""
    if prof[3] == "NODUS":
        return prof[4][0]
    bb = base.Shape.BoundBox
    return [(bb.XMin, bb.YMin), (bb.XMax, bb.YMax)]


MASTERS = "Nodus shared parts"


def _masters(d):
    g = d.getObject("NodusShared")
    if g is None:
        g = d.addObject("App::DocumentObjectGroup", "NodusShared")
        g.Label = MASTERS
        if App.GuiUp:
            try:
                g.ViewObject.Visibility = False
            except Exception:
                pass
    return g


def _share_key(prof, length, ifc, a):
    return json.dumps([prof[2], SECTION_VIEW, round(length, 4), ifc, a.get("material") or "", a.get("color") or "",
                       sorted((a.get("props") or {}).items())], sort_keys=True, default=str)


def _master(d, prof, length, ifc, a):
    """Hidden Arch structure for one combination of section, length and attributes; identical members link to it
    (App::Link: one shape for all, so creating and recomputing many equal beams costs almost nothing)."""
    key = _share_key(prof, length, ifc, a)
    g = _masters(d)
    for m in g.Group:
        if getattr(m, "NodusShareKey", None) == key:
            return m
    import Arch
    base = _make_profile_base(d, prof)
    if prof[3] != "NODUS":
        d.recompute()
    m = Arch.makeStructure(base, height=length)
    m.Normal = App.Vector(0, 0, 1)
    m.addProperty("App::PropertyString", "NodusShareKey", "Nodus", "Shared part key")
    m.NodusShareKey = key
    m.IfcType = ifc
    a2 = dict(a)
    a2["label"] = "%s %s %.0f (shared)" % (ifc, prof[2], length)
    _apply_common(d, m, a2)
    g.addObject(m)
    if App.GuiUp:
        for x in (m, base):
            try:
                x.ViewObject.Visibility = False
            except Exception:
                pass
    return m


def cleanup_masters(d):
    """Removes shared masters no link uses any more."""
    g = d.getObject("NodusShared")
    if g is None:
        return
    for m in list(g.Group):
        if not any(x.TypeId == "App::Link" for x in m.InList):
            g.removeObject(m)
            _remove(d, m)


def member(a, default_ifc):
    """Beam/column: Arch Structure extruded from a profile, placed by nodus_profiles.member_frame (same rules as Tekla).
    With "share" (default) identical members are App::Links to one hidden master structure."""
    import Arch
    d = doc(a)
    prof = parse_profile(a.get("profile", "HEA300"))
    ifc = a.get("ifcType") or default_ifc
    share = a.get("share", True)
    o = find(d, a.get("name"))
    is_link = o is not None and o.TypeId == "App::Link"
    if o is not None and (is_link != bool(share) or not (is_link or (hasattr(o, "Base") and hasattr(o, "Height") and o.TypeId == "Part::FeaturePython"))):
        _remove(d, o)
        o = None
    label = a.get("label") or "%s %s" % (ifc, prof[2])
    if share:
        outer = prof[4][0] if prof[3] == "NODUS" else None
        if outer is None:
            # catalogue profile: bounding box of the profile shape for the placement rules
            tmp = _make_profile_base(d, prof)
            d.recompute()
            outer = _outer_loop(prof, tmp)
            d.removeObject(tmp.Name)
        origin, u, v, w, length = profiles.member_frame(tuple(a["start"]), tuple(a["end"]), outer, **_position(a))
        m = _master(d, prof, length, ifc, a)
        if o is None:
            o = d.addObject("App::Link", "Member")
        if o.LinkedObject != m:
            o.LinkedObject = m
        _set(o, "Placement", placement(list(origin), list(u), list(v)))
        _set(o, "Label", label)
        return info(o)
    if o is not None:
        base = o.Base
        same = _profile_name(base) == prof[2] and ((prof[3] == "NODUS" and getattr(base, "NodusSectionView", "") == SECTION_VIEW) or list(getattr(getattr(base, "Proxy", None), "Profile", None) or [])[2:] == prof[2:])
        if not same:
            if base is not None:
                o.Base = None
                d.removeObject(base.Name)
            base = _make_profile_base(d, prof)
            o.Base = base
    else:
        base = _make_profile_base(d, prof)
        o = Arch.makeStructure(base, height=1.0)
    _set(base, "Placement", App.Placement())
    if prof[3] != "NODUS":
        d.recompute()
    origin, u, v, w, length = profiles.member_frame(tuple(a["start"]), tuple(a["end"]), _outer_loop(prof, base), **_position(a))
    _set(o, "Height", length)
    if App.GuiUp:
        try:
            base.ViewObject.Visibility = False
        except Exception:
            pass
    _set(o, "Normal", App.Vector(0, 0, 1))
    _set(o, "Placement", placement(list(origin), list(u), list(v)))
    _set(o, "IfcType", ifc)
    a = dict(a)
    a["label"] = label
    _apply_common(d, o, a)
    return info(o)


def _loft(rings):
    import Part
    wires = []
    for r in rings:
        pts = [App.Vector(*p) for p in r]
        clean = [p for i, p in enumerate(pts) if (p - pts[i - 1]).Length > 1e-9]
        wires.append(Part.makePolygon(clean + [clean[0]]))
    return Part.makeLoft(wires, True, True)


def polybeam(a):
    """Poly beam: solid through mitred section rings (nodus_profiles.polybeam_rings)."""
    d = doc(a)
    prof = parse_profile(a.get("profile", "HEA300"))
    if prof[3] != "NODUS":
        raise ValueError("Poly Beam needs a profile of the Nodus section table or a parametric profile")
    outer, inner = prof[4]
    rings, inner_rings = profiles.polybeam_rings([tuple(p) for p in a["points"]], outer, inner, float(a.get("radius", 0.0)), **_position(a))
    shape = _loft(rings)
    if inner_rings:
        shape = shape.cut(_loft(inner_rings))
    o = find(d, a.get("name"))
    if o is not None and o.TypeId != "Part::Feature":
        _remove(d, o)
        o = None
    if o is None:
        o = d.addObject("Part::Feature", "PolyBeam")
    o.Shape = shape
    if "NodusProfile" not in o.PropertiesList:
        o.addProperty("App::PropertyString", "NodusProfile", "Nodus", "Section name (Nodus section table)")
    o.NodusProfile = prof[2]
    if not a.get("label"):
        a = dict(a)
        a["label"] = "PolyBeam %s" % prof[2]
    _apply_common(d, o, a)
    return info(o)


def plate(a):
    """Contour plate: outline with chamfers, thickness from the profile (PL20), placed by nodus_profiles.plate_solid."""
    import Arch
    import Part
    d = doc(a)
    t = profiles.plate_thickness(a.get("profile", "PL20"))
    base_pts, vec = profiles.plate_solid([tuple(p) for p in a["points"]], a.get("chamfers"), t, a.get("depth", "MIDDLE"), float(a.get("depth_offset", 0.0)))
    pts = [App.Vector(*p) for p in base_pts]
    face = Part.Face(Part.makePolygon(pts + [pts[0]]))
    o = find(d, a.get("name"))
    if o is not None and not (hasattr(o, "Base") and hasattr(o, "Height")):
        _remove(d, o)
        o = None
    if o is None:
        base = d.addObject("Part::Feature", "PlateOutline")
        base.Shape = face
        o = Arch.makeStructure(base, height=t)
    else:
        base = o.Base
        if base is None or base.TypeId != "Part::Feature":
            base = d.addObject("Part::Feature", "PlateOutline")
            o.Base = base
        base.Shape = face
        o.Height = t
    if App.GuiUp:
        try:
            base.ViewObject.Visibility = False
        except Exception:
            pass
    o.Normal = App.Vector(*vec).normalize()
    o.IfcType = a.get("ifcType") or "Plate"
    if not a.get("label"):
        a = dict(a)
        a["label"] = "Plate %s" % a.get("profile", "PL20")
    _apply_common(d, o, a)
    return info(o)


def solid(a):
    """Part primitives: box, cylinder, sphere, extrusion of a closed polyline."""
    import Part
    d = doc(a)
    kind = a["kind"]
    pl = plane_placement(a.get("plane"))
    if kind == "box":
        shape = Part.makeBox(float(a["x"]), float(a["y"]), float(a["z"]))
    elif kind == "cylinder":
        shape = Part.makeCylinder(float(a["radius"]), float(a["height"]))
    elif kind == "sphere":
        shape = Part.makeSphere(float(a["radius"]))
    elif kind == "extrude":
        pts = [V(p) for p in a["points"]]
        if (pts[0] - pts[-1]).Length > 1e-9:
            pts.append(pts[0])
        shape = Part.Face(Part.makePolygon(pts)).extrude(V(a["direction"]))
        pl = App.Placement()
    elif kind == "polyline":
        pts = [V(p) for p in a["points"]]
        shape = Part.makePolygon(pts)
        pl = App.Placement()
    else:
        raise ValueError("Unknown solid kind '%s'" % kind)
    o = find(d, a.get("name"))
    if o is not None and o.TypeId != "Part::Feature":
        _remove(d, o)
        o = None
    if o is None:
        o = d.addObject("Part::Feature", kind.capitalize())
    o.Shape = shape
    o.Placement = pl
    _apply_common(d, o, a)
    return info(o)


def boolean(a):
    d = doc(a)
    op = a.get("op", "cut").lower()
    types = {"cut": "Part::Cut", "fuse": "Part::Fuse", "union": "Part::Fuse", "common": "Part::Common", "intersect": "Part::Common"}
    if op not in types:
        raise ValueError("Unknown boolean '%s' (cut, fuse, common)" % op)
    base, tool = find(d, a["a"]), find(d, a["b"])
    if base is None or tool is None:
        raise ValueError("Boolean: object not found")
    o = find(d, a.get("name"))
    if o is not None and o.TypeId != types[op]:
        _remove(d, o)
        o = None
    if o is None:
        o = d.addObject(types[op], op.capitalize())
    o.Base = base
    o.Tool = tool
    if App.GuiUp:
        try:
            base.ViewObject.Visibility = False
            tool.ViewObject.Visibility = False
        except Exception:
            pass
    _apply_common(d, o, a)
    return info(o)


# ---------------------------------------------------------------- query

def to_json(v, depth=0):
    if v is None or isinstance(v, (bool, int, float, str)):
        return v
    if isinstance(v, App.Vector):
        return {"$v": L(v)}
    if isinstance(v, App.Placement):
        r = v.Rotation
        return {"$pl": {"o": L(v.Base), "x": L(r.multVec(App.Vector(1, 0, 0))), "y": L(r.multVec(App.Vector(0, 1, 0)))}}
    if hasattr(v, "Value") and hasattr(v, "Unit"):      # Quantity
        return v.Value
    if hasattr(v, "TypeId") and hasattr(v, "Name") and hasattr(v, "Document"):
        return {"$obj": info(v)}
    if isinstance(v, (list, tuple)) and depth < 3:
        return [to_json(x, depth + 1) for x in v]
    if isinstance(v, dict) and depth < 3:
        return {str(k): to_json(x, depth + 1) for k, x in v.items()}
    return str(v)


def from_json(v, d):
    if isinstance(v, dict):
        if "$v" in v:
            return V(v["$v"])
        if "$pl" in v:
            return plane_placement(v["$pl"])
        if "$obj" in v:
            return find(d, v["$obj"]["name"])
    if isinstance(v, list):
        return [from_json(x, d) for x in v]
    return v


def list_objects(a):
    d = doc(a, create=False) if App.ActiveDocument or a.get("doc") else None
    if d is None:
        return []
    t = (a.get("type") or "").strip()
    lab = (a.get("label") or "").strip()
    res = []
    for o in d.Objects:
        if o.Name == "NodusShared" or "NodusShareKey" in o.PropertiesList or "NodusGroupOwner" in o.PropertiesList or (o.Name.startswith("Profile") and any("NodusShareKey" in x.PropertiesList for x in o.InList)):
            continue                                  # hidden masters of shared members
        if t:
            ifc = getattr(_target(o), "IfcType", "") or ""
            if not (fnmatch.fnmatch(o.TypeId.lower(), t.lower()) or ifc.lower() == t.lower() or fnmatch.fnmatch(ifc.lower(), t.lower())):
                continue
        if lab and not fnmatch.fnmatch(o.Label.lower(), lab.lower()):
            continue
        if a.get("visibleOnly") and App.GuiUp and not o.ViewObject.Visibility:
            continue
        res.append(info(o))
    return res


def object_details(a):
    d = doc(a)
    d.recompute()
    res = []
    for n in a["names"]:
        o = find(d, n)
        if o is None:
            res.append(None)
            continue
        r = info(o)
        r["placement"] = to_json(o.Placement)["$pl"] if hasattr(o, "Placement") else None
        shp = _shape(o)
        t = _target(o)
        if shp is not None and not shp.isNull():
            bb = shp.BoundBox
            r["bbox"] = [bb.XMin, bb.YMin, bb.ZMin, bb.XMax, bb.YMax, bb.ZMax]
            r["volume"] = shp.Volume
            r["area"] = shp.Area
            r["length"] = shp.Length
            r["valid"] = shp.isValid()
        if hasattr(t, "Height"):
            r["height"] = to_json(t.Height)
        if hasattr(t, "Material") and t.Material is not None:
            r["material"] = t.Material.Label
        if hasattr(t, "Base") and _profile_name(t.Base):
            r["profile"] = _profile_name(t.Base)
        if t is not o:
            r["shared"] = t.Name
        res.append(r)
    return res


def get_props(a):
    d = doc(a)
    d.recompute()
    o = find(d, a["name"])
    if o is None:
        raise ValueError("Object '%s' not found" % a["name"])
    t = _target(o)
    names = a.get("props") or [n for n in o.PropertiesList if n != OWNER] + [n for n in t.PropertiesList if n not in o.PropertiesList and n not in ("NodusShareKey", OWNER)]
    def val(n):
        if n in o.PropertiesList:
            return to_json(getattr(o, n))
        if t is not o and n in t.PropertiesList:      # shared member: attribute of the master
            return to_json(getattr(t, n))
        return None
    return {n: val(n) for n in names}


def set_prop(a):
    d = doc(a)
    o = find(d, a["name"])
    if o is None:
        raise ValueError("Object '%s' not found" % a["name"])
    p = a["prop"]
    t = _target(o)
    value = from_json(a.get("value"), d)
    if p not in o.PropertiesList and t is not o and p in t.PropertiesList:
        # shared member (link): give the link its own value (same type as the master's) instead of changing every member
        o.addProperty(t.getTypeIdOfProperty(p), p, "Nodus", "Own value of this member")
    if p not in o.PropertiesList:
        if a.get("create"):
            if not p.isidentifier():
                raise ValueError("'%s' is not a valid property name (letters, digits and '_', no leading digit)" % p)
            o.addProperty(_prop_type(a.get("type"), value), p, "Nodus", "Added by Nodus")
        else:
            raise ValueError("Object '%s' has no property '%s'" % (o.Label, p))
    try:
        setattr(o, p, value)
    except (TypeError, ValueError):
        if o.getTypeIdOfProperty(p) not in ("App::PropertyString", "App::PropertyStringList"):
            raise
        setattr(o, p, [str(x) for x in value] if isinstance(value, list) else str(value))   # text property: store as text
    return info(o)


_PROP_TYPES = {
    "Bool": "App::PropertyBool", "Integer": "App::PropertyInteger", "Float": "App::PropertyFloat",
    "String": "App::PropertyString", "Vector": "App::PropertyVector", "Placement": "App::PropertyPlacement",
    "Link": "App::PropertyLink", "LinkList": "App::PropertyLinkList", "StringList": "App::PropertyStringList",
}


def _prop_type(hint, value):
    """FreeCAD property type for a new property: from the client's hint, else from the value."""
    if hint in _PROP_TYPES:
        return _PROP_TYPES[hint]
    if isinstance(value, bool):
        return "App::PropertyBool"
    if isinstance(value, int):
        return "App::PropertyInteger"
    if isinstance(value, float):
        return "App::PropertyFloat"
    if isinstance(value, App.Vector):
        return "App::PropertyVector"
    if isinstance(value, App.Placement):
        return "App::PropertyPlacement"
    if isinstance(value, App.DocumentObject):
        return "App::PropertyLink"
    if isinstance(value, list):
        if value and all(isinstance(x, App.DocumentObject) for x in value):
            return "App::PropertyLinkList"
        return "App::PropertyStringList"
    return "App::PropertyString"


OWNER = "NodusOwner"


def _owns(o, owner):
    """True when o belongs to the node `owner`. Object names are reused by FreeCAD (and a saved graph keeps the names of
    another session's document), so a remembered name alone may point to an object of another node or to a shared master."""
    if not owner:
        return True
    if OWNER in o.PropertiesList:
        return o.getPropertyByName(OWNER) == owner
    # object of an older bridge without owner tag: only a top-level part, never a master, profile or boolean input
    return "NodusShareKey" not in o.PropertiesList and all(
        x.TypeId == "App::DocumentObjectGroup" and x.Name != "NodusShared" for x in o.InList)


def _tag(o, owner):
    if not owner:
        return
    if OWNER not in o.PropertiesList:
        o.addProperty("App::PropertyString", OWNER, "Nodus", "Node that created this object")
        try:
            o.setEditorMode(OWNER, 2)       # hidden in the property view
        except Exception:
            pass
    if o.getPropertyByName(OWNER) != owner:
        setattr(o, OWNER, owner)


ROOT_GROUP = "Nodus"
_groups = {}


def _node_group(d, owner, title):
    """Folder of one Nodus node in the model tree (inside the folder "Nodus"), found again by the node id."""
    g = _groups.get((d.Name, owner))
    try:
        if g is not None and d.getObject(g.Name) is g:
            if title and g.Label != title:
                g.Label = title
            return g
    except Exception:
        pass                                    # deleted meanwhile
    for o in d.Objects:
        if "NodusGroupOwner" in o.PropertiesList and o.NodusGroupOwner == owner:
            if title and o.Label != title:
                o.Label = title
            _groups[(d.Name, owner)] = o
            return o
    root = None
    for o in d.Objects:
        if "NodusGroupOwner" in o.PropertiesList and o.NodusGroupOwner == "":
            root = o
            break
    if root is None:
        root = d.addObject("App::DocumentObjectGroup", "NodusParts")
        root.Label = ROOT_GROUP
        root.addProperty("App::PropertyString", "NodusGroupOwner", "Nodus", "Folder of the parts made by Nodus")
        root.setEditorMode("NodusGroupOwner", 2)
    g = d.addObject("App::DocumentObjectGroup", "NodusGroup")
    g.Label = title or "Nodus node"
    g.addProperty("App::PropertyString", "NodusGroupOwner", "Nodus", "Node whose parts this folder holds")
    g.setEditorMode("NodusGroupOwner", 2)
    g.NodusGroupOwner = owner
    root.addObject(g)
    _groups[(d.Name, owner)] = g
    return g


def _put_in_group(o, owner, title):
    """New parts go into the folder of their node; a part the user moved into another folder stays there."""
    try:
        if o.getParentGroup() is not None:
            return
        _node_group(o.Document, owner, title).addObject(o)
    except Exception:
        pass                                    # grouping is only for the model tree


def cleanup_groups(d):
    """Removes node folders that became empty (node deleted), and the Nodus folder when it is empty."""
    for o in list(d.Objects):
        if "NodusGroupOwner" in o.PropertiesList and o.NodusGroupOwner and not o.Group:
            d.removeObject(o.Name)
    for o in list(d.Objects):
        if "NodusGroupOwner" in o.PropertiesList and not o.NodusGroupOwner and not o.Group:
            d.removeObject(o.Name)


def _owned(fn):
    """Bake command with "owner": the remembered object ("name") is only reused when it belongs to that node."""
    def run(a):
        owner = a.get("owner")
        if owner and a.get("name"):
            o = find(doc(a), a["name"])
            if o is not None and not _owns(o, owner):
                a = dict(a)
                a["name"] = None
        r = fn(a)
        if owner and isinstance(r, dict) and r.get("name"):
            o = App.getDocument(r["doc"]).getObject(r["name"])
            if o is not None:
                _tag(o, owner)
                _put_in_group(o, owner, a.get("group"))
        return r
    return run


def delete(a):
    d = doc(a, create=False)
    owner = a.get("owner")
    n = 0
    for name in a.get("names", []):
        o = find(d, name)
        if o is not None and _owns(o, owner):
            _remove(d, o)
            n += 1
    return n


def run_python(a):
    d = doc(a)
    ns = {"App": App, "FreeCAD": App, "doc": d, "result": None}
    try:
        import Part
        ns["Part"] = Part
    except Exception:
        pass
    for k, v in (a.get("vars") or {}).items():
        ns[k] = from_json(v, d)
    exec(a["code"], ns)
    return to_json(ns.get("result"))


def selection(a):
    if not App.GuiUp:
        return []
    import FreeCADGui
    return [info(o) for o in FreeCADGui.Selection.getSelection()]


def doc_info(a):
    d = App.ActiveDocument
    if d is None:
        return None
    return {"name": d.Name, "label": d.Label, "file": d.FileName, "objects": len(d.Objects)}


def recompute(a):
    d = doc(a, create=False) if App.ActiveDocument or a.get("doc") else None
    if d is None:
        return 0
    cleanup_masters(d)
    cleanup_groups(d)
    nodus_aet.flush(d)
    n = d.recompute()
    if App.GuiUp and a.get("fit"):
        try:
            import FreeCADGui
            FreeCADGui.SendMsgToActiveView("ViewFit")
        except Exception:
            pass
    return n


def new_doc(a):
    name = a.get("name") or "Nodus"
    d = App.newDocument(name)
    App.setActiveDocument(d.Name)
    return doc_info(a)


def save_doc(a):
    d = doc(a, create=False)
    if a.get("file"):
        d.saveAs(a["file"])
    else:
        d.save()
    return doc_info(a)


COMMANDS = {
    "ping": lambda a: {"bridge": VERSION, "freecad": ".".join(App.Version()[:3]), "gui": bool(App.GuiUp), "doc": doc_info(a)},
    "doc.info": doc_info,
    "doc.new": new_doc,
    "doc.save": save_doc,
    "doc.recompute": recompute,
    "beam": _owned(lambda a: member(a, "Beam")),
    "column": _owned(lambda a: member(a, "Column")),
    "member": _owned(lambda a: member(a, "Beam")),
    "polybeam": _owned(polybeam),
    "plate": _owned(plate),
    "solid": _owned(solid),
    "boolean": _owned(boolean),
    "list": list_objects,
    "details": object_details,
    "props.get": get_props,
    "props.set": set_prop,
    "delete": delete,
    "exists": lambda a: [find(doc(a), n) is not None for n in a.get("names", [])],
    "python": run_python,
    "selection": selection,
    "aet.info": nodus_aet.available,
    "aet.bolts": _owned(lambda a: nodus_aet.bolts(a, doc, find, _put_in_group)),
}


def handle(line):
    try:
        req = json.loads(line)
    except Exception as e:
        return {"id": None, "ok": False, "error": "Bad JSON: %s" % e}
    rid = req.get("id")
    try:
        fn = COMMANDS.get(req.get("cmd"))
        if fn is None:
            raise ValueError("Unknown command '%s'" % req.get("cmd"))
        return {"id": rid, "ok": True, "result": fn(req.get("args") or {})}
    except Exception as e:
        App.Console.PrintLog("Nodus bridge: " + traceback.format_exc() + "\n")
        return {"id": rid, "ok": False, "error": "%s: %s" % (type(e).__name__, e)}


# ---------------------------------------------------------------- server

def _log(text):
    """Report view (from any thread) and, with NODUS_BRIDGE_LOG set, a log file."""
    try:
        App.Console.PrintWarning(text + "\n")
    except Exception:
        pass
    path = os.environ.get("NODUS_BRIDGE_LOG")
    if path:
        with open(path, "a") as f:
            f.write(text + "\n")


class Server(object):
    def __init__(self, port=None, gui=None):
        self.port = port or default_port()
        self.gui = App.GuiUp if gui is None else gui
        self.sock = None
        self.running = False
        self.jobs = queue.Queue()
        self.timer = None

    def start(self):
        self.sock = _bind(self.port)
        self.running = True
        if self.gui:
            threading.Thread(target=self._accept_loop, daemon=True).start()
            from PySide import QtCore
            self.timer = QtCore.QTimer()
            self.timer.timeout.connect(self._pump)
            self.timer.start(15)
        App.Console.PrintMessage("Nodus bridge %s listening on 127.0.0.1:%d\n" % (VERSION, self.port))

    def stop(self):
        self.running = False
        if self.timer is not None:
            self.timer.stop()
        try:
            self.sock.shutdown(socket.SHUT_RDWR)   # Linux: close() alone leaves a blocked accept() holding the port
        except Exception:
            pass
        try:
            self.sock.close()
        except Exception:
            pass
        App.Console.PrintMessage("Nodus bridge stopped\n")

    # GUI mode: socket threads hand lines to the main thread
    def _accept_loop(self):
        while self.running:
            try:
                conn, _ = self.sock.accept()
            except OSError:
                break
            threading.Thread(target=self._client, args=(conn, self._dispatch_main), daemon=True).start()

    def _dispatch_main(self, line):
        box = {}
        ev = threading.Event()
        self.jobs.put((line, box, ev))
        ev.wait()
        return box["r"]

    def _pump(self):
        # Nodus sends the next request right after each answer: wait a moment for it instead of returning to the
        # 15 ms timer (that latency per object made big graphs slow); give the GUI a turn at least every 0.3 s.
        import time
        t0 = time.time()
        try:
            line, box, ev = self.jobs.get_nowait()
            while True:
                try:
                    box["r"] = handle(line)
                finally:
                    ev.set()
                if time.time() - t0 > 0.3:
                    break
                line, box, ev = self.jobs.get(timeout=0.004)
        except queue.Empty:
            pass

    def _client(self, conn, dispatch):
        f = conn.makefile("rwb")
        try:
            for raw in f:
                line = raw.decode("utf-8").strip()
                if not line:
                    continue
                if line == "__quit__":
                    self.running = False
                    break
                resp = dispatch(line)
                f.write((json.dumps(resp) + "\n").encode("utf-8"))
                f.flush()
        except (ConnectionAbortedError, ConnectionResetError, BrokenPipeError):
            pass    # Nodus closed or switched the connection (normal, e.g. Nodus closed or host switched)
        except Exception:
            _log("Nodus bridge: connection error\n" + traceback.format_exc())
        finally:
            try:
                f.close()
                conn.close()
            except Exception:
                pass

    # console mode: one client after the other, commands run in this thread
    def serve_forever(self):
        if self.sock is None:
            self.gui = False
            self.start()
        while self.running:
            try:
                conn, _ = self.sock.accept()
            except OSError:
                break
            self._client(conn, handle)
        self.stop()


def start(port=None):
    """Starts the bridge in the FreeCAD GUI (non-blocking)."""
    global _server
    if _server is not None and _server.running:
        App.Console.PrintMessage("Nodus bridge already running on port %d\n" % _server.port)
        return _server
    _server = Server(port)
    _server.start()
    return _server


def stop():
    global _server
    if _server is not None:
        _server.stop()
        _server = None


def is_running():
    return _server is not None and _server.running
