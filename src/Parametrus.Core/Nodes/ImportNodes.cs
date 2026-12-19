// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using Parametrus.Core.Data;
using Parametrus.Core.Graph;

namespace Parametrus.Core.Nodes
{
    /// <summary>
    /// Stand-in for a function of an imported file that Parametrus does not have (yet).
    /// It keeps the original port names so that wires survive; outputs stay empty.
    /// </summary>
    [Node("core.import.placeholder", "Placeholder", "Params", "Util",
        Description = "Stands for an imported function that Parametrus does not have. Keeps ports and wires; outputs are empty until it is replaced.",
        Keywords = "import missing unknown placeholder")]
    public sealed class PlaceholderNode : Node, IDynamicPorts
    {
        public string Original { get; set; } = "";
        public List<string> InputNames { get; } = new List<string> { "A" };
        public List<string> OutputNames { get; } = new List<string> { "R" };

        protected override void DefinePorts() => Build();

        private void Build()
        {
            Inputs.Clear();
            Outputs.Clear();
            foreach (var n in InputNames) AddInput<object>(n, n, n, Access.Tree, null, optional: true);
            foreach (var n in OutputNames) AddOutput<object>(n, n, n, Access.Tree);
        }

        protected override void Solve(SolveAccess da)
        {
            da.Warn($"'{Original}' is not available in Parametrus – replace this placeholder.");
            for (int i = 0; i < Outputs.Count; i++) da.SetTree(i, new DataTree());
        }

        public override void WriteState(IDictionary<string, string> s)
        {
            s["original"] = Original ?? "";
            s["inputs"] = string.Join("|", InputNames);
            s["outputs"] = string.Join("|", OutputNames);
        }

        public override void ReadState(IReadOnlyDictionary<string, string> s)
        {
            if (s.TryGetValue("original", out var o)) Original = o;
            if (s.TryGetValue("inputs", out var i)) { InputNames.Clear(); InputNames.AddRange(Split(i)); }
            if (s.TryGetValue("outputs", out var u)) { OutputNames.Clear(); OutputNames.AddRange(Split(u)); }
            Build();
        }

        private static IEnumerable<string> Split(string s) => (s ?? "").Split('|').Where(x => x.Length > 0);
    }
}
