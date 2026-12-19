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
    /// <summary>A named, coloured frame around nodes. Purely visual.</summary>
    public sealed class NodeGroup
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Name { get; set; } = "Group";
        /// <summary>Colour as #RRGGBB.</summary>
        public string Color { get; set; } = "#5B8DEF";
        public HashSet<Guid> Members { get; } = new HashSet<Guid>();
    }
}
