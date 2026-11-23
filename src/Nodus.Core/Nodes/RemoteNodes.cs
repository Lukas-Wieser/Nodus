using System;
using System.Collections.Generic;
using System.Linq;
using Nodus.Core.Data;
using Nodus.Core.Graph;

namespace Nodus.Core.Nodes
{
    /// <summary>Common part of remote sender and receiver: the name of the channel.</summary>
    public abstract class RemoteNodeBase : Node
    {
        private string _key = "A";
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

        public override string DisplayName => string.IsNullOrEmpty(Label) ? $"{Info?.Name}: {Key}" : Label;

        public override void WriteState(IDictionary<string, string> s) => s["key"] = _key;
        public override void ReadState(IReadOnlyDictionary<string, string> s) { if (s.TryGetValue("key", out var k)) _key = string.IsNullOrWhiteSpace(k) ? "A" : k; }
    }

    [Node("core.remote.sender", "Remote Sender", "Params", "Remote",
        Description = "Stores data under a name. Every Remote Receiver with the same name gets it – without a wire. Use it like a variable to avoid long wires.",
        Keywords = "variable send wireless global set store channel")]
    public sealed class RemoteSenderNode : RemoteNodeBase
    {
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

        protected override void Solve(SolveAccess da)
        {
            var senders = Graph?.Nodes.OfType<RemoteSenderNode>().Where(s => Same(s.Key, Key)).ToList() ?? new List<RemoteSenderNode>();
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
}
