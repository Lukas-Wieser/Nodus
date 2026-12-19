// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using Parametrus.Core.Data;

namespace Parametrus.Core.Graph
{
    /// <summary>How a node consumes an input per solve call.</summary>
    public enum Access
    {
        /// <summary>One item per call. The node is called repeatedly for every item (matched across inputs).</summary>
        Item,
        /// <summary>One branch (list) per call.</summary>
        List,
        /// <summary>The whole data tree in a single call.</summary>
        Tree
    }

    /// <summary>Pre-processing of an input's data tree before the node sees it.</summary>
    [Flags]
    public enum PortModifier
    {
        None = 0,
        Collapse = 1,
        Separate = 2,
        Compact = 4,
        Reverse = 8
    }

    /// <summary>Strategy for matching items/branches of inputs with different lengths.</summary>
    public enum Lacing
    {
        /// <summary>Repeat the last item of shorter lists.</summary>
        RepeatLast,
        /// <summary>Stop at the end of the shortest list.</summary>
        Truncate,
        /// <summary>Every combination (cartesian product).</summary>
        AllCombinations
    }

    public abstract class Port
    {
        protected Port(Node owner, string name, string nickName, string description, Type dataType, Access access)
        {
            Owner = owner;
            Name = name;
            NickName = string.IsNullOrEmpty(nickName) ? name : nickName;
            Description = description ?? string.Empty;
            DataType = dataType ?? typeof(object);
            Access = access;
        }

        public Node Owner { get; }
        public string Name { get; set; }
        public string NickName { get; set; }
        public string Description { get; set; }
        /// <summary>Name given by the user (shown instead of <see cref="Name"/>); null = none. Display only.</summary>
        public string Label { get; set; }
        public string DisplayName => string.IsNullOrEmpty(Label) ? Name : Label;
        public Type DataType { get; }
        public Access Access { get; }

        public abstract int Index { get; }

        public override string ToString() => $"{Owner?.Info?.Name}.{Name}";
    }

    public sealed class InputPort : Port
    {
        internal readonly List<OutputPort> _sources = new List<OutputPort>();

        public InputPort(Node owner, string name, string nickName, string description, Type dataType, Access access, bool optional)
            : base(owner, name, nickName, description, dataType, access)
        {
            Optional = optional;
        }

        public bool Optional { get; set; }

        /// <summary>
        /// A pure option (e.g. sort direction): it does not count as iterated data, so list outputs of a node
        /// running over several branches keep their paths instead of getting one sub-branch per call.
        /// </summary>
        public bool IsSetting { get; set; }

        /// <summary>Default value (used to reset persistent data).</summary>
        public object DefaultValue { get; internal set; }

        /// <summary>Data stored on the port itself, used when nothing is connected.</summary>
        public DataTree PersistentData { get; set; } = new DataTree();

        public PortModifier Modifier { get; set; }
        /// <summary>How the editor draws the incoming wires (hidden wires show only while one end is selected).</summary>
        public WireDisplay WireDisplay { get; set; }

        /// <summary>Connected upstream outputs, in connection order.</summary>
        public IReadOnlyList<OutputPort> Sources => _sources;

        public bool IsConnected => _sources.Count > 0;

        /// <summary>Required = not optional and without default value: the node cannot run until it gets data.</summary>
        public bool IsRequired => !Optional && DefaultValue == null;

        /// <summary>Required input that has neither a connection nor a stored value.</summary>
        public bool IsMissing => IsRequired && !IsConnected && (PersistentData == null || PersistentData.IsEmpty);

        /// <summary>Data after collection and modifiers of the last solve.</summary>
        public DataTree CollectedData { get; internal set; } = new DataTree();

        public override int Index => Owner.Inputs.IndexOf(this);

        public void SetPersistentValue(object value)
        {
            PersistentData = value == null ? new DataTree() : DataTree.FromItem(value);
            Owner?.Expire();
        }

        public void SetPersistentValues(IEnumerable<object> values)
        {
            PersistentData = DataTree.FromList(values);
            Owner?.Expire();
        }

        public void SetModifier(PortModifier mod)
        {
            if (Modifier == mod) return;
            Modifier = mod;
            Owner?.Expire();
        }

        /// <summary>Expression applied to every item (variable x), e.g. "x - 1"; null or empty: none.</summary>
        public string Expression { get; set; }

        public void SetExpression(string expression)
        {
            expression = string.IsNullOrWhiteSpace(expression) ? null : expression.Trim();
            if (Expression == expression) return;
            Expression = expression;
            Owner?.Expire();
        }
    }

    public sealed class OutputPort : Port
    {
        internal readonly List<InputPort> _targets = new List<InputPort>();

        public OutputPort(Node owner, string name, string nickName, string description, Type dataType, Access access)
            : base(owner, name, nickName, description, dataType, access) { }

        public DataTree Data { get; internal set; } = new DataTree();

        /// <summary>Applied to the result of the node before it is passed on (collapse, separate, compact, reverse).</summary>
        public PortModifier Modifier { get; set; }

        public void SetModifier(PortModifier mod)
        {
            if (Modifier == mod) return;
            Modifier = mod;
            Owner?.Expire();
        }

        /// <summary>Expression applied to every item (variable x), e.g. "x - 1"; null or empty: none.</summary>
        public string Expression { get; set; }

        public void SetExpression(string expression)
        {
            expression = string.IsNullOrWhiteSpace(expression) ? null : expression.Trim();
            if (Expression == expression) return;
            Expression = expression;
            Owner?.Expire();
        }

        public IReadOnlyList<InputPort> Targets => _targets;

        public override int Index => Owner.Outputs.IndexOf(this);
    }

    /// <summary>A connection between an output and an input.</summary>
    public readonly struct Wire : IEquatable<Wire>
    {
        public Wire(OutputPort source, InputPort target) { Source = source; Target = target; }
        public OutputPort Source { get; }
        public InputPort Target { get; }
        public bool Equals(Wire o) => ReferenceEquals(Source, o.Source) && ReferenceEquals(Target, o.Target);
        public override bool Equals(object obj) => obj is Wire w && Equals(w);
        public override int GetHashCode() => (Source, Target).GetHashCode();
    }

    /// <summary>Display of the wires into an input.</summary>
    public enum WireDisplay { Normal, Faint, Hidden }
}
