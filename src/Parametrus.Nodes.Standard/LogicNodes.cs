// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using Parametrus.Core.Data;
using Parametrus.Core.Geometry;
using Parametrus.Core.Graph;

namespace Parametrus.Nodes.Standard
{
    public abstract class BoolBinaryNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<bool>("A", "A", "First boolean", Access.Item, false);
            AddInput<bool>("B", "B", "Second boolean", Access.Item, false);
            AddOutput<bool>("Result", "R", "Result");
        }
        protected abstract bool Op(bool a, bool b);
        protected override void Solve(SolveAccess da) => da.Set(0, Op(da.Get<bool>(0), da.Get<bool>(1)));
    }

    [Node("std.logic.and", "And", "Logic & Sets", "Boolean", Description = "A AND B")]
    public sealed class AndNode : BoolBinaryNode { protected override bool Op(bool a, bool b) => a && b; }

    [Node("std.logic.or", "Or", "Logic & Sets", "Boolean", Description = "A OR B")]
    public sealed class OrNode : BoolBinaryNode { protected override bool Op(bool a, bool b) => a || b; }

    [Node("std.logic.xor", "Xor", "Logic & Sets", "Boolean", Description = "A XOR B", Keywords = "exclusive")]
    public sealed class XorNode : BoolBinaryNode { protected override bool Op(bool a, bool b) => a ^ b; }

    [Node("std.logic.not", "Not", "Logic & Sets", "Boolean", Description = "NOT A", Keywords = "invert negate")]
    public sealed class NotNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<bool>("Value", "A", "Boolean", Access.Item, false);
            AddOutput<bool>("Result", "R", "Inverted");
        }
        protected override void Solve(SolveAccess da) => da.Set(0, !da.Get<bool>(0));
    }

    internal static class Compare
    {
        /// <summary>Compares numbers numerically (with tolerance), points by distance, everything else as text.</summary>
        public static int Cmp(object a, object b, double tol)
        {
            if (Arith.Num(a, out var x) && Arith.Num(b, out var y))
                return Math.Abs(x - y) <= tol ? 0 : x.CompareTo(y);
            // points/vectors: equal within tolerance, otherwise ordered by their distance from the origin (length)
            if (a is Point3 p && b is Point3 q) return p.DistanceTo(q) <= tol ? 0 : (p - Point3.Origin).Length.CompareTo((q - Point3.Origin).Length);
            if (a is Vector3 v && b is Vector3 w) return (v - w).Length <= tol ? 0 : v.Length.CompareTo(w.Length);
            if (a == null || b == null) return a == null ? (b == null ? 0 : -1) : 1;
            if (Equals(a, b)) return 0;
            return string.Compare(DisplayFormatter.Format(a), DisplayFormatter.Format(b), StringComparison.Ordinal);
        }
    }

    [Node("std.logic.compare", "Compare", "Logic & Sets", "Comparison", Description = "Compares A and B (numbers with tolerance, otherwise text).", Keywords = "equal equals larger smaller greater less = < >")]
    public sealed class CompareNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("A", "A", "First value");
            AddInput<object>("B", "B", "Second value");
            AddInput<double>("Tolerance", "t", "Numeric tolerance", Access.Item, 1e-9);
            AddOutput<bool>("Equal", "=", "A == B");
            AddOutput<bool>("Not Equal", "≠", "A != B");
            AddOutput<bool>("Larger", ">", "A > B");
            AddOutput<bool>("Smaller", "<", "A < B");
            AddOutput<bool>("Larger Or Equal", ">=", "A >= B");
            AddOutput<bool>("Smaller Or Equal", "<=", "A <= B");
        }
        protected override void Solve(SolveAccess da)
        {
            var c = Compare.Cmp(da.GetRaw(0), da.GetRaw(1), da.GetOrDefault(2, 1e-9));
            da.Set(0, c == 0); da.Set(1, c != 0); da.Set(2, c > 0); da.Set(3, c < 0); da.Set(4, c >= 0); da.Set(5, c <= 0);
        }
    }

    [Node("std.logic.ifelse", "If Else", "Logic & Sets", "Flow", Description = "Returns A if the condition is true, otherwise B.", Keywords = "condition ternary switch gate")]
    public sealed class IfElseNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<bool>("Condition", "C", "Condition");
            AddInput<object>("True", "A", "Value if true", Access.Item, null, optional: true);
            AddInput<object>("False", "B", "Value if false", Access.Item, null, optional: true);
            AddOutput<object>("Result", "R", "Selected value");
        }
        protected override void Solve(SolveAccess da) => da.Set(0, da.Get<bool>(0) ? da.GetRaw(1) : da.GetRaw(2));
    }

    [Node("std.logic.isvalid", "Is Valid", "Logic & Sets", "Flow", Description = "Checks whether a value exists (not null, not empty text).", Keywords = "null empty exists")]
    public sealed class IsValidNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("Value", "V", "Value", Access.List, null, optional: true);
            AddOutput<bool>("Valid", "OK", "True if value exists", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.GetRawList(0);
            var res = new System.Collections.Generic.List<bool>();
            foreach (var o in l) res.Add(o != null && !(o is string s && s.Length == 0));
            da.SetList(0, res);
        }
    }
}
