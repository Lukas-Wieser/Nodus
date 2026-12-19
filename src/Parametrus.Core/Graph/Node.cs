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

namespace Parametrus.Core.Graph
{
    public enum MessageLevel { Remark, Warning, Error }

    public enum NodeState { Unsolved, Ok, Warning, Error, Disabled }

    public sealed class NodeMessage
    {
        public NodeMessage(MessageLevel level, string text) { Level = level; Text = text; }
        public MessageLevel Level { get; }
        public string Text { get; }
        public override string ToString() => $"[{Level}] {Text}";
    }

    /// <summary>Nodes whose ports are defined by their saved state (e.g. script nodes): the state is restored before input values.</summary>
    public interface IDynamicPorts { }

    /// <summary>Nodes that support adding/removing inputs at runtime (e.g. Merge, Concatenate).</summary>
    public interface IVariableInputs
    {
        int MinInputs { get; }
        int MaxInputs { get; }
        /// <summary>Creates a new input port for position <paramref name="index"/>; it is inserted by the caller.</summary>
        InputPort CreateVariableInput(int index);
    }

    /// <summary>
    /// Base class of every node. Derived classes declare ports in <see cref="DefinePorts"/>
    /// and implement <see cref="Solve"/>, which is called once per matched set of inputs.
    /// </summary>
    public abstract class Node
    {
        private readonly List<NodeMessage> _messages = new List<NodeMessage>();

        protected Node()
        {
            Info = NodeRegistry.InfoFor(GetType());
            DefinePorts();
            Collapse = DefaultCollapse;
        }

        /// <summary>Display size of a new node (0 full, 1 compact, 2 symbol only).</summary>
        public virtual int DefaultCollapse => 0;

        public Guid Id { get; set; } = Guid.NewGuid();
        public NodeInfo Info { get; protected set; }
        public NodeGraph Graph { get; internal set; }

        /// <summary>Custom label; null = use <see cref="NodeInfo.Name"/>.</summary>
        public string Label { get; set; }

        /// <summary>Editor display size: 0 = full, 1 = compact (symbol and name, no labels/controls), 2 = symbol only.</summary>
        public int Collapse { get; set; }

        /// <summary>Custom header colour "#RRGGBB" chosen by the user; null = colour of the category.</summary>
        public string Color { get; set; }

        /// <summary>Show the geometry of this node in the 3D preview (editor only, does not affect solving).</summary>
        public bool Preview { get; set; } = true;

        /// <summary>Colour "#RRGGBB" of this node's geometry in the 3D preview; null = colour from the editor settings (category).
        /// On a custom node it overrides the colours of all nodes inside; null keeps the inner nodes' own colours.</summary>
        public string PreviewColor { get; set; }

        /// <summary>Name of the custom preset this node was created from (shown with a star). Null for normal nodes.</summary>
        public string PresetName { get; set; }
        public virtual string DisplayName => string.IsNullOrEmpty(Label) ? Info?.Name ?? GetType().Name : Label;

        public double X { get; set; }
        public double Y { get; set; }

        private bool _enabled = true;
        public bool Enabled
        {
            get => _enabled;
            set { if (_enabled != value) { _enabled = value; Expire(); } }
        }

        private Lacing _lacing = Lacing.RepeatLast;
        public Lacing Lacing
        {
            get => _lacing;
            set { if (_lacing != value) { _lacing = value; Expire(); } }
        }

        public List<InputPort> Inputs { get; } = new List<InputPort>();
        public List<OutputPort> Outputs { get; } = new List<OutputPort>();

        public IReadOnlyList<NodeMessage> Messages => _messages;
        public NodeState State { get; internal set; } = NodeState.Unsolved;
        public bool IsExpired { get; internal set; } = true;
        public TimeSpan LastSolveTime { get; internal set; }

        /// <summary>Raised after the node was solved (on the solving thread).</summary>
        public event EventHandler Solved;

        protected abstract void DefinePorts();

        /// <summary>Called once per iteration with the matched input data.</summary>
        protected abstract void Solve(SolveAccess da);

        /// <summary>Called once before the first iteration of a solution.</summary>
        protected virtual void BeforeSolve() { }

        /// <summary>Called once after the last iteration of a solution (also when inputs were missing).</summary>
        protected virtual void AfterSolve() { }

        /// <summary>Called when the node has been added to a graph.</summary>
        public virtual void OnAdded(NodeGraph graph) { }

