// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using Parametrus.Core.Data;

namespace Parametrus.Core.Graph
{
    /// <summary>Thrown by <see cref="SolveAccess.Get{T}(int)"/> to skip the current iteration.</summary>
    public sealed class SkipIterationException : Exception
    {
        public SkipIterationException(string message, MessageLevel level = MessageLevel.Warning) : base(message) { Level = level; }
        public MessageLevel Level { get; }
        /// <summary>The iteration had data that could not be used: item outputs get a null item instead of nothing.</summary>
        public bool YieldsNull { get; set; }
    }

    /// <summary>
    /// Gives a node access to the input values of the current iteration and collects its outputs.
    /// </summary>
    public sealed class SolveAccess
    {
        private readonly Node _node;
        internal readonly object[] InputValues;   // item: object (or Missing), list: List<object>, tree: DataTree
        internal readonly object[] OutputValues;
        internal readonly bool[] OutputSet;

        internal static readonly object Missing = new object();

        internal SolveAccess(Node node)
        {
            _node = node;
            InputValues = new object[node.Inputs.Count];
            OutputValues = new object[node.Outputs.Count];
            OutputSet = new bool[node.Outputs.Count];
        }

        public Node Node => _node;

        /// <summary>Running index of the call within the current solution (0-based).</summary>
        public int Iteration { get; internal set; }

        /// <summary>Index of the item iteration within the current branch.</summary>
        public int ItemIteration { get; internal set; }

        /// <summary>Path of the branch currently processed (taken from the input with most branches).</summary>
        public DataPath Path { get; internal set; } = DataPath.Root;

        internal void ResetOutputs()
        {
            Array.Clear(OutputValues, 0, OutputValues.Length);
            Array.Clear(OutputSet, 0, OutputSet.Length);
        }

        private int IndexOf(string name)
        {
            for (int i = 0; i < _node.Inputs.Count; i++)
                if (_node.Inputs[i].Name == name || _node.Inputs[i].NickName == name) return i;
            throw new ArgumentException($"Input '{name}' not found on {_node.DisplayName}.");
        }

        private int OutIndexOf(string name)
        {
            for (int i = 0; i < _node.Outputs.Count; i++)
                if (_node.Outputs[i].Name == name || _node.Outputs[i].NickName == name) return i;
            throw new ArgumentException($"Output '{name}' not found on {_node.DisplayName}.");
        }

        // ------------------------------------------------------------------ inputs

        public bool IsConnected(int input) => _node.Inputs[input].IsConnected;

        /// <summary>True if an item input has a (non-null) value in this iteration.</summary>
        public bool HasValue(int input)
        {
            var v = InputValues[input];
            if (v == Missing || v == null) return false;
            if (v is List<object> l) return l.Count > 0;
            if (v is DataTree t) return !t.IsEmpty;
            return true;
        }

        public bool TryGet<T>(int input, out T value)
        {
            value = default;
            var v = InputValues[input];
            if (v == Missing || v == null) return false;
            if (_node.Inputs[input].Access != Access.Item)
                throw new InvalidOperationException($"Input '{_node.Inputs[input].Name}' is not item access.");
            if (ValueConverter.TryConvert<T>(v, out value)) return true;
            _node.AddMessage(MessageLevel.Warning, $"Input '{_node.Inputs[input].Name}': cannot convert {ValueConverter.Describe(v)} to {typeof(T).Name}.");
            return false;
        }

        public bool TryGet<T>(string input, out T value) => TryGet(IndexOf(input), out value);

        /// <summary>Returns the item value; skips the iteration with a warning if missing/invalid (unless the input is optional, then default is returned).</summary>
        public T Get<T>(int input)
        {
            if (TryGet<T>(input, out var value)) return value;
            var port = _node.Inputs[input];
            var raw = InputValues[input];
            if (raw == Missing || raw == null)
            {
                if (port.Optional) return default;
                throw new SkipIterationException($"Input '{port.Name}' has no value.");
            }
            throw new SkipIterationException($"Input '{port.Name}' has an invalid value.") { YieldsNull = true };
        }

        public T Get<T>(string input) => Get<T>(IndexOf(input));

        public T GetOrDefault<T>(int input, T fallback) => TryGet<T>(input, out var v) ? v : fallback;
        public T GetOrDefault<T>(string input, T fallback) => GetOrDefault(IndexOf(input), fallback);

        /// <summary>Raw (unconverted) item value; null when missing.</summary>
        /// <summary>True when the input has a null item in this iteration (not just no data).</summary>
        public bool IsNullItem(int input) => InputValues[input] == null;

        public object GetRaw(int input)
        {
            var v = InputValues[input];
            if (v == Missing) return null;
            return v;
        }

        /// <summary>Returns the list (branch) converted to <typeparamref name="T"/>. Nulls are kept for reference types; invalid items are dropped with a warning.</summary>
        public List<T> GetList<T>(int input)
        {
            var port = _node.Inputs[input];
            if (port.Access != Access.List)
                throw new InvalidOperationException($"Input '{port.Name}' is not list access.");
            var raw = InputValues[input] as List<object> ?? new List<object>();
            var res = new List<T>(raw.Count);
            foreach (var o in raw)
            {
                if (o == null)
                {
                    if (!typeof(T).IsValueType) res.Add(default);
                    continue;
                }
                if (ValueConverter.TryConvert<T>(o, out var v)) res.Add(v);
                else _node.AddMessage(MessageLevel.Warning, $"Input '{port.Name}': cannot convert {ValueConverter.Describe(o)} to {typeof(T).Name}.");
            }
            return res;
        }

        public List<T> GetList<T>(string input) => GetList<T>(IndexOf(input));

        /// <summary>Raw list items (no conversion).</summary>
        public List<object> GetRawList(int input) => new List<object>(InputValues[input] as List<object> ?? new List<object>());

        public DataTree GetTree(int input)
        {
            var port = _node.Inputs[input];
            if (port.Access != Access.Tree)
                throw new InvalidOperationException($"Input '{port.Name}' is not tree access.");
            return (InputValues[input] as DataTree)?.Duplicate() ?? new DataTree();
        }

        public DataTree GetTree(string input) => GetTree(IndexOf(input));

        // ------------------------------------------------------------------ outputs

        public void Set(int output, object value)
        {
            OutputValues[output] = value;
            OutputSet[output] = true;
        }

        public void Set(string output, object value) => Set(OutIndexOf(output), value);

        public void SetList(int output, IEnumerable values)
        {
            var l = new List<object>();
            if (values != null) foreach (var v in values) l.Add(v);
            OutputValues[output] = l;
            OutputSet[output] = true;
        }

        public void SetList(string output, IEnumerable values) => SetList(OutIndexOf(output), values);

        public void SetTree(int output, DataTree tree)
        {
            OutputValues[output] = tree ?? new DataTree();
            OutputSet[output] = true;
        }

        public void SetTree(string output, DataTree tree) => SetTree(OutIndexOf(output), tree);

        // ------------------------------------------------------------------ messages

        public void Remark(string text) => _node.AddMessage(MessageLevel.Remark, text);
        public void Warn(string text) => _node.AddMessage(MessageLevel.Warning, text);
        public void Error(string text) => _node.AddMessage(MessageLevel.Error, text);
    }
}
