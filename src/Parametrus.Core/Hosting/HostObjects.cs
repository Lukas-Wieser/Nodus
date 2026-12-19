// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Linq;
using Parametrus.Core.Data;

namespace Parametrus.Core.Hosting
{
    /// <summary>
    /// The objects one item of a <see cref="MultiHostNode"/> created, one per host (key = node id prefix, e.g. "tekla.").
    /// A node that needs an object of a certain host type (Tekla part, FreeCAD object) takes the matching one
    /// (see <see cref="ValueConverter"/>).
    /// </summary>
    public sealed class HostObjects
    {
        public HostObjects(IEnumerable<KeyValuePair<string, object>> items)
        {
            foreach (var kv in items) if (kv.Value != null) ByHost[kv.Key] = kv.Value;
        }

        public Dictionary<string, object> ByHost { get; } = new Dictionary<string, object>();

        /// <summary>The object of the first host (the primary host when it was a target).</summary>
        public object First => ByHost.Values.FirstOrDefault();

        public override string ToString() =>
            string.Join("; ", ByHost.Select(kv => kv.Key.TrimEnd('.') + ": " + DisplayFormatter.Format(kv.Value)));
    }
}
