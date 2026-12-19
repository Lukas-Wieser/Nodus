# Copyright (c) 2026 Lukas Wieser
# SPDX-License-Identifier: MPL-2.0
#
# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.

# GUI part of the ParametrusBridge addon (imported by InitGui.py; a real module so its functions survive FreeCAD's InitGui exec).

import FreeCAD
import FreeCADGui


def _params():
    return FreeCAD.ParamGet("User parameter:BaseApp/Preferences/Mod/ParametrusBridge")


class _StartBridge:
    def GetResources(self):
        return {"MenuText": "Start Parametrus bridge", "ToolTip": "Lets Parametrus control this FreeCAD (127.0.0.1)"}

    def Activated(self):
        import parametrus_bridge
        parametrus_bridge.start(_params().GetInt("Port", 0) or None)

    def IsActive(self):
        import parametrus_bridge
        return not parametrus_bridge.is_running()


class _StopBridge:
    def GetResources(self):
        return {"MenuText": "Stop Parametrus bridge", "ToolTip": "Stops the connection to Parametrus"}

    def Activated(self):
        import parametrus_bridge
        parametrus_bridge.stop()

    def IsActive(self):
        import parametrus_bridge
        return parametrus_bridge.is_running()


FreeCADGui.addCommand("Parametrus_StartBridge", _StartBridge())
FreeCADGui.addCommand("Parametrus_StopBridge", _StopBridge())


def _autostart():
    try:
        if _params().GetBool("Autostart", True):
            import parametrus_bridge
            parametrus_bridge.start(_params().GetInt("Port", 0) or None)
    except Exception as e:
        FreeCAD.Console.PrintWarning("Parametrus bridge could not start: %s\n" % e)
    _new_document()


def _new_document():
    """Started from Parametrus (PARAMETRUS_NEW_DOCUMENT=1): open an empty document so the first run has a place to draw."""
    import os
    try:
        if os.environ.pop("PARAMETRUS_NEW_DOCUMENT", "") == "1" and FreeCAD.ActiveDocument is None:
            FreeCAD.newDocument("Unnamed")
    except Exception as e:
        FreeCAD.Console.PrintWarning("Parametrus bridge: no new document: %s\n" % e)


try:
    from PySide import QtCore
    QtCore.QTimer.singleShot(1500, _autostart)
except Exception as e:
    FreeCAD.Console.PrintWarning("Parametrus bridge: %s\n" % e)
