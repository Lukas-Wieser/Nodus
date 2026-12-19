# Copyright (c) 2026 Lukas Wieser
# SPDX-License-Identifier: MPL-2.0
#
# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.

# Parametrus bridge – Blender addon that lets Parametrus control this Blender over a local socket (127.0.0.1).
# Install: Edit > Preferences > Add-ons > Install... (zip of this folder) or copy the folder into
# <Blender config>/scripts/addons and enable "Parametrus Bridge". The bridge starts when the addon is enabled.

bl_info = {
    "name": "Parametrus Bridge",
    "author": "Parametrus",
    "version": (0, 2, 0),
    "blender": (3, 6, 0),
    "location": "Starts automatically; View3D > Sidebar > Parametrus",
    "description": "Connects Parametrus (visual programming) to Blender over 127.0.0.1",
    "category": "Interface",
}

import bpy

from . import bridge


def _prefs():
    try:
        return bpy.context.preferences.addons[__name__].preferences
    except Exception:
        return None


class ParametrusBridgePreferences(bpy.types.AddonPreferences):
    bl_idname = __name__

    port: bpy.props.IntProperty(name="Port", default=bridge.DEFAULT_PORT, min=1024, max=65535)
    autostart: bpy.props.BoolProperty(name="Start with Blender", default=True)

    def draw(self, context):
        row = self.layout.row()
        row.prop(self, "port")
        row.prop(self, "autostart")
        self.layout.label(text="Running" if bridge.is_running() else "Stopped")


class PARAMETRUS_OT_start(bpy.types.Operator):
    bl_idname = "parametrus.bridge_start"
    bl_label = "Start Parametrus bridge"

    def execute(self, context):
        p = _prefs()
        bridge.start(p.port if p else None)
        return {"FINISHED"}


class PARAMETRUS_OT_stop(bpy.types.Operator):
    bl_idname = "parametrus.bridge_stop"
    bl_label = "Stop Parametrus bridge"

    def execute(self, context):
        bridge.stop()
        return {"FINISHED"}


class PARAMETRUS_PT_panel(bpy.types.Panel):
    bl_label = "Parametrus"
    bl_space_type = "VIEW_3D"
    bl_region_type = "UI"
    bl_category = "Parametrus"

    def draw(self, context):
        col = self.layout.column()
        if bridge.is_running():
            col.label(text="Bridge on port %d" % bridge._server.port, icon="LINKED")
            col.operator("parametrus.bridge_stop")
        else:
            col.label(text="Bridge stopped", icon="UNLINKED")
            col.operator("parametrus.bridge_start")


_classes = (ParametrusBridgePreferences, PARAMETRUS_OT_start, PARAMETRUS_OT_stop, PARAMETRUS_PT_panel)


def _autostart():
    p = _prefs()
    if p is None or p.autostart:
        try:
            bridge.start(p.port if p else None)
        except OSError as e:
            print("Parametrus bridge could not start: %s" % e)
    return None


def register():
    for c in _classes:
        bpy.utils.register_class(c)
    if not bpy.app.background:
        bpy.app.timers.register(_autostart, first_interval=0.5)


def unregister():
    bridge.stop()
    for c in reversed(_classes):
        bpy.utils.unregister_class(c)
