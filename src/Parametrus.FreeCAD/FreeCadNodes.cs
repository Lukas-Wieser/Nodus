// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Parametrus.Bridge;
using Parametrus.Core.Graph;

namespace Parametrus.FreeCAD
{
    // FreeCAD nodes. The logic is shared with the other bridge hosts (Parametrus.Bridge/BridgeNodes.cs);
    // here only ids, names and descriptions. Ids are stored in .prmtrs files: keep them stable.

    // Beam, Column, Poly Beam, Plate and the position pickers have the same ports and give the same part as the
    // Tekla nodes (Parametrus.Core.Hosting.HostNodes): a .prmtrs file from any host gives the same result here.

    [Node("freecad.bim.beam", "Beam", "FreeCAD", "BIM", Description = "Creates/updates a beam between two points (same inputs and placement as in every Parametrus host).", Keywords = "part steel profile member create")]
    public sealed class FcBeamNode : BridgeBeamNode<FcObject, FreeCadBinding> { }

    [Node("freecad.bim.beamfromline", "Beam From Line", "FreeCAD", "BIM", Description = "Creates/updates a beam along a line, with bundled 'Part Attributes' and 'Position Settings'. Profile overrides the profile of the attributes.", Keywords = "part beam line curve attributes position create")]
    public sealed class FcBeamFromLineNode : BridgeBeamFromLineNode<FcObject, FreeCadBinding> { }

    [Node("freecad.part.attributes", "Part Attributes", "FreeCAD", "Position", Description = "Bundles name, profile, material, finish, class, phase and user attributes into one value for 'Beam From Line'.", Keywords = "attributes properties bundle name profile material class phase uda")]
    public sealed class FcPartAttributesNode : BridgePartAttributesNode { }

    [Node("freecad.part.positionsettings", "Position Settings", "FreeCAD", "Position", Description = "Bundles position plane, rotation, depth and offsets into one value for 'Beam From Line'.", Keywords = "position plane rotation depth offset bundle")]
    public sealed class FcPositionSettingsNode : BridgePositionSettingsNode { }

    [Node("freecad.bim.column", "Column", "FreeCAD", "BIM", Description = "Creates/updates a column from a base point and height.", Keywords = "part steel post vertical create")]
    public sealed class FcColumnNode : BridgeColumnNode<FcObject, FreeCadBinding> { }

    [Node("freecad.bim.polybeam", "Poly Beam", "FreeCAD", "BIM", Description = "Creates/updates a polybeam through points (mitred corners, optional arcs).", Keywords = "part bent polyline create")]
    public sealed class FcPolyBeamNode : BridgePolyBeamNode<FcObject, FreeCadBinding> { }

    [Node("freecad.bim.plate", "Contour Plate", "FreeCAD", "BIM", Description = "Creates/updates a plate from a closed outline; thickness from the profile (PL20).", Keywords = "part plate sheet polygon slab create")]
    public sealed class FcPlateNode : BridgePlateNode<FcObject, FreeCadBinding> { }

    [Node("freecad.preset.plane", "Position Plane", "FreeCAD", "Position", Description = "On plane position of a part: Left, Middle, Right. Connect to 'Position Plane'.", Keywords = "position plane left middle right on plane")]
    public sealed class FcPlanePreset : BridgePlanePreset { }

    [Node("freecad.preset.rotation", "Rotation", "FreeCAD", "Position", Description = "Rotation of a part: Front, Top, Back, Below. Connect to 'Rotation'.", Keywords = "position rotation front top back below")]
    public sealed class FcRotationPreset : BridgeRotationPreset { }

    [Node("freecad.preset.depth", "Position Depth", "FreeCAD", "Position", Description = "At depth position of a part: Middle, Front, Behind. Connect to 'Position Depth'.", Keywords = "position depth middle front behind at depth")]
    public sealed class FcDepthPreset : BridgeDepthPreset { }

    [Node("freecad.preset.class", "Class", "FreeCAD", "Position", Description = "Part class (colour of the part). Connect to 'Class'.", Keywords = "class color colour number")]
    public sealed class FcClassPreset : BridgeClassPreset { }

    [Node("freecad.preset.position", "Part Position", "FreeCAD", "Position", Description = "Plane, rotation and depth with offsets in one node. The outputs go to the matching inputs of Beam, Column, Poly Beam.", Keywords = "position plane rotation depth offset placement")]
    public sealed class FcPartPositionNode : BridgePartPositionNode { }

    [Node("freecad.part.box", "Box", "FreeCAD", "Part", Description = "Creates/updates a box; the plane is its corner and orientation.", Keywords = "cuboid block solid primitive")]
    public sealed class FcBoxNode : BridgeBoxNode<FcObject, FreeCadBinding> { }

    [Node("freecad.part.cylinder", "Cylinder", "FreeCAD", "Part", Description = "Creates/updates a cylinder standing on the plane.", Keywords = "round rod tube solid primitive")]
    public sealed class FcCylinderNode : BridgeCylinderNode<FcObject, FreeCadBinding> { }

    [Node("freecad.part.sphere", "Sphere", "FreeCAD", "Part", Description = "Creates/updates a sphere.", Keywords = "ball solid primitive")]
    public sealed class FcSphereNode : BridgeSphereNode<FcObject, FreeCadBinding> { }

    [Node("freecad.part.extrude", "Extrude", "FreeCAD", "Part", Description = "Creates/updates a solid by extruding a closed planar outline along a vector.", Keywords = "extrusion prism pad solid")]
    public sealed class FcExtrudeNode : BridgeExtrudeNode<FcObject, FreeCadBinding> { }

