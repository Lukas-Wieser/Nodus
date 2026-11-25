# Nodus bridge for Blender
# JSON-over-TCP server that lets Nodus4Blender create, change, query and delete objects in the running Blender.
# One request per line: {"id":1,"cmd":"beam","args":{...}} -> {"id":1,"ok":true,"result":...} / {"ok":false,"error":"..."}
#
# GUI: the socket runs in threads, commands run on Blender's main thread (bpy.app.timers).
# Background (blender -b --python ...): serve_forever() handles commands in the main thread.
# Listens on 127.0.0.1 only. Port: env NODUS_BLENDER_PORT or 47801.
#
# Units: Nodus works in millimetres, Blender in metres (scene unit scale 1). Everything crossing the bridge
# is in mm; SCALE converts (env NODUS_BLENDER_SCALE, default 0.001 = 1 mm -> 0.001 m).

import fnmatch
import json
import math
import os
import queue
import socket
import threading
import traceback

import bpy
import bmesh
from mathutils import Matrix, Vector

from . import profiles

VERSION = "0.1.0"
DEFAULT_PORT = 47801
COLLECTION = "Nodus"
_server = None


def default_port():
    try:
        return int(os.environ.get("NODUS_BLENDER_PORT", DEFAULT_PORT))
    except ValueError:
        return DEFAULT_PORT


def _scale():
    try:
        return float(os.environ.get("NODUS_BLENDER_SCALE", "0.001"))
    except ValueError:
        return 0.001


S = _scale()


# ---------------------------------------------------------------- helpers

def V(p):
    """mm list -> Blender vector (m)."""
    return Vector((float(p[0]) * S, float(p[1]) * S, float(p[2]) * S))


def L(v):
    """Blender vector (m) -> mm list."""
    return [v.x / S, v.y / S, v.z / S]


def D(v):
    """direction list (no scaling)"""
    return Vector((float(v[0]), float(v[1]), float(v[2])))


def scene():
    return bpy.context.scene


def collection():
    sc = scene()
    c = bpy.data.collections.get(COLLECTION)
    if c is None:
        c = bpy.data.collections.new(COLLECTION)
    if c.name not in sc.collection.children:
        sc.collection.children.link(c)
    return c


def find(name):
    if not name:
        return None
    if "#" in name:
        name = name.split("#", 1)[1]
    return bpy.data.objects.get(name)


def info(o):
    r = {"doc": scene().name, "name": o.name, "label": o.name, "type": o.type}
    kind = o.get("nodus_kind")
    if kind:
        r["kind"] = kind
    return r


def frame(origin, xaxis, yaxis):
    """4x4 matrix with local X/Y = xaxis/yaxis at origin (origin in m)."""
    x = Vector(xaxis).normalized()
    z = x.cross(Vector(yaxis)).normalized()
    y = z.cross(x).normalized()
    m = Matrix.Identity(4)
    for i in range(3):
        m[i][0], m[i][1], m[i][2], m[i][3] = x[i], y[i], z[i], origin[i]
    return m


def plane_matrix(pl):
    if not pl:
        return Matrix.Identity(4)
    return frame(V(pl["o"]), D(pl["x"]), D(pl["y"]))


def matrix_plane(m):
    return {"o": L(m.to_translation()), "x": list(m.col[0].to_3d().normalized()), "y": list(m.col[1].to_3d().normalized())}


def axis_frame(a, b, rotation_deg=0.0):
    """Member frame: local Z along a->b, local Y 'up' (web vertical), like the FreeCAD bridge."""
    a, b = V(a), V(b)
    d = b - a
    if d.length < 1e-12:
        raise ValueError("Start and end point are equal")
    z = d.normalized()
    up = Vector((0, 0, 1))
    if abs(z.dot(up)) > 0.999999:
        x = Vector((1, 0, 0))
        y = z.cross(x).normalized()
        x = y.cross(z).normalized()
    else:
        y = (up - z * up.dot(z)).normalized()
        x = y.cross(z).normalized()
    m = frame(a, x, y)
    if rotation_deg:
        m = m @ Matrix.Rotation(math.radians(rotation_deg), 4, "Z")
    return m, d.length


# ---------------------------------------------------------------- profiles (mm, 2D loops in the XY plane)

def _rect(w, h):
    return [(-w / 2, -h / 2), (w / 2, -h / 2), (w / 2, h / 2), (-w / 2, h / 2)]


