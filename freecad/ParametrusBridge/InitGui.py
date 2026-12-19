# Copyright (c) 2026 Lukas Wieser
# SPDX-License-Identifier: MPL-2.0
#
# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at https://mozilla.org/MPL/2.0/.

# ParametrusBridge GUI start-up: starts the bridge automatically (parameter
# User parameter:BaseApp/Preferences/Mod/ParametrusBridge/Autostart, default on; Port, default 47800) and adds the commands
# "Parametrus_StartBridge" / "Parametrus_StopBridge" (Tools > Customize to put them on a toolbar). Code: parametrus_bridge_gui.py

import parametrus_bridge_gui  # noqa: F401
