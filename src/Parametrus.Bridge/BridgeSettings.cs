// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.Text.Json.Nodes;

namespace Parametrus.Bridge
{
    /// <summary>Bridge options of the user (AppData/Parametrus/bridge.json).</summary>
    public static class BridgeSettings
    {
        private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Parametrus", "bridge.json");
        private static bool? _share;

        /// <summary>
        /// Identical members (same section, length and attributes) share one geometry: App::Link to a hidden master in
        /// FreeCAD, shared mesh data in Blender. Much faster for big graphs; off = every member is its own object.
        /// </summary>
        public static bool ShareIdentical
        {
            get
            {
                if (_share == null)
                {
                    try { _share = File.Exists(FilePath) && JsonNode.Parse(File.ReadAllText(FilePath))?["shareIdentical"] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : true; }
                    catch { _share = true; }
                }
                return _share.Value;
            }
            set
            {
                _share = value;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    var o = (File.Exists(FilePath) ? JsonNode.Parse(File.ReadAllText(FilePath)) as JsonObject : null) ?? new JsonObject();
                    o["shareIdentical"] = value;
                    File.WriteAllText(FilePath, o.ToJsonString());
                }
                catch { }
            }
        }

        /// <summary>Menu command text + action for the host menus.</summary>
        public static string ToggleShare(string app, string how)
        {
            ShareIdentical = !ShareIdentical;
            return ShareIdentical
                ? $"Identical members are now shared ({how}). Applies to objects created or updated from now on (Recompute = F5)."
                : $"Every member is now its own {app} object. Applies to objects created or updated from now on (Recompute = F5).";
        }
    }
}
