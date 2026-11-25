# Nodus bridge for FreeCAD
# A small JSON-over-TCP server that lets Nodus4FreeCAD create, change, query and delete objects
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

VERSION = "0.1.0"
DEFAULT_PORT = 47800
_server = None


def default_port():
    try:
        return int(os.environ.get("NODUS_FREECAD_PORT", DEFAULT_PORT))
    except ValueError:
        return DEFAULT_PORT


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


def info(o):
    r = {"doc": o.Document.Name, "name": o.Name, "label": o.Label, "type": o.TypeId}
    if hasattr(o, "IfcType"):
        r["ifc"] = o.IfcType
        r["kind"] = o.IfcType
    return r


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
        return [0, "Nodus", profiles.section_name(t), "NODUS", profiles.section(t, corner_segments=6)]
    except ValueError:
        p = presets().get(t.replace(" ", "").upper())
        if p is not None:
            return list(p)
        raise


# ---------------------------------------------------------------- object building

def material(d, name):
    if not name:
        return None
    for o in d.Objects:
        if o.Label == name and o.TypeId.startswith("App::MaterialObject"):
            return o
    import Arch
    m = Arch.makeMaterial(name)
    return m


def _remove(d, o):
    if o is None:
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
        o.Label = a["label"]
    if a.get("material") and hasattr(o, "Material"):
        m = material(d, a["material"])
        if m is not None:
            o.Material = m
    if a.get("ifcType") and hasattr(o, "IfcType"):
        try:
            o.IfcType = a["ifcType"]
        except Exception:
            pass
    if a.get("color") and App.GuiUp:
        try:
            c = a["color"]
            o.ViewObject.ShapeColor = (c[0] / 255.0, c[1] / 255.0, c[2] / 255.0)
        except Exception:
            pass
    for k, v in (a.get("props") or {}).items():
        if k not in o.PropertiesList:
            o.addProperty("App::PropertyString", k, "Nodus", "Part attribute from Nodus")
        setattr(o, k, str(v))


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


def member(a, default_ifc):
    """Beam/column: Arch Structure extruded from a profile, placed by nodus_profiles.member_frame (same rules as Tekla)."""
    import Arch
    d = doc(a)
    prof = parse_profile(a.get("profile", "HEA300"))
    o = find(d, a.get("name"))
    if o is not None and not (hasattr(o, "Base") and hasattr(o, "Height") and o.TypeId == "Part::FeaturePython"):
        _remove(d, o)
        o = None
    if o is not None:
        base = o.Base
        same = _profile_name(base) == prof[2] and (prof[3] == "NODUS" or list(getattr(getattr(base, "Proxy", None), "Profile", None) or [])[2:] == prof[2:])
        if not same:
            if base is not None:
                o.Base = None
                d.removeObject(base.Name)
            base = _make_profile_base(d, prof)
            o.Base = base
    else:
        base = _make_profile_base(d, prof)
        o = Arch.makeStructure(base, height=1.0)
    base.Placement = App.Placement()
    if prof[3] != "NODUS":
        d.recompute()
    origin, u, v, w, length = profiles.member_frame(tuple(a["start"]), tuple(a["end"]), _outer_loop(prof, base), **_position(a))
    o.Height = length
    if App.GuiUp:
        try:
            base.ViewObject.Visibility = False
        except Exception:
            pass
    o.Normal = App.Vector(0, 0, 1)
    o.Placement = placement(list(origin), list(u), list(v))
    o.IfcType = a.get("ifcType") or default_ifc
    if "label" not in a or not a.get("label"):
        a = dict(a)
        a["label"] = "%s %s" % (o.IfcType, prof[2])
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
        if t:
            ifc = getattr(o, "IfcType", "") or ""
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
        shp = getattr(o, "Shape", None)
        if shp is not None and not shp.isNull():
            bb = shp.BoundBox
            r["bbox"] = [bb.XMin, bb.YMin, bb.ZMin, bb.XMax, bb.YMax, bb.ZMax]
            r["volume"] = shp.Volume
            r["area"] = shp.Area
            r["length"] = shp.Length
            r["valid"] = shp.isValid()
        if hasattr(o, "Height"):
            r["height"] = to_json(o.Height)
        if hasattr(o, "Material") and o.Material is not None:
            r["material"] = o.Material.Label
        if hasattr(o, "Base") and _profile_name(o.Base):
            r["profile"] = _profile_name(o.Base)
        res.append(r)
    return res


def get_props(a):
    d = doc(a)
    d.recompute()
    o = find(d, a["name"])
    if o is None:
        raise ValueError("Object '%s' not found" % a["name"])
    names = a.get("props") or o.PropertiesList
    return {n: to_json(getattr(o, n)) if n in o.PropertiesList else None for n in names}


def set_prop(a):
    d = doc(a)
    o = find(d, a["name"])
    if o is None:
        raise ValueError("Object '%s' not found" % a["name"])
    p = a["prop"]
    if p not in o.PropertiesList:
        if a.get("create"):
            o.addProperty("App::PropertyString", p, "Nodus", "Added by Nodus")
        else:
            raise ValueError("Object '%s' has no property '%s'" % (o.Label, p))
    setattr(o, p, from_json(a.get("value"), d))
    return info(o)


def delete(a):
    d = doc(a, create=False)
    n = 0
    for name in a.get("names", []):
        o = find(d, name)
        if o is not None:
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
    "beam": lambda a: member(a, "Beam"),
    "column": lambda a: member(a, "Column"),
    "member": lambda a: member(a, "Beam"),
    "polybeam": polybeam,
    "plate": plate,
    "solid": solid,
    "boolean": boolean,
    "list": list_objects,
    "details": object_details,
    "props.get": get_props,
    "props.set": set_prop,
    "delete": delete,
    "exists": lambda a: [find(doc(a), n) is not None for n in a.get("names", [])],
    "python": run_python,
    "selection": selection,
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
        s = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        s.bind(("127.0.0.1", self.port))
        s.listen(4)
        self.sock = s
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
        try:
            while True:
                line, box, ev = self.jobs.get_nowait()
                try:
                    box["r"] = handle(line)
                finally:
                    ev.set()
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
