// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.


using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Parametrus.Core.Graph;
using Parametrus.Core.Nodes;

namespace Parametrus.Editor.Avalonia
{
    /// <summary>
    /// Sample data for the XAML designer (Visual Studio / Rider preview). Only used when a window is created without its
    /// real data, i.e. by the designer's parameterless constructors.
    /// </summary>
    public static class DesignData
    {
        public static IReadOnlyList<HostOption> Hosts { get; } = new[]
        {
            new HostOption { Id = "tekla", Title = "Tekla Structures", Description = "Parts, bolts, welds, components and drawings in the open Tekla model." },
            new HostOption { Id = "freecad", Title = "FreeCAD", Description = "BIM beams, columns and plates, Part solids – via the ParametrusBridge addon (installed and updated by Parametrus)." },
            new HostOption { Id = "blender", Title = "Blender", Unavailable = "Example of a host that cannot be used here." },
        };

        private static bool _libraries;

        /// <summary>Standard node libraries, so that the ribbon shows real nodes in the designer.</summary>
        public static void EnsureLibraries()
        {
            if (_libraries || !Design.IsDesignMode) return;
            _libraries = true;
            try
            {
                NodeRegistry.Register(typeof(Node).Assembly);
                NodeRegistry.Register(typeof(Parametrus.Nodes.Standard.AddNode).Assembly);
                NodeRegistry.Register(typeof(Parametrus.Scripting.ScriptNode).Assembly);
            }
            catch { }
        }

        /// <summary>Output of a standard node (Add.Result), for the node suggestion preview.</summary>
        public static Port SampleOutput()
        {
            EnsureLibraries();
            try { return NodeRegistry.Create("std.math.add").Outputs.FirstOrDefault(); }
            catch { return null; }
        }

        /// <summary>Sample custom node for the properties dialog.</summary>
        public static ComponentDefinition Component() => new ComponentDefinition
        {
            Name = "Stair stringer", Category = "Custom", Subcategory = "Stairs", Symbol = "⊥",
            Description = "Example custom node shown by the designer.",
            Graph = Parametrus.Core.Serialization.GraphSerializer.Serialize(new NodeGraph()),
        };
    }
}