        /// <summary>Nodes this node depends on without a wire (e.g. a remote receiver on its senders).</summary>
        public virtual IEnumerable<Node> HiddenSources(NodeGraph graph) => Enumerable.Empty<Node>();

        /// <summary>Called when the node is removed from a graph (e.g. to delete objects it created).</summary>
        public virtual void OnRemoved(NodeGraph graph) { }

        /// <summary>Called on a pasted/duplicated copy (after state was read), e.g. to forget objects created by the original.</summary>
        public virtual void OnDuplicated() { }

        /// <summary>Persist node specific settings (slider values, tracked object ids, ...).</summary>
        public virtual void WriteState(IDictionary<string, string> state) { }

        public virtual void ReadState(IReadOnlyDictionary<string, string> state) { }

        /// <summary>Marks this node and everything downstream as expired.</summary>
        public void Expire()
        {
            if (Graph != null) Graph.Expire(this);
            else IsExpired = true;
        }

        /// <summary>Expire and ask the host to run a new solution (e.g. after a UI value changed).</summary>
        public void ExpireAndRequestSolve()
        {
            Expire();
            Graph?.RequestSolve();
        }

        public void AddMessage(MessageLevel level, string text)
        {
            if (_messages.Any(m => m.Level == level && m.Text == text)) return;
            _messages.Add(new NodeMessage(level, text));
        }

        internal void InvokeSolve(SolveAccess da) => Solve(da);
        internal void InvokeBeforeSolve() => BeforeSolve();
        internal void InvokeAfterSolve() => AfterSolve();

        internal void ClearMessages() => _messages.Clear();
        internal void RaiseSolved() => Solved?.Invoke(this, EventArgs.Empty);

        // ---------------- port declaration helpers ----------------

        protected InputPort AddInput<T>(string name, string nickName, string description, Access access = Access.Item, object defaultValue = null, bool optional = false)
            => AddInput(typeof(T), name, nickName, description, access, defaultValue, optional);

        protected InputPort AddInput(Type type, string name, string nickName, string description, Access access = Access.Item, object defaultValue = null, bool optional = false)
        {
            var p = CreateInput(type, name, nickName, description, access, defaultValue, optional);
            Inputs.Add(p);
            return p;
        }

        protected InputPort CreateInput(Type type, string name, string nickName, string description, Access access, object defaultValue, bool optional)
        {
            var p = new InputPort(this, name, nickName, description, type, access, optional) { DefaultValue = defaultValue };
            if (defaultValue != null) p.PersistentData = DataTree.FromItem(defaultValue);
            return p;
        }

        protected InputPort CreateInput<T>(string name, string nickName, string description, Access access = Access.Item, object defaultValue = null, bool optional = false)
            => CreateInput(typeof(T), name, nickName, description, access, defaultValue, optional);

        protected OutputPort AddOutput<T>(string name, string nickName, string description, Access access = Access.Item)
            => AddOutput(typeof(T), name, nickName, description, access);

        protected OutputPort AddOutput(Type type, string name, string nickName, string description, Access access = Access.Item)
        {
            var p = new OutputPort(this, name, nickName, description, type, access);
            Outputs.Add(p);
            return p;
        }

        public InputPort Input(string name) => Inputs.FirstOrDefault(i => i.Name == name || i.NickName == name);
        public OutputPort Output(string name) => Outputs.FirstOrDefault(o => o.Name == name || o.NickName == name);

        /// <summary>Adds a variable input (only for <see cref="IVariableInputs"/> nodes).</summary>
        public InputPort AddVariableInput(int index = -1)
        {
            if (!(this is IVariableInputs v)) throw new InvalidOperationException($"{DisplayName} has no variable inputs.");
            if (Inputs.Count >= v.MaxInputs) return null;
            if (index < 0 || index > Inputs.Count) index = Inputs.Count;
            var p = v.CreateVariableInput(index);
            Inputs.Insert(index, p);
            RenameVariableInputs();
            Expire();
            return p;
        }

        public bool RemoveVariableInput(int index)
        {
            if (!(this is IVariableInputs v)) return false;
            if (Inputs.Count <= v.MinInputs || index < 0 || index >= Inputs.Count) return false;
            var p = Inputs[index];
            Graph?.DisconnectAll(p);
            Inputs.RemoveAt(index);
            RenameVariableInputs();
            Expire();
            return true;
        }

        /// <summary>Hook to rename inputs after add/remove (default: no change).</summary>
        protected virtual void RenameVariableInputs() { }

        public override string ToString() => $"{DisplayName} ({Id})";
    }
}
