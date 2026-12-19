// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Parametrus.Core.Graph;

namespace Parametrus.Core.Nodes
{
    /// <summary>
    /// Placeholder for a node whose type is not available (e.g. a node of another host program without an equivalent
    /// here, or of a plugin that is not loaded). It keeps the node exactly as saved: its wires stay connected and saving
    /// writes the original node again, so the file still works in the program that has the node. It does nothing when solved.
    /// </summary>
    [Node(TypeId, "Missing Node", "Params", "Util", Hidden = true,
        Description = "Placeholder for a node that is not available in this host program. The node is kept unchanged and saved again as it was.")]
    public sealed class MissingNode : Node
    {
        public const string TypeId = "core.missing";

        /// <summary>The node as it was saved (type, inputs with data, state ...).</summary>
        public JsonObject Saved { get; private set; } = new JsonObject();

        /// <summary>The id of the node type that is missing.</summary>
        public string MissingType => (string)Saved["type"] ?? "";

        protected override void DefinePorts() { }

        /// <summary>Takes over the saved node and creates its ports (names as saved; outputs from the saved outputs or the wires).</summary>
        public void Setup(JsonObject saved, int outputCount)
        {
            Saved = (JsonObject)saved.DeepClone();
            var type = MissingType;
            Info = new NodeInfo
            {
                Id = type, Name = ShortName(type), Category = "Missing", Subcategory = "",
                Description = $"The node '{type}' is not available in this host program. It is kept unchanged and saved again as it was; it does nothing here.",
                Keywords = "", Hidden = true, Type = typeof(MissingNode), Library = typeof(MissingNode).Assembly.GetName().Name,
            };

            Inputs.Clear();
            Outputs.Clear();
            int k = 0;
            foreach (var ji in (saved["inputs"] as JsonArray ?? new JsonArray()))
            {
                var name = (string)(ji as JsonObject)?["name"] ?? $"Input {k + 1}";
                var p = new InputPort(this, name, name, "Input of the missing node", typeof(object), Access.Tree, true);
                if ((ji as JsonObject)?["label"] != null) p.Label = (string)ji["label"];
                Inputs.Add(p);
                k++;
            }
            var outs = (saved["outputs"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().ToList();
            int n = System.Math.Max(outputCount, outs.Count);
            for (int i = 0; i < n; i++)
            {
                var name = i < outs.Count ? (string)outs[i]["name"] ?? $"Output {i + 1}" : $"Output {i + 1}";
                var o = new OutputPort(this, name, name, "Output of the missing node", typeof(object), Access.Tree);
                if (i < outs.Count && outs[i]["label"] != null) o.Label = (string)outs[i]["label"];
                Outputs.Add(o);
            }
        }

        private static string ShortName(string type)
        {
            var last = (type ?? "").Split('.').LastOrDefault() ?? "";
            return string.IsNullOrEmpty(last) ? "Missing Node" : "Missing: " + type;
        }

        protected override void BeforeSolve()
            => AddMessage(MessageLevel.Error, $"Node '{MissingType}' is not available in this host program. It is kept and saved unchanged.");

        protected override void Solve(SolveAccess da) { }

        public override void WriteState(IDictionary<string, string> state)
        {
            if (Saved["state"] is JsonObject js)
                foreach (var kv in js) state[kv.Key] = (string)kv.Value;
        }
    }
}