def _circle(d, n=32):
    r = d / 2.0
    return [(r * math.cos(2 * math.pi * i / n), r * math.sin(2 * math.pi * i / n)) for i in range(n)]


def _ishape(b, h, tw, tf):
    return [(-b / 2, -h / 2), (b / 2, -h / 2), (b / 2, -h / 2 + tf), (tw / 2, -h / 2 + tf), (tw / 2, h / 2 - tf), (b / 2, h / 2 - tf),
            (b / 2, h / 2), (-b / 2, h / 2), (-b / 2, h / 2 - tf), (-tw / 2, h / 2 - tf), (-tw / 2, -h / 2 + tf), (-b / 2, -h / 2 + tf)]


def _num(s):
    return float(s.replace(",", "."))


def parse_profile(text):
    """(outer loop, inner loop or None) in mm. Catalogue names from profiles.py (HEA200, IPE240, UPN200, UPE200, L100x10,
    CFRHS100x5, HFRHS200x100x8, CHS114.3x5, C200x70x20x2, Z..., KU..., KL...) or parametric:
    R200x100 / PL20*200 / RHS200x100x8 / CHS114.3x6 / D60 / I300x150x7x10 (h x b x tw x tf)."""
    import re
    t = (text or "").strip()
    key = t.replace(" ", "").upper()
    sec = profiles.resolve(key)
    if sec is not None:
        return profiles.loops(sec)
    num = r"(\d+(?:[.,]\d+)?)"
    m = re.match(r"^(R|RECT|FL|BL)" + num + "[X*]" + num + "$", key)
    if m:
        return _rect(_num(m.group(2)), _num(m.group(3))), None
    m = re.match(r"^PL" + num + "[X*]" + num + "$", key)
    if m:
        return _rect(_num(m.group(2)), _num(m.group(1))), None
    m = re.match(r"^(RHS|SHS|RR)" + num + "[X*]" + num + "[X*]" + num + "$", key)
    if m:
        w, h, s = _num(m.group(2)), _num(m.group(3)), _num(m.group(4))
        return _rect(w, h), _rect(w - 2 * s, h - 2 * s)
    m = re.match(r"^(CHS|RO|PIPE)" + num + "[X*]" + num + "$", key)
    if m:
        d, s = _num(m.group(2)), _num(m.group(3))
        return _circle(d), _circle(d - 2 * s)
    m = re.match(r"^(D|ROD|RD)" + num + "$", key)
    if m:
        return _circle(_num(m.group(2))), None
    m = re.match(r"^I" + num + "[X*]" + num + "[X*]" + num + "[X*]" + num + "$", key)
    if m:
        h, b, tw, tf = (_num(m.group(i)) for i in range(1, 5))
        return _ishape(b, h, tw, tf), None
    raise ValueError("Unknown profile '%s' (HEA200, IPE300, UPN200, L100x10, CFRHS100x5, CHS114.3x5, C200x70x20x2, ... or R200x100, PL20*200, RHS200x100x8, CHS114.3x6, D60, I300x150x7x10)" % text)


# ---------------------------------------------------------------- mesh building

def prism_mesh(name, outer, inner, length, zscale=True):
    """Prism along local Z from 2D loops (mm) and length (m). Inner loop needs the same vertex count as outer."""
    bm = bmesh.new()
    def ring(loop, z):
        return [bm.verts.new((x * S, y * S, z)) for x, y in loop]
    o0, o1 = ring(outer, 0.0), ring(outer, length)
    n = len(outer)
    for i in range(n):
        j = (i + 1) % n
        bm.faces.new((o0[i], o0[j], o1[j], o1[i]))
    if inner:
        i0, i1 = ring(inner, 0.0), ring(inner, length)
        for i in range(n):
            j = (i + 1) % n
            bm.faces.new((i0[j], i0[i], i1[i], i1[j]))
            bm.faces.new((o0[j], o0[i], i0[i], i0[j]))      # bottom ring
            bm.faces.new((o1[i], o1[j], i1[j], i1[i]))      # top ring
    else:
        bm.faces.new(list(reversed(o0)))
        bm.faces.new(o1)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    return me


