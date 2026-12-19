// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;

namespace Parametrus.Core.Graph
{
    /// <summary>A custom action a node offers in the editor (context menu).</summary>
    public sealed class NodeCommand
    {
        public NodeCommand(string name, Action execute, string description = null)
        {
            Name = name; Execute = execute; Description = description;
        }
        public string Name { get; }
        public string Description { get; }
        public Action Execute { get; }
    }

    /// <summary>Implemented by nodes that provide extra editor commands.</summary>
    public interface INodeCommands
    {
        IEnumerable<NodeCommand> GetCommands();
    }
}
