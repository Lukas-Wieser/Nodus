# Copyright (c) 2026 Lukas Wieser
# SPDX-License-Identifier: MPL-2.0
#
# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.

# ParametrusBridge – connects Parametrus to this FreeCAD (see parametrus_bridge.py).

import FreeCAD

# File > Export: FreeCAD's IFC export plus Parametrus' base quantities, without hidden helper objects (parametrus_bridge.export)
FreeCAD.addExportType("IFC with Parametrus quantities (*.ifc)", "parametrus_bridge")