def polygon_prism_mesh(name, pts, vec):
    """Extrusion of a closed planar polygon (world mm points) along vec (mm). Mesh in world coordinates."""
    bm = bmesh.new()
    base = [bm.verts.new(V(p)) for p in pts]
    off = Vector((vec[0] * S, vec[1] * S, vec[2] * S))
    top = [bm.verts.new(v.co + off) for v in base]
    n = len(base)
    bm.faces.new(base)
    bm.faces.new(list(reversed(top)))
    for i in range(n):
        j = (i + 1) % n
        bm.faces.new((base[i], base[j], top[j], top[i]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    return me


def _upsert(a, name, data, kind, matrix=None):
    """Creates the object or swaps its data, keeps name/collection; old mesh data is freed."""
    o = find(a.get("name"))
    if o is not None and o.type != ("MESH" if isinstance(data, bpy.types.Mesh) else "CURVE"):
        _remove(o)
        o = None
    if o is None:
        o = bpy.data.objects.new(a.get("label") or name, data)
        collection().objects.link(o)
    else:
        old = o.data
        o.data = data
        if old is not None and old.users == 0:
            (bpy.data.meshes if isinstance(old, bpy.types.Mesh) else bpy.data.curves).remove(old)
        if a.get("label") and _base_name(o.name) != a["label"]:
            o.name = a["label"]                 # Blender adds .001 etc. if the name is taken
    o.matrix_world = matrix if matrix is not None else Matrix.Identity(4)
    o["nodus_kind"] = kind
    _apply_common(o, a)
    return info(o)


def _base_name(name):
    """'Beam HEA200.002' -> 'Beam HEA200'"""
    head, dot, tail = name.rpartition(".")
    return head if dot and tail.isdigit() and len(tail) == 3 else name


def _remove(o):
    data = o.data
    bpy.data.objects.remove(o, do_unlink=True)
    try:
        if data is not None and data.users == 0:
            if isinstance(data, bpy.types.Mesh):
                bpy.data.meshes.remove(data)
            elif isinstance(data, bpy.types.Curve):
                bpy.data.curves.remove(data)
    except Exception:
        pass


def material(name, color=None):
    m = bpy.data.materials.get(name)
    if m is None:
        m = bpy.data.materials.new(name)
        m.use_nodes = True
    if color:
        c = (color[0] / 255.0, color[1] / 255.0, color[2] / 255.0, 1.0)
        m.diffuse_color = c
        bsdf = m.node_tree.nodes.get("Principled BSDF") if m.use_nodes and m.node_tree else None
        if bsdf is not None:
            bsdf.inputs["Base Color"].default_value = c
    return m


def _apply_common(o, a):
    if a.get("material") and o.data is not None and hasattr(o.data, "materials"):
        m = material(a["material"], a.get("color"))
        if len(o.data.materials) == 0:
            o.data.materials.append(m)
        else:
            o.data.materials[0] = m
    elif a.get("color") and o.data is not None and hasattr(o.data, "materials"):
        c = a["color"]
        m = material("Nodus %02X%02X%02X" % (int(c[0]), int(c[1]), int(c[2])), c)
        if len(o.data.materials) == 0:
            o.data.materials.append(m)
        else:
            o.data.materials[0] = m
    for k, v in (a.get("props") or {}).items():
        o[k] = v


def member(a, kind):
    m, length = axis_frame(a["start"], a["end"], float(a.get("rotation", 0.0)))
    outer, inner = parse_profile(a.get("profile", "HEA200"))
    me = prism_mesh(a.get("profile", "Member"), outer, inner, length)
    a = dict(a)
    old = find(a.get("name"))
    if not a.get("label") and (old is None or old.name.startswith(kind + " ")):
        a["label"] = "%s %s" % (kind, a.get("profile", ""))   # automatic name follows the profile
    r = _upsert(a, kind, me, kind, m)
    o = find(r["name"])
    o["nodus_profile"] = a.get("profile", "")
    return r


def plate(a):
    pts = a["points"]
    if len(pts) < 3:
        raise ValueError("A plate needs at least 3 points")
    if (V(pts[0]) - V(pts[-1])).length < 1e-12:
        pts = pts[:-1]
    p0, p1, p2 = V(pts[0]), V(pts[1]), V(pts[2])
    n = Vector((0, 0, 0))
    vs = [V(p) for p in pts]
    for i in range(len(vs)):                       # Newell normal
        c, d = vs[i], vs[(i + 1) % len(vs)]
        n.x += (c.y - d.y) * (c.z + d.z)
        n.y += (c.z - d.z) * (c.x + d.x)
        n.z += (c.x - d.x) * (c.y + d.y)
    n.normalize()
    if a.get("flip"):
        n = -n
    t = float(a.get("thickness", 10.0))
    me = polygon_prism_mesh("Plate", pts, [n.x * t, n.y * t, n.z * t])
    a = dict(a)
    if not a.get("label") and not a.get("name"):
        a["label"] = "Plate %g" % t
    return _upsert(a, "Plate", me, "Plate")


def solid(a):
    kind = a["kind"]
    m = plane_matrix(a.get("plane"))
    bm = bmesh.new()
    if kind == "box":
        x, y, z = float(a["x"]) * S, float(a["y"]) * S, float(a["z"]) * S
        bmesh.ops.create_cube(bm, size=1.0)
        bmesh.ops.scale(bm, vec=(x, y, z), verts=bm.verts)
        bmesh.ops.translate(bm, vec=(x / 2, y / 2, z / 2), verts=bm.verts)
    elif kind == "cylinder":
        r, h = float(a["radius"]) * S, float(a["height"]) * S
        bmesh.ops.create_cone(bm, cap_ends=True, segments=48, radius1=r, radius2=r, depth=h)
        bmesh.ops.translate(bm, vec=(0, 0, h / 2), verts=bm.verts)
    elif kind == "sphere":
        bmesh.ops.create_uvsphere(bm, u_segments=48, v_segments=24, radius=float(a["radius"]) * S)
    elif kind == "extrude":
        bm.free()
        pts = a["points"]
        if (V(pts[0]) - V(pts[-1])).length < 1e-12:
            pts = pts[:-1]
        return _upsert(a, "Extrude", polygon_prism_mesh("Extrude", pts, a["direction"]), "Extrude")
    elif kind == "polyline":
        bm.free()
        cu = bpy.data.curves.new("Polyline", "CURVE")
        cu.dimensions = "3D"
        sp = cu.splines.new("POLY")
        sp.points.add(len(a["points"]) - 1)
        for i, p in enumerate(a["points"]):
            v = V(p)
            sp.points[i].co = (v.x, v.y, v.z, 1.0)
        return _upsert(a, "Polyline", cu, "Polyline")
    else:
        bm.free()
        raise ValueError("Unknown solid kind '%s'" % kind)
    me = bpy.data.meshes.new(kind.capitalize())
    bm.to_mesh(me)
    bm.free()
    return _upsert(a, kind.capitalize(), me, kind.capitalize(), m)


def boolean(a):
    ops = {"cut": "DIFFERENCE", "fuse": "UNION", "union": "UNION", "common": "INTERSECT", "intersect": "INTERSECT"}
    op = a.get("op", "cut").lower()
    if op not in ops:
        raise ValueError("Unknown boolean '%s' (cut, fuse, common)" % op)
    base, tool = find(a["a"]), find(a["b"])
    if base is None or tool is None:
        raise ValueError("Boolean: object not found")
    if base.type != "MESH" or tool.type != "MESH":
        raise ValueError("Boolean needs two mesh objects")
    # result = evaluated copy of A with the modifier applied; A and B stay (hidden) so the graph can update them
    tmp = base.modifiers.new("NodusBoolean", "BOOLEAN")
    tmp.operation = ops[op]
    tmp.object = tool
    tmp.solver = "EXACT"
    dg = bpy.context.evaluated_depsgraph_get()
    dg.update()
    ev = base.evaluated_get(dg)
    me = bpy.data.meshes.new_from_object(ev)
    base.modifiers.remove(tmp)
    me.transform(base.matrix_world)
    base.hide_set(True) if bpy.context.view_layer.objects.get(base.name) else None
    tool.hide_set(True) if bpy.context.view_layer.objects.get(tool.name) else None
    base.hide_render = tool.hide_render = True
    a = dict(a)
    if not a.get("label") and not a.get("name"):
        a["label"] = op.capitalize()
    r = _upsert(a, op.capitalize(), me, "Boolean")
    o = find(r["name"])
    if base.data and len(base.data.materials) and len(o.data.materials) == 0:
        o.data.materials.append(base.data.materials[0])
    return r


# ---------------------------------------------------------------- query

def to_json(v, depth=0):
    if v is None or isinstance(v, (bool, int, float, str)):
        return v
    if isinstance(v, Vector):
        return {"$v": L(v.to_3d())} if len(v) >= 3 else list(v)
    if isinstance(v, Matrix):
        return {"$pl": matrix_plane(v)}
    if isinstance(v, bpy.types.Object):
        return {"$obj": info(v)}
    if isinstance(v, bpy.types.ID):
        return v.name
    if hasattr(v, "to_list"):
        return v.to_list()
    if isinstance(v, (list, tuple)) and depth < 3:
        return [to_json(x, depth + 1) for x in v]
    if hasattr(v, "__len__") and hasattr(v, "__getitem__") and depth < 3:
        try:
            return [to_json(x, depth + 1) for x in v]
        except Exception:
            pass
    if isinstance(v, dict) and depth < 3:
        return {str(k): to_json(x, depth + 1) for k, x in v.items()}
    return str(v)


def from_json(v):
    if isinstance(v, dict):
        if "$v" in v:
            return V(v["$v"])
        if "$pl" in v:
            return plane_matrix(v["$pl"])
        if "$obj" in v:
            return find(v["$obj"]["name"])
    if isinstance(v, list):
        return [from_json(x) for x in v]
    return v


def list_objects(a):
    t = (a.get("type") or "").strip().lower()
    lab = (a.get("label") or "").strip().lower()
    res = []
    for o in scene().objects:
        if t:
            kind = (o.get("nodus_kind") or "").lower()
            if not (fnmatch.fnmatch(o.type.lower(), t) or fnmatch.fnmatch(kind, t)):
                continue
        if lab and not fnmatch.fnmatch(o.name.lower(), lab):
            continue
        res.append(info(o))
    return res


def _mesh_volume(o):
    if o.type != "MESH":
        return None
    bm = bmesh.new()
    dg = bpy.context.evaluated_depsgraph_get()
    bm.from_object(o, dg)
    bm.transform(o.matrix_world)
    vol = bm.calc_volume(signed=False)
    area = sum(f.calc_area() for f in bm.faces)
    bm.free()
    return vol / (S ** 3), area / (S ** 2)


def object_details(a):
    bpy.context.view_layer.update()
    res = []
    for n in a["names"]:
        o = find(n)
        if o is None:
            res.append(None)
            continue
        r = info(o)
        r["placement"] = matrix_plane(o.matrix_world)
        pts = [o.matrix_world @ Vector(c) for c in o.bound_box]
        if pts:
            r["bbox"] = [min(p.x for p in pts) / S, min(p.y for p in pts) / S, min(p.z for p in pts) / S,
                         max(p.x for p in pts) / S, max(p.y for p in pts) / S, max(p.z for p in pts) / S]
        va = _mesh_volume(o)
        if va:
            r["volume"], r["area"] = va
        if o.get("nodus_profile"):
            r["profile"] = o["nodus_profile"]
        if o.data is not None and hasattr(o.data, "materials") and len(o.data.materials) and o.data.materials[0]:
            r["material"] = o.data.materials[0].name
        res.append(r)
    return res


_ALIAS = {"Label": "name", "Name": "name", "Placement": "matrix_world"}


def _resolve(o, path):
    """'location', 'data.vertices', 'nodus_x' (custom property) ..."""
    path = _ALIAS.get(path, path)
    cur = o
    for part in path.split("."):
        if hasattr(cur, part):
            cur = getattr(cur, part)
        elif hasattr(cur, "keys") and part in cur.keys():
            cur = cur[part]
        else:
            raise AttributeError(part)
    return cur


def get_props(a):
    o = find(a["name"])
    if o is None:
        raise ValueError("Object '%s' not found" % a["name"])
    res = {}
    for p in a.get("props") or []:
        try:
            v = _resolve(o, p)
            if isinstance(v, Vector) and len(v) == 3:
                v = Vector(v)       # location etc. are positions in m -> mm
            res[p] = to_json(v)
        except AttributeError:
            res[p] = None
    return res


def set_prop(a):
    o = find(a["name"])
    if o is None:
        raise ValueError("Object '%s' not found" % a["name"])
    p = _ALIAS.get(a["prop"], a["prop"])
    v = from_json(a.get("value"))
    head, _, last = p.rpartition(".")
    target = _resolve(o, head) if head else o
    if p == "name":
        o.name = str(v)
    elif hasattr(target, last) and not last.startswith("nodus_"):
        setattr(target, last, v)
    elif a.get("create") or (hasattr(target, "keys") and last in target.keys()):
        target[last] = v if not isinstance(v, Vector) else list(v)
    else:
        raise ValueError("Object '%s' has no property '%s'" % (o.name, p))
    return info(o)


def delete(a):
    n = 0
    for name in a.get("names", []):
        o = find(name)
        if o is not None:
            _remove(o)
            n += 1
    return n


def run_python(a):
    ns = {"bpy": bpy, "scene": scene(), "Vector": Vector, "Matrix": Matrix, "result": None, "SCALE": S}
    for k, v in (a.get("vars") or {}).items():
        ns[k] = from_json(v)
    exec(a["code"], ns)
    return to_json(ns.get("result"))


def selection(a):
    return [info(o) for o in scene().objects if o.select_get()]


def doc_info(a):
    return {"name": scene().name, "label": scene().name, "file": bpy.data.filepath, "objects": len(scene().objects)}


def recompute(a):
    bpy.context.view_layer.update()
    if a.get("fit") and not bpy.app.background:
        for win in bpy.context.window_manager.windows:
            for area in win.screen.areas:
                if area.type == "VIEW_3D":
                    with bpy.context.temp_override(window=win, area=area):
                        bpy.ops.view3d.view_all()
    return len(scene().objects)


def new_doc(a):
    """Empties the Nodus collection (tests, fresh start); other objects are left alone."""
    c = bpy.data.collections.get(COLLECTION)
    if c is not None:
        for o in list(c.objects):
            _remove(o)
    return doc_info(a)


def save_doc(a):
    f = a.get("file") or bpy.data.filepath
    if not f:
        raise ValueError("The file has never been saved: give a file name")
    bpy.ops.wm.save_as_mainfile(filepath=f)
    return doc_info(a)


COMMANDS = {
    "ping": lambda a: {"bridge": VERSION, "blender": bpy.app.version_string, "gui": not bpy.app.background, "doc": doc_info(a), "scale": S},
    "doc.info": doc_info,
    "doc.new": new_doc,
    "doc.save": save_doc,
    "doc.recompute": recompute,
    "beam": lambda a: member(a, "Beam"),
    "column": lambda a: member(a, "Column"),
    "plate": plate,
    "solid": solid,
    "boolean": boolean,
    "list": list_objects,
    "details": object_details,
    "props.get": get_props,
    "props.set": set_prop,
    "delete": delete,
    "exists": lambda a: [find(n) is not None for n in a.get("names", [])],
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
        _log("Nodus bridge: " + traceback.format_exc())
        return {"id": rid, "ok": False, "error": "%s: %s" % (type(e).__name__, e)}


def _log(text):
    path = os.environ.get("NODUS_BRIDGE_LOG")
    if path:
        with open(path, "a") as f:
            f.write(text + "\n")


# ---------------------------------------------------------------- server

class Server(object):
    def __init__(self, port=None, gui=None):
        self.port = port or default_port()
        self.gui = (not bpy.app.background) if gui is None else gui
        self.sock = None
        self.running = False
        self.jobs = queue.Queue()

    def start(self):
        s = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        s.bind(("127.0.0.1", self.port))
        s.listen(4)
        self.sock = s
        self.running = True
        if self.gui:
            threading.Thread(target=self._accept_loop, daemon=True).start()
            bpy.app.timers.register(self._pump, first_interval=0.02, persistent=True)
        print("Nodus bridge %s listening on 127.0.0.1:%d" % (VERSION, self.port))

    def stop(self):
        self.running = False
        try:
            if bpy.app.timers.is_registered(self._pump):
                bpy.app.timers.unregister(self._pump)
        except Exception:
            pass
        try:
            self.sock.close()
        except Exception:
            pass
        print("Nodus bridge stopped")

    def _accept_loop(self):
        while self.running:
            try:
                conn, _ = self.sock.accept()
            except OSError:
                break
            threading.Thread(target=self._client, args=(conn, self._dispatch_main), daemon=True).start()

    def _dispatch_main(self, line):
        box, ev = {}, threading.Event()
        self.jobs.put((line, box, ev))
        ev.wait()
        return box["r"]

    def _pump(self):
        if not self.running:
            return None
        try:
            while True:
                line, box, ev = self.jobs.get_nowait()
                try:
                    box["r"] = handle(line)
                finally:
                    ev.set()
        except queue.Empty:
            pass
        return 0.02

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
                f.write((json.dumps(dispatch(line)) + "\n").encode("utf-8"))
                f.flush()
        except Exception:
            _log("Nodus bridge: connection error\n" + traceback.format_exc())
        finally:
            try:
                f.close()
                conn.close()
            except Exception:
                pass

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
    global _server
    if _server is not None and _server.running:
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