    [Node("freecad.part.polyline", "Polyline", "FreeCAD", "Part", Description = "Creates/updates a wire through points (e.g. axes, reference lines).", Keywords = "wire line curve axis")]
    public sealed class FcPolylineNode : BridgePolylineNode<FcObject, FreeCadBinding> { }

    [Node("freecad.model.cutplane", "Cut Plane", "FreeCAD", "Modify", Description = "Cuts a BIM part with a plane (removes the side the plane normal points to), as Tekla's Cut Plane: a hidden half-space in the part's Subtractions. A shared part becomes a part of its own.", Keywords = "cut trim plane fitting end")]
    public sealed class FcCutPlaneNode : BridgeBakeNode<FcObject, FreeCadBinding>
    {
        protected override string Command => "cutplane";
        protected override void DefineInputs()
        {
            AddInput<FcObject>("Part", "P", "Part to cut");
            AddInput<Parametrus.Core.Geometry.Plane3>("Plane", "Pl", "Cutting plane");
        }
        protected override System.Text.Json.Nodes.JsonObject BuildArgs(SolveAccess da)
        {
            var part = da.Get<FcObject>(0) ?? throw new SkipIterationException("No part.");
            var pl = da.Get<Parametrus.Core.Geometry.Plane3>(1);
            return new System.Text.Json.Nodes.JsonObject { ["target"] = part.Key, ["point"] = Parametrus.Bridge.BridgeJson.J(pl.Origin), ["normal"] = Parametrus.Bridge.BridgeJson.J(pl.ZAxis), ["share"] = false };
        }
    }

    [Node("freecad.part.boolean", "Boolean", "FreeCAD", "Part", Description = "Cut, fuse or intersect two FreeCAD objects (parametric Part feature; the inputs are hidden).", Keywords = "difference union intersection subtract cut hole")]
    public sealed class FcBooleanNode : BridgeBooleanNode<FcObject, FreeCadBinding> { }

    [Node("freecad.doc.info", "Document", "FreeCAD", "Document", Description = "Connection state and the active FreeCAD document. Connect a Button to Refresh to re-read.", Keywords = "connection status file model info version")]
    public sealed class FcDocumentNode : BridgeDocumentNode<FcObject, FreeCadBinding> { }

    [Node("freecad.model.objects", "Objects", "FreeCAD", "Query", Description = "Objects of the active document filtered by type (TypeId such as Part::Box or IFC type such as Beam, wildcards allowed) and label.", Keywords = "filter find list by type select query")]
    public sealed class FcObjectsNode : BridgeObjectsNode<FcObject, FreeCadBinding> { }

    [Node("freecad.model.selected", "Selected Objects", "FreeCAD", "Query", Description = "Objects currently selected in FreeCAD. Connect a Button to Refresh to re-read.", Keywords = "selection get pick current")]
    public sealed class FcSelectedNode : BridgeSelectedNode<FcObject, FreeCadBinding> { }

    [Node("freecad.model.info", "Object Info", "FreeCAD", "Query", Description = "Name, label, type, placement, bounding box, volume and BIM data of FreeCAD objects.", Keywords = "properties placement bounding box volume length profile material")]
    public sealed class FcObjectInfoNode : BridgeObjectInfoNode<FcObject, FreeCadBinding> { }

    [Node("freecad.model.getprop", "Get Property", "FreeCAD", "Query", Description = "Reads a property of FreeCAD objects (Label, Height, Placement, Length, user attributes, ...). Same ports as Tekla's Get User Attribute.", Keywords = "attribute read value parameter")]
    public sealed class FcGetPropertyNode : BridgeGetPropertyNode<FcObject, FreeCadBinding> { }

    [Node("freecad.model.setprop", "Set Property", "FreeCAD", "Modify", Description = "Writes a property of FreeCAD objects when Run is true. Missing properties are created (type from the value, group 'Parametrus'). Same ports as Tekla's Set User Attribute.", Keywords = "attribute write value parameter user field")]
    public sealed class FcSetPropertyNode : BridgeSetPropertyNode<FcObject, FreeCadBinding> { }

    [Node("freecad.model.delete", "Delete Objects", "FreeCAD", "Modify", Description = "Deletes the given FreeCAD objects when Run is true (use a Button).", Keywords = "remove erase")]
    public sealed class FcDeleteNode : BridgeDeleteNode<FcObject, FreeCadBinding> { }

    [Node("freecad.model.python", "FreeCAD Python", "FreeCAD", "Script", Description = "Runs Python code inside FreeCAD. Inputs x and y are available as variables (also doc, App, Part); assign the output to 'result'.", Keywords = "script code macro exec evaluate")]
    public sealed class FcPythonNode : BridgePythonNode<FcObject, FreeCadBinding> { }

    [Node("freecad.doc.recompute", "Recompute", "FreeCAD", "Document", Description = "Recomputes the active document; Fit also zooms the 3D view to all objects.", Keywords = "update refresh regenerate fit view")]
    public sealed class FcRecomputeNode : BridgeRecomputeNode<FcObject, FreeCadBinding> { }

    [Node("freecad.doc.save", "Save Document", "FreeCAD", "Document", Description = "Saves the active FreeCAD document (to File, if given) when Run is true.", Keywords = "store write fcstd file")]
    public sealed class FcSaveNode : BridgeSaveNode<FcObject, FreeCadBinding> { }
}
