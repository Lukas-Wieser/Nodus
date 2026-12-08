// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using Nodus.Core.Graph;

namespace Nodus.Core.Hosting
{
    /// <summary>On plane position of a part (same names and values as the Tekla API).</summary>
    public enum PartPlane { MIDDLE = 0, LEFT = 1, RIGHT = 2 }

    /// <summary>Rotation of a part around its axis in 90° steps (same names and values as the Tekla API).</summary>
    public enum PartRotation { FRONT = 0, TOP = 1, BACK = 2, BELOW = 3 }

    /// <summary>At depth position of a part (same names and values as the Tekla API).</summary>
    public enum PartDepth { MIDDLE = 0, FRONT = 1, BEHIND = 2 }

    /// <summary>Value type of a user attribute / property read by 'Get User Attribute' (every host).</summary>
    public enum PropertyKind { Text, Number, Integer }

    /// <summary>
    /// Nodes that exist in every host program with the same ports (same order, names, defaults) and the same result,
    /// e.g. Beam: tekla.model.beam / freecad.bim.beam / blender.struct.beam. A file saved with one host loads in the
    /// others: a node id that is not registered is replaced by the registered id of the same group.
    /// </summary>
    public static class HostNodes
    {
        private static readonly List<string[]> Groups = new List<string[]>
        {
            new[] { "tekla.model.beam", "freecad.bim.beam", "blender.struct.beam" },
            new[] { "tekla.model.column", "freecad.bim.column", "blender.struct.column" },
            new[] { "tekla.model.polybeam", "freecad.bim.polybeam", "blender.struct.polybeam" },
            new[] { "tekla.model.contourplate", "freecad.bim.plate", "blender.struct.plate" },
            new[] { "tekla.preset.plane", "freecad.preset.plane", "blender.preset.plane" },
            new[] { "tekla.preset.rotation", "freecad.preset.rotation", "blender.preset.rotation" },
            new[] { "tekla.preset.depth", "freecad.preset.depth", "blender.preset.depth" },
            new[] { "tekla.preset.position", "freecad.preset.position", "blender.preset.position" },
            new[] { "tekla.preset.class", "freecad.preset.class", "blender.preset.class" },
            new[] { "tekla.model.beamfromline", "freecad.bim.beamfromline", "blender.struct.beamfromline" },
            new[] { "tekla.part.attributes", "freecad.part.attributes", "blender.part.attributes" },
            new[] { "tekla.part.positionsettings", "freecad.part.positionsettings", "blender.part.positionsettings" },
            new[] { "tekla.model.getuda", "freecad.model.getprop", "blender.object.getprop" },
            new[] { "tekla.model.setuda", "freecad.model.setprop", "blender.object.setprop" },
            new[] { "tekla.model.facebolts", "freecad.aet.bolts" },
            new[] { "tekla.model.cutplane", "freecad.model.cutplane" },
        };

        /// <summary>All ids that mean the same node as <paramref name="id"/> (including itself), or just the id.</summary>
        public static IReadOnlyList<string> Equivalents(string id) =>
            Groups.FirstOrDefault(g => g.Contains(id, StringComparer.OrdinalIgnoreCase)) ?? new[] { id };

        /// <summary>The registered id for <paramref name="id"/>: itself if registered, else a registered equivalent, else itself.</summary>
        public static string Resolve(string id)
        {
            if (id == null) return null;
            var all = Equivalents(id);
            if (all.Count == 1) return id;
            // the node of the running host first (several host libraries can be loaded, e.g. in tests)
            var prefix = Host.Current?.NodeIdPrefix ?? "-";
            var own = all.FirstOrDefault(e => e.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && NodeRegistry.Find(e) != null);
            if (own != null) return own;
            if (NodeRegistry.Find(id) != null) return id;
            return all.FirstOrDefault(e => NodeRegistry.Find(e) != null) ?? id;
        }

        /// <summary>All groups of equivalent node ids (for tests and tools).</summary>
        public static IReadOnlyList<IReadOnlyList<string>> AllGroups => Groups.Cast<IReadOnlyList<string>>().ToList();

        /// <summary>Registers an extra group (for plugins).</summary>
        public static void AddGroup(params string[] ids) { if (ids != null && ids.Length > 1) Groups.Add(ids); }

        /// <summary>Default colour (R, G, B) of a Tekla class number, used by the other hosts for 'Class'.</summary>
        public static int[] ClassColor(string cls)
        {
            int.TryParse((cls ?? "").Trim(), out var c);
            switch (c)
            {
                case 1: return new[] { 160, 160, 160 };
                case 2: return new[] { 220, 40, 40 };
                case 3: return new[] { 40, 180, 60 };
                case 4: return new[] { 40, 80, 220 };
                case 5: return new[] { 40, 200, 200 };
                case 6: return new[] { 230, 210, 40 };
                case 7: return new[] { 210, 50, 210 };
                case 8: return new[] { 140, 90, 40 };
                case 9: return new[] { 20, 110, 40 };
                case 10: return new[] { 20, 40, 130 };
                case 11: return new[] { 60, 130, 60 };
                case 12: return new[] { 240, 140, 30 };
                case 13: return new[] { 200, 200, 200 };
                case 14: return new[] { 90, 90, 90 };
                default: return null;
            }
        }
    }
}
