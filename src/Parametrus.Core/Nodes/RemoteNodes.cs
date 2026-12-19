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
    /// <summary>Common part of remote sender and receiver: the name of the channel.</summary>
    public abstract class RemoteNodeBase : Node
    {
        private string _key = "A";
        /// <summary>True while the name was not typed by the user (a sender then takes it from its input).</summary>
        public bool AutoKey { get; set; } = true;
        /// <summary>Shown small in the editor (see <see cref="Node.Collapse"/>).</summary>
        public bool Collapsed { get => Collapse > 0; set => Collapse = value ? Math.Max(1, Collapse) : 0; }

        public string Key
        {
            get => _key;
            set
            {
                var v = string.IsNullOrWhiteSpace(value) ? "A" : value.Trim();
                if (v == _key) return;
                Graph?.Expire(this);        // old receivers
                _key = v;
                Graph?.Expire(this);        // new receivers
                Graph?.RequestSolve();
            }
        }

        public static bool Same(string a, string b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

        public override void WriteState(IDictionary<string, string> s) { s["key"] = _key; s["auto"] = AutoKey ? "1" : "0"; }
        public override void ReadState(IReadOnlyDictionary<string, string> s)
        {
            if (s.TryGetValue("key", out var k)) _key = string.IsNullOrWhiteSpace(k) ? "A" : k;
            AutoKey = !s.TryGetValue("auto", out var a) || a == "1";
            if (s.TryGetValue("collapsed", out var c) && c == "1" && Collapse == 0) Collapse = 1;   // files from 53f13ee
        }
    }

    [Node("core.remote.sender", "Remote Sender", "Params", "Remote",
        Description = "Stores data under a name. Every Remote Receiver with the same name gets it – without a wire. Use it like a variable to avoid long wires.",
        Keywords = "variable send wireless global set store channel")]
    public sealed class RemoteSenderNode : RemoteNodeBase
    {
        /// <summary>Name derived from the connected source: its label/name, plus the output name if the node has several outputs.</summary>
        public static string SuggestKey(OutputPort src)
        {
            if (src == null) return "A";
            var n = src.Owner;
            var name = n.DisplayName;
            if (n.Outputs.Count > 1) name += " " + src.Name;
            return name.Trim();
        }

        /// <summary>Takes the name from the connected source if the user did not type one. Keeps it unique among senders.</summary>
        public bool ApplyAutoKey()
        {
            if (!AutoKey || Graph == null) return false;
            var src = Inputs[0].Sources.FirstOrDefault();
            if (src == null) return false;
            var baseKey = SuggestKey(src);
            var key = baseKey;
            for (int i = 2; Graph.Nodes.OfType<RemoteSenderNode>().Any(s => s != this && Same(s.Key, key)); i++) key = baseKey + " " + i;
            if (Same(key, Key)) return false;
            Key = key;
            return true;
        }

        public DataTree Stored { get; private set; } = new DataTree();

        protected override void DefinePorts()
        {
            AddInput<object>("Data", "D", "Data to send", Access.Tree);
            AddOutput<object>("Data", "D", "Same data (pass-through)", Access.Tree);
        }

        protected override void Solve(SolveAccess da)
        {
            Stored = da.GetTree(0) ?? new DataTree();
            da.SetTree(0, Stored);
            var dup = Graph?.Nodes.OfType<RemoteSenderNode>().Count(n => n != this && Same(n.Key, Key)) ?? 0;
            if (dup > 0) da.Warn($"{dup + 1} senders use the name '{Key}' – receivers merge their data.");
        }
    }

    [Node("core.remote.receiver", "Remote Receiver", "Params", "Remote",
        Description = "Gets the data of the Remote Sender(s) with the same name.",
        Keywords = "variable receive wireless global get read channel")]
    public sealed class RemoteReceiverNode : RemoteNodeBase
    {
        protected override void DefinePorts()
        {
            AddOutput<object>("Data", "D", "Data of the sender(s)", Access.Tree);
        }

        public override IEnumerable<Node> HiddenSources(NodeGraph graph) =>
            graph.Nodes.OfType<RemoteSenderNode>().Where(s => Same(s.Key, Key));

        /// <summary>Senders with this name: in the own graph, otherwise in the graphs around it (inside custom components).</summary>
        public List<RemoteSenderNode> FindSenders()
        {
            for (var g = Graph; g != null; g = g.ParentGraph)
            {
                var l = g.Nodes.OfType<RemoteSenderNode>().Where(s => Same(s.Key, Key)).ToList();
                if (l.Count > 0) return l;
            }
            return new List<RemoteSenderNode>();
        }

        protected override void Solve(SolveAccess da)
        {
            var senders = FindSenders();
            if (senders.Count == 0) { da.Warn($"No Remote Sender named '{Key}'."); da.SetTree(0, new DataTree()); return; }
            if (senders.Count == 1) { da.SetTree(0, senders[0].Stored); return; }
            var t = new DataTree();
            foreach (var s in senders.OrderBy(s => s.Y))
                foreach (var p in s.Stored.Paths) t.AddRange(s.Stored.Branch(p), p);
            da.SetTree(0, t);
        }
    }

    /// <summary>Nodes that want to show geometry in the 3D preview that is not on their outputs (e.g. Tekla parts before they are created).</summary>
    public interface IPreviewSource
    {
        IEnumerable<object> PreviewGeometry { get; }
    }

    /// <summary>Like <see cref="IPreviewSource"/>, but every geometry has its own colour (e.g. results coloured by utilization).</summary>
    public interface IColoredPreviewSource
    {
        /// <summary>Geometry (Point3, Line3, Polyline3, Plane3) with its colour as 0xAARRGGBB.</summary>
        IEnumerable<KeyValuePair<object, uint>> ColoredPreviewGeometry { get; }
    }
}
