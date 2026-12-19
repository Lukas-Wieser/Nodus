# Copyright (c) 2026 Lukas Wieser
# SPDX-License-Identifier: MPL-2.0
#
# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.

# IFC attributes of baked parts, shared by the FreeCAD and the Blender bridge
# (freecad/ParametrusBridge/parametrus_ifc.py and blender/parametrus_bridge/ifc.py are identical copies; a test checks this).
#
# Pure Python, no host imports. Input in Parametrus units (mm, mm², mm³), output in SI units (m, m², m³, kg),
# which is what FreeCAD's IFC exporter writes as project units (metre) and what IFC viewers expect.
#
# Property sets, oriented on the report attributes of Tekla (PROFILE, MATERIAL, LENGTH, WEIGHT, AREA, CLASS, ...):
#   Pset_<Type>Common        Reference (= profile), LoadBearing
#   Parametrus Common             Name, Profile, Material, Class, Finish, Phase, PartPrefix, AssemblyPrefix, user attributes
#   Parametrus Quantity           Length, Width/Height (section), CrossSectionArea, OuterSurfaceArea, GrossSurfaceArea,
#                            Volume, Weight, Density
# QUANTITY_SETS maps "Parametrus Quantity" to the standard Qto_<Type>BaseQuantities (written by the Parametrus IFC export).

import math
import uuid

# kg/m³ by material grade (first match of the prefixes, upper case). Default: steel.
DENSITIES = [
    (("1.4", "X2CR", "X5CR", "V2A", "V4A"), 7900.0),      # stainless steel
    (("EN AW", "AW-", "AL", "ALU"), 2700.0),             # aluminium
    (("GL", "GT", "KVH", "BSH", "BSP", "CLT", "TIMBER", "HOLZ"), 450.0),
    (("C", "LC"), 2500.0),                                # concrete C25/30, LC20/22 (only with "/", see density)
    (("S", "ST", "P", "B500", "STEEL", "STAHL"), 7850.0),
]
STEEL = 7850.0

COMMON_PSETS = {"Beam": "Pset_BeamCommon", "Column": "Pset_ColumnCommon", "Member": "Pset_MemberCommon",
                "Plate": "Pset_PlateCommon"}

# Parametrus Quantity name -> (Qto name, IFC quantity entity) per IFC type
_MEMBER_QTO = [("Length", "Length", "IfcQuantityLength"), ("CrossSectionArea", "CrossSectionArea", "IfcQuantityArea"),
               ("OuterSurfaceArea", "OuterSurfaceArea", "IfcQuantityArea"),
               ("GrossSurfaceArea", "GrossSurfaceArea", "IfcQuantityArea"),
               ("Volume", "GrossVolume", "IfcQuantityVolume"), ("Volume", "NetVolume", "IfcQuantityVolume"),
               ("Weight", "GrossWeight", "IfcQuantityWeight"), ("Weight", "NetWeight", "IfcQuantityWeight")]
_PLATE_QTO = [("Thickness", "Width", "IfcQuantityLength"), ("Perimeter", "Perimeter", "IfcQuantityLength"),
              ("PlateArea", "GrossArea", "IfcQuantityArea"), ("PlateArea", "NetArea", "IfcQuantityArea"),
              ("Volume", "GrossVolume", "IfcQuantityVolume"), ("Volume", "NetVolume", "IfcQuantityVolume"),
              ("Weight", "GrossWeight", "IfcQuantityWeight"), ("Weight", "NetWeight", "IfcQuantityWeight")]
QUANTITY_SETS = {"Beam": ("Qto_BeamBaseQuantities", _MEMBER_QTO), "Column": ("Qto_ColumnBaseQuantities", _MEMBER_QTO),
                 "Member": ("Qto_MemberBaseQuantities", _MEMBER_QTO), "Plate": ("Qto_PlateBaseQuantities", _PLATE_QTO)}

# Part attributes of the Parametrus part nodes (BridgeNodes.cs) -> names in "Parametrus Common"
_COMMON_KEYS = {"PartName": "Name", "Class": "Class", "Finish": "Finish", "Phase": "Phase",
                "PartPrefix": "PartPrefix", "AssemblyPrefix": "AssemblyPrefix"}


def density(material):
    m = (material or "").strip().upper()
    if not m:
        return STEEL
    for prefixes, rho in DENSITIES:
        for p in prefixes:
            if m.startswith(p):
                if p in ("C", "LC") and "/" not in m:
                    continue                                  # C24 is timber/sheet, C25/30 is concrete
                return rho
    return STEEL


def loop_area(loop):
    """Signed-free area of a closed 2D polygon (shoelace)."""
    n = len(loop)
    s = 0.0
    for i in range(n):
        x1, y1 = loop[i][0], loop[i][1]
        x2, y2 = loop[(i + 1) % n][0], loop[(i + 1) % n][1]
        s += x1 * y2 - x2 * y1
    return abs(s) / 2.0


