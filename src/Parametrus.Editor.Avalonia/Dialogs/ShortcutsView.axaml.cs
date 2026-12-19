// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.


using System.Collections.Generic;
using Avalonia.Controls;

namespace Parametrus.Editor.Avalonia
{
    public sealed class Shortcut
    {
        public Shortcut(string key, string what) { Key = key; What = what; }
        public string Key { get; }
        public string What { get; }
    }

    /// <summary>Help &gt; Shortcuts (shown in a <see cref="Dialogs.Dialog"/>).</summary>
    public partial class ShortcutsView : UserControl
    {
        public static IReadOnlyList<Shortcut> All { get; } = new[]
        {
            new Shortcut("Double click (canvas)", "Add node"),
            new Shortcut("Ctrl+Space", "Add node"),
            new Shortcut("-5, *2, >10 (node search)", "Operator node with input B = number"),
            new Shortcut("Wire dropped on empty canvas", "Fitting nodes, most used first"),
            new Shortcut("Ctrl+F", "Search nodes in the ribbon"),
            new Shortcut("Drag port → port", "Connect (colour shows whether the types fit)"),
            new Shortcut("Shift + drag", "Add a connection"),
            new Shortcut("Ctrl + drag", "Remove a connection"),
            new Shortcut("Right click (port)", "Set value, disconnect, Collapse / Separate / Compact / Reverse, wires"),
            new Shortcut("Right click (node)", "Edit, rename, enable, preview, size, duplicate, delete, node commands"),
            new Shortcut("Middle / right drag", "Pan"),
            new Shortcut("Mouse wheel", "Zoom"),
            new Shortcut("F", "Zoom to fit"),
            new Shortcut("F2", "Rename node"),
            new Shortcut("Double click (node symbol)", "Size: Full → Compact → Symbol only"),
            new Shortcut("Double click (header)", "Rename node"),
            new Shortcut("Double click (slider)", "Exact values"),
            new Shortcut("Double click (panel)", "Edit text"),
            new Shortcut("Double click (script / custom node)", "Open its editor"),
            new Shortcut("Ctrl+E", "Enable / disable selected nodes"),
            new Shortcut("Ctrl+H", "Preview on / off for selected nodes"),
            new Shortcut("Alt+arrows, Alt+H / Alt+V", "Align selected nodes (left/right/top/bottom, centre, middle)"),
            new Shortcut("Alt+Shift+H / Alt+Shift+V", "Distribute selected nodes with equal gaps"),
            new Shortcut("Ctrl+G", "Group selection"),
            new Shortcut("Ctrl+Shift+G", "Custom node from selection"),
            new Shortcut("Ctrl+D", "Duplicate"),
            new Shortcut("Del", "Delete selection"),
            new Shortcut("Ctrl+Z / Ctrl+Y", "Undo / redo"),
            new Shortcut("F5", "Recompute"),
            new Shortcut("Ctrl+N / Ctrl+O / Ctrl+S", "New / open / save"),
            new Shortcut("Ctrl+I", "Import .gh file"),
            new Shortcut("Ctrl+Shift+I", "Export as .gh file"),
            new Shortcut("3D: left drag", "Rotate"),
            new Shortcut("3D: right drag", "Pan"),
            new Shortcut("3D: wheel", "Zoom"),
        };

        public IReadOnlyList<Shortcut> Items => All;

        public ShortcutsView()
        {
            InitializeComponent();
            DataContext = this;
        }
    }
}