def loop_length(loop):
    n = len(loop)
    return sum(math.hypot(loop[(i + 1) % n][0] - loop[i][0], loop[(i + 1) % n][1] - loop[i][1]) for i in range(n))


def polygon_area_3d(pts):
    """Area of a planar 3D polygon (Newell)."""
    nx = ny = nz = 0.0
    n = len(pts)
    for i in range(n):
        x1, y1, z1 = pts[i]
        x2, y2, z2 = pts[(i + 1) % n]
        nx += (y1 - y2) * (z1 + z2)
        ny += (z1 - z2) * (x1 + x2)
        nz += (x1 - x2) * (y1 + y2)
    return math.sqrt(nx * nx + ny * ny + nz * nz) / 2.0


def polygon_length_3d(pts, closed=True):
    n = len(pts)
    m = n if closed else n - 1
    return sum(math.sqrt(sum((pts[(i + 1) % n][k] - pts[i][k]) ** 2 for k in range(3))) for i in range(m))


def section_values(outer, inner=None, area=None):
    """Area, outer and inner perimeter, width, height (mm) of a section given by its loops. area: table value
    (with root radii, as in the producer tables) instead of the modelled polygon."""
    if area is None:
        area = loop_area(outer) - (loop_area(inner) if inner else 0.0)
    xs = [p[0] for p in outer]
    ys = [p[1] for p in outer]
    return dict(area=area, outer_perimeter=loop_length(outer), inner_perimeter=loop_length(inner) if inner else 0.0,
                width=max(xs) - min(xs), height=max(ys) - min(ys))


def member_quantities(section, length, material, surface=None):
    """Quantities of a beam/column/poly beam (mm in, SI out): prism of section area x length (as Tekla's WEIGHT).
    surface (mm², poly beams with mitres) overrides the prism's gross surface."""
    a = section["area"]
    vol = a * length
    outer = section["outer_perimeter"] * length
    gross = (section["outer_perimeter"] + section["inner_perimeter"]) * length + 2 * a
    if surface is not None:
        outer = max(0.0, min(outer, surface - section["inner_perimeter"] * length - 2 * a))
        gross = surface
    rho = density(material)
    return {
        "Length": ("IfcLengthMeasure", length / 1000.0),
        "Height": ("IfcLengthMeasure", section["height"] / 1000.0),
        "Width": ("IfcLengthMeasure", section["width"] / 1000.0),
        "CrossSectionArea": ("IfcAreaMeasure", a / 1e6),
        "OuterSurfaceArea": ("IfcAreaMeasure", outer / 1e6),
        "GrossSurfaceArea": ("IfcAreaMeasure", gross / 1e6),
        "Volume": ("IfcVolumeMeasure", vol / 1e9),
        "Density": ("IfcMassDensityMeasure", rho),
        "Weight": ("IfcMassMeasure", vol / 1e9 * rho),
    }


def plate_quantities(outline, thickness, material):
    """Quantities of a contour plate: outline = 3D points of one face (mm), thickness in mm."""
    a = polygon_area_3d(outline)
    p = polygon_length_3d(outline)
    vol = a * thickness
    rho = density(material)
    return {
        "Thickness": ("IfcPositiveLengthMeasure", thickness / 1000.0),
        "Perimeter": ("IfcLengthMeasure", p / 1000.0),
        "PlateArea": ("IfcAreaMeasure", a / 1e6),
        "GrossSurfaceArea": ("IfcAreaMeasure", (2 * a + p * thickness) / 1e6),
        "Volume": ("IfcVolumeMeasure", vol / 1e9),
        "Density": ("IfcMassDensityMeasure", rho),
        "Weight": ("IfcMassMeasure", vol / 1e9 * rho),
    }


def psets(ifc_type, profile, material, quantities, props=None):
    """{pset name: {property: (IFC value type, value)}} for one part."""
    props = props or {}
    common = {"Profile": ("IfcLabel", profile or ""), "Material": ("IfcLabel", material or "")}
    for k, v in props.items():
        if v is None or str(v) == "":
            continue
        common[_COMMON_KEYS.get(k, k)] = ("IfcLabel", str(v))
    if "Name" not in common:
        common["Name"] = ("IfcLabel", ifc_type.upper())
    r = {}
    std = COMMON_PSETS.get(ifc_type)
    if std:
        r[std] = {"Reference": ("IfcIdentifier", profile or ""), "LoadBearing": ("IfcBoolean", True)}
    r["Parametrus Common"] = common
    r["Parametrus Quantity"] = dict(quantities)
    return r


def plain(sets):
    """Same sets without the IFC value types (for hosts that store plain values, e.g. Blender custom properties)."""
    return {p: {k: v[1] for k, v in vals.items()} for p, vals in sets.items()}


_GUID_CHARS = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz_$"


def new_guid():
    """New IFC GlobalId (22 characters, base 64 of a random UUID), stays with the part across re-bakes."""
    n = uuid.uuid4().int
    s = ""
    for _ in range(22):
        s = _GUID_CHARS[n % 64] + s
        n //= 64
    return s
