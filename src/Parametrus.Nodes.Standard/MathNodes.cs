// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parametrus.Core.Data;
using Parametrus.Core.Geometry;
using Parametrus.Core.Graph;

namespace Parametrus.Nodes.Standard
{
    internal static class Arith
    {
        public static bool Num(object o, out double d)
        {
            d = 0;
            if (o == null || o is Point3 || o is Vector3) return false;
            if (o is string s) return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d);
            return ValueConverter.TryConvert(o, out d);
        }

        public static object Add(object a, object b)
        {
            if (Num(a, out var x) && Num(b, out var y)) return x + y;
            switch (a)
            {
                case Point3 p when b is Vector3 v: return p + v;
                case Point3 p when b is Point3 q: return new Point3(p.X + q.X, p.Y + q.Y, p.Z + q.Z);
                case Vector3 v when b is Vector3 w: return v + w;
                case Vector3 v when b is Point3 q: return q + v;
                case Interval i when Num(b, out var d): return new Interval(i.Min + d, i.Max + d);
            }
            if (a is string || b is string) return DisplayFormatter.Format(a) + DisplayFormatter.Format(b);
            throw new InvalidOperationException($"Cannot add {ValueConverter.Describe(a)} and {ValueConverter.Describe(b)}.");
        }

        public static object Sub(object a, object b)
        {
            if (Num(a, out var x) && Num(b, out var y)) return x - y;
            switch (a)
            {
                case Point3 p when b is Vector3 v: return p - v;
                case Point3 p when b is Point3 q: return new Point3(p.X - q.X, p.Y - q.Y, p.Z - q.Z);   // like the reference: point − point stays a point
                case Vector3 v when b is Vector3 w: return v - w;
            }
            throw new InvalidOperationException($"Cannot subtract {ValueConverter.Describe(b)} from {ValueConverter.Describe(a)}.");
        }

        public static object Mul(object a, object b)
        {
            if (Num(a, out var x) && Num(b, out var y)) return x * y;
            if (a is Vector3 v && Num(b, out var f)) return v * f;
            if (b is Vector3 w && Num(a, out var g)) return w * g;
            if (a is Point3 p && Num(b, out var h)) return p * h;
            if (b is Point3 q && Num(a, out var k)) return q * k;
            if (a is Vector3 v1 && b is Vector3 v2) return Vector3.Dot(v1, v2);
            // point × vector: component-wise, result is a point (vector × vector stays the dot product)
            if (a is Point3 p1 && b is Vector3 v3) return new Point3(p1.X * v3.X, p1.Y * v3.Y, p1.Z * v3.Z);
            if (a is Vector3 v4 && b is Point3 p2) return new Point3(p2.X * v4.X, p2.Y * v4.Y, p2.Z * v4.Z);
            if (a is Point3 p3 && b is Point3 p4) return p3.X * p4.X + p3.Y * p4.Y + p3.Z * p4.Z;
            throw new InvalidOperationException($"Cannot multiply {ValueConverter.Describe(a)} and {ValueConverter.Describe(b)}.");
        }

        public static object Div(object a, object b)
        {
            if (Num(a, out var x) && Num(b, out var y))
            {
                if (y == 0) throw new DivideByZeroException("Division by zero.");
                return x / y;
            }
            if (a is Vector3 v && Num(b, out var f)) return v / f;
            if (a is Point3 p && Num(b, out var g)) return p * (1.0 / g);
            throw new InvalidOperationException($"Cannot divide {ValueConverter.Describe(a)} by {ValueConverter.Describe(b)}.");
        }
    }

    public abstract class BinaryOpNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<object>("A", "A", "First operand", Access.Item, 0.0, optional: true);
            AddInput<object>("B", "B", "Second operand", Access.Item, 0.0, optional: true);
            AddOutput<object>("Result", "R", "Result");
        }

        protected abstract object Op(object a, object b);

        /// <summary>A connected but empty operand is left out: the result is the other operand.</summary>
        protected virtual bool PassThroughB => true;

        /// <summary>A null item as operand: Add leaves it out, the other operators give null.</summary>
        protected virtual bool NullGivesNull => true;

        protected override void Solve(SolveAccess da)
        {
            if (NullGivesNull && (da.IsNullItem(0) || da.IsNullItem(1))) { da.Set(0, null); return; }
            var a = da.GetRaw(0);
            var b = da.GetRaw(1);
            if (a == null && b == null) throw new SkipIterationException("Operands missing.");
            if (b == null) { da.Set(0, a); return; }
            if (a == null)
            {
                if (!PassThroughB) throw new SkipIterationException("Operand A missing.");
                da.Set(0, b); return;
            }
            da.Set(0, Op(a, b));
        }
    }

    [Node("std.math.add", "Add", "Math", "Operators", Description = "A + B (numbers, points, vectors, text).", Keywords = "plus sum +")]
    public sealed class AddNode : BinaryOpNode { protected override bool NullGivesNull => false; protected override object Op(object a, object b) => Arith.Add(a, b); }

    [Node("std.math.subtract", "Subtract", "Math", "Operators", Description = "A - B.", Keywords = "minus difference -")]
    public sealed class SubtractNode : BinaryOpNode { protected override bool PassThroughB => false; protected override object Op(object a, object b) => Arith.Sub(a, b); }

    [Node("std.math.multiply", "Multiply", "Math", "Operators", Description = "A * B.", Keywords = "times product *")]
    public sealed class MultiplyNode : BinaryOpNode { protected override object Op(object a, object b) => Arith.Mul(a, b); }

    [Node("std.math.divide", "Divide", "Math", "Operators", Description = "A / B.", Keywords = "quotient /")]
    public sealed class DivideNode : BinaryOpNode { protected override bool PassThroughB => false; protected override object Op(object a, object b) => Arith.Div(a, b); }

    public abstract class NumericBinaryNode : Node
    {
        protected virtual double DefaultB => 0;
        protected override void DefinePorts()
        {
            AddInput<double>("A", "A", "First number", Access.Item, 0.0);
            AddInput<double>("B", "B", "Second number", Access.Item, DefaultB);
            AddOutput<double>("Result", "R", "Result");
        }
        protected abstract double Op(double a, double b);
        protected override void Solve(SolveAccess da) => da.Set(0, Op(da.Get<double>(0), da.Get<double>(1)));
    }

    [Node("std.math.power", "Power", "Math", "Operators", Description = "A raised to B.", Keywords = "pow exponent ^")]
    public sealed class PowerNode : NumericBinaryNode { protected override double DefaultB => 2; protected override double Op(double a, double b) => Math.Pow(a, b); }

    [Node("std.math.modulo", "Modulo", "Math", "Operators", Description = "Remainder of A / B (always positive for positive B).", Keywords = "mod remainder %")]
    public sealed class ModuloNode : NumericBinaryNode
    {
        protected override double DefaultB => 2;
        protected override double Op(double a, double b) => b == 0 ? double.NaN : a - b * Math.Floor(a / b);
    }

    [Node("std.math.integerdivide", "Integer Divide", "Math", "Operators", Description = "Floor(A / B).", Keywords = "div")]
    public sealed class IntegerDivideNode : NumericBinaryNode
    {
        protected override double DefaultB => 2;
        protected override double Op(double a, double b) => b == 0 ? double.NaN : Math.Floor(a / b);
    }

    [Node("std.math.minimum", "Minimum", "Math", "Util", Description = "Smaller of A and B.", Keywords = "min")]
    public sealed class MinNode : NumericBinaryNode { protected override double Op(double a, double b) => Math.Min(a, b); }

    [Node("std.math.maximum", "Maximum", "Math", "Util", Description = "Larger of A and B.", Keywords = "max")]
    public sealed class MaxNode : NumericBinaryNode { protected override double Op(double a, double b) => Math.Max(a, b); }

    public abstract class UnaryMathNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<double>("Value", "x", "Input value", Access.Item, 0.0);
            AddOutput<double>("Result", "y", "Result");
        }
        protected abstract double Op(double x);
        protected override void Solve(SolveAccess da) => da.Set(0, Op(da.Get<double>(0)));
    }

    [Node("std.math.negate", "Negate", "Math", "Operators", Description = "-x", Keywords = "minus invert")]
    public sealed class NegateNode : UnaryMathNode { protected override double Op(double x) => -x; }

    [Node("std.math.abs", "Absolute", "Math", "Util", Description = "|x|", Keywords = "abs")]
    public sealed class AbsNode : UnaryMathNode { protected override double Op(double x) => Math.Abs(x); }

    [Node("std.math.sqrt", "Square Root", "Math", "Util", Description = "Square root of x.", Keywords = "sqrt")]
    public sealed class SqrtNode : UnaryMathNode { protected override double Op(double x) => Math.Sqrt(x); }

    [Node("std.math.todegrees", "To Degrees", "Math", "Trig", Description = "Radians to degrees.", Keywords = "angle deg")]
    public sealed class ToDegreesNode : UnaryMathNode { protected override double Op(double x) => x * 180.0 / Math.PI; }

    [Node("std.math.toradians", "To Radians", "Math", "Trig", Description = "Degrees to radians.", Keywords = "angle rad")]
    public sealed class ToRadiansNode : UnaryMathNode { protected override double Op(double x) => x * Math.PI / 180.0; }

    [Node("std.math.sin", "Sine", "Math", "Trig", Description = "sin(x), x in radians.")]
    public sealed class SinNode : UnaryMathNode { protected override double Op(double x) => Math.Sin(x); }

    [Node("std.math.cos", "Cosine", "Math", "Trig", Description = "cos(x), x in radians.")]
    public sealed class CosNode : UnaryMathNode { protected override double Op(double x) => Math.Cos(x); }

    [Node("std.math.tan", "Tangent", "Math", "Trig", Description = "tan(x), x in radians.")]
    public sealed class TanNode : UnaryMathNode { protected override double Op(double x) => Math.Tan(x); }

    public enum RoundMode { Nearest, Down, Up, TowardZero }

    [Node("std.math.round", "Round", "Math", "Util", Description = "Rounds a number to a number of decimals or to a multiple of a step.", Keywords = "floor ceiling ceil snap")]
    public sealed class RoundNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<double>("Value", "x", "Number", Access.Item, 0.0);
            AddInput<double>("Step", "S", "Round to a multiple of this value (e.g. 0.01, 5, 25)", Access.Item, 1.0);
            AddInput<RoundMode>("Mode", "M", "Nearest, Down, Up, TowardZero (0..3)", Access.Item, "Nearest");
            AddOutput<double>("Result", "R", "Rounded number");
        }

        protected override void Solve(SolveAccess da)
        {
            var x = da.Get<double>(0);
            var s = da.GetOrDefault(1, 1.0);
            if (s <= 0) s = 1;
            var mode = da.GetOrDefault(2, RoundMode.Nearest);
            var q = x / s;
            double r;
            switch (mode)
            {
                case RoundMode.Down: r = Math.Floor(q + 1e-12); break;
                case RoundMode.Up: r = Math.Ceiling(q - 1e-12); break;
                case RoundMode.TowardZero: r = Math.Truncate(q); break;
                default: r = Math.Round(q, MidpointRounding.AwayFromZero); break;
            }
            da.Set(0, Math.Round(r * s, 10));
        }
    }

    [Node("std.math.clamp", "Clamp", "Math", "Util", Description = "Limits a value to a domain.", Keywords = "limit bounds")]
    public sealed class ClampNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<double>("Value", "V", "Number", Access.Item, 0.0);
            AddInput<Interval>("Domain", "D", "Allowed range", Access.Item, new Interval(0, 1));
            AddOutput<double>("Result", "R", "Clamped value");
        }
        protected override void Solve(SolveAccess da)
        {
            var v = da.Get<double>(0); var d = da.Get<Interval>(1);
            da.Set(0, Math.Max(Math.Min(d.Min, d.Max), Math.Min(Math.Max(d.Min, d.Max), v)));
        }
    }

    [Node("std.math.mapvalue", "Map Value", "Math", "Util", Description = "Maps a value from a source domain to a target domain.", Keywords = "map scale normalize")]
    public sealed class RemapNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<double>("Value", "V", "Number", Access.Item, 0.5);
            AddInput<Interval>("Source", "S", "Source domain", Access.Item, new Interval(0, 1));
            AddInput<Interval>("Target", "T", "Target domain", Access.Item, new Interval(0, 100));
            AddOutput<double>("Result", "R", "Mapped value");
        }
        protected override void Solve(SolveAccess da)
        {
            var v = da.Get<double>(0); var s = da.Get<Interval>(1); var t = da.Get<Interval>(2);
            if (Math.Abs(s.Length) < 1e-15) throw new SkipIterationException("Source domain has zero length.");
            da.Set(0, t.ValueAt((v - s.Min) / s.Length));
        }
    }

    [Node("std.math.formula", "Formula", "Math", "Script", Description = "Evaluates a formula with variables x, y, z, a, b, c, ... e.g. 'x*2 + sin(y)'.", Keywords = "formula evaluate function")]
    public sealed class ExpressionNode : Node, IVariableInputs
    {
        private static readonly string[] Names = { "x", "y", "z", "a", "b", "c", "d", "u", "v", "w" };

        public int MinInputs => 1;
        public int MaxInputs => Names.Length + 1;

        protected override void DefinePorts()
        {
            AddInput<string>("Expression", "F", "Formula (invariant culture, '.' as decimal separator)", Access.Item, "x * 2");
            AddInput<double>("x", "x", "Variable x", Access.Item, null, optional: true);
            AddInput<double>("y", "y", "Variable y", Access.Item, null, optional: true);
            AddOutput<double>("Result", "R", "Result");
        }

        public InputPort CreateVariableInput(int index) => CreateInput<double>("v", "v", "Variable", Access.Item, null, true);

        protected override void RenameVariableInputs()
        {
            for (int i = 1; i < Inputs.Count; i++) { Inputs[i].Name = Names[i - 1]; Inputs[i].NickName = Names[i - 1]; Inputs[i].Description = "Variable " + Names[i - 1]; }
        }

        protected override void Solve(SolveAccess da)
        {
            var expr = da.Get<string>(0);
            var vars = new Dictionary<string, double>();
            for (int i = 1; i < Inputs.Count; i++)
            {
                if (da.TryGet<double>(i, out var v)) vars[Inputs[i].Name] = v;
                else if (Inputs[i].IsConnected) { da.Set(0, null); return; }   // connected but no value here: result is null, like the missing input
            }
            da.Set(0, ExpressionEvaluator.Evaluate(expr, vars));
        }
    }

    [Node("std.math.dividedomain", "Divide Domain", "Math", "Sequence", Description = "Divides a domain into N equal steps (N+1 values).", Keywords = "divide linspace")]
    public sealed class RangeNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Interval>("Domain", "D", "Domain", Access.Item, new Interval(0, 1));
            AddInput<int>("Steps", "N", "Number of steps", Access.Item, 10);
            AddOutput<double>("Values", "V", "Values", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var d = da.Get<Interval>(0); var n = da.Get<int>(1);
            if (n < 1) throw new SkipIterationException("Steps must be at least 1.");
            da.SetList(0, Enumerable.Range(0, n + 1).Select(i => d.ValueAt((double)i / n)));
        }
    }

    [Node("std.math.sequence", "Arithmetic Sequence", "Math", "Sequence", Description = "Arithmetic series: start, start+step, ...", Keywords = "sequence count")]
    public sealed class SeriesNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<double>("Start", "S", "First value", Access.Item, 0.0);
            AddInput<double>("Step", "N", "Step size", Access.Item, 1.0);
            AddInput<int>("Count", "C", "Number of values", Access.Item, 10);
            AddOutput<double>("Series", "S", "Values", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var s = da.Get<double>(0); var st = da.Get<double>(1); var c = da.Get<int>(2);
            if (c < 0) throw new SkipIterationException("Count must be >= 0.");
            da.SetList(0, Enumerable.Range(0, c).Select(i => s + i * st));
        }
    }

    [Node("std.math.cumulative", "Running Total", "Math", "Sequence", Description = "Cumulative sum of a list (starting with 0 optional).", Keywords = "accumulate prefix sum positions")]
    public sealed class RunningTotalNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<double>("Values", "V", "Numbers", Access.List);
            AddInput<bool>("Include Zero", "Z", "Start with 0", Access.Item, false);
            AddOutput<double>("Totals", "T", "Running totals", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.GetList<double>(0); var z = da.GetOrDefault(1, false);
            var res = new List<double>(); double s = 0;
            if (z) res.Add(0);
            foreach (var v in l) { s += v; res.Add(s); }
            da.SetList(0, res);
        }
    }

    [Node("std.math.random", "Random Numbers", "Math", "Sequence", Description = "Reproducible random numbers within a domain.", Keywords = "rnd noise")]
    public sealed class RandomNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Interval>("Domain", "D", "Value range", Access.Item, new Interval(0, 1));
            AddInput<int>("Count", "N", "Number of values", Access.Item, 10);
            AddInput<int>("Seed", "S", "Random seed", Access.Item, 1);
            AddInput<bool>("Integers", "I", "Only integers", Access.Item, false);
            AddOutput<double>("Values", "V", "Random values", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var d = da.Get<Interval>(0); var n = da.Get<int>(1); var r = new Random(da.Get<int>(2)); var ints = da.GetOrDefault(3, false);
            var res = new List<double>();
            for (int i = 0; i < n; i++)
            {
                var v = d.ValueAt(r.NextDouble());
                res.Add(ints ? Math.Round(v) : v);
            }
            da.SetList(0, res);
        }
    }

    [Node("std.math.statistics", "Statistics", "Math", "Util", Description = "Sum, average, min, max, median, count of a list.", Keywords = "sum average mean median count bounds total")]
    public sealed class StatisticsNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<double>("Values", "V", "Numbers", Access.List);
            AddOutput<double>("Sum", "S", "Sum");
            AddOutput<double>("Average", "Avg", "Arithmetic mean");
            AddOutput<double>("Minimum", "Min", "Smallest value");
            AddOutput<double>("Maximum", "Max", "Largest value");
            AddOutput<double>("Median", "Med", "Median");
            AddOutput<int>("Count", "N", "Number of values");
            AddOutput<Interval>("Bounds", "B", "Domain min..max");
        }
        protected override void Solve(SolveAccess da)
        {
            var l = da.GetList<double>(0);
            da.Set(5, l.Count);
            da.Set(0, l.Sum());
            if (l.Count == 0) return;
            da.Set(1, l.Average());
            da.Set(2, l.Min());
            da.Set(3, l.Max());
            var s = l.OrderBy(x => x).ToList();
            da.Set(4, s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2);
            da.Set(6, new Interval(s[0], s[s.Count - 1]));
        }
    }

    [Node("std.math.domain", "Domain From Bounds", "Math", "Domain", Description = "Domain from start and end.", Keywords = "interval")]
    public sealed class ConstructDomainNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<double>("Start", "A", "Start", Access.Item, 0.0);
            AddInput<double>("End", "B", "End", Access.Item, 1.0);
            AddOutput<Interval>("Domain", "D", "Domain");
        }
        protected override void Solve(SolveAccess da) => da.Set(0, new Interval(da.Get<double>(0), da.Get<double>(1)));
    }

    [Node("std.math.domainbounds", "Domain Bounds", "Math", "Domain", Description = "Start, end and length of a domain.", Keywords = "interval")]
    public sealed class DeconstructDomainNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<Interval>("Domain", "D", "Domain");
            AddOutput<double>("Start", "A", "Start");
            AddOutput<double>("End", "B", "End");
            AddOutput<double>("Length", "L", "End - Start");
        }
        protected override void Solve(SolveAccess da)
        {
            var d = da.Get<Interval>(0);
            da.Set(0, d.Min); da.Set(1, d.Max); da.Set(2, d.Length);
        }
    }

    [Node("std.math.constant", "Constant", "Math", "Util", Description = "Mathematical constants.", Keywords = "pi e tau golden")]
    public sealed class ConstantNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<double>("Factor", "F", "Multiplier", Access.Item, 1.0);
            AddOutput<double>("Pi", "π", "π * F");
            AddOutput<double>("Tau", "τ", "2π * F");
            AddOutput<double>("E", "e", "e * F");
            AddOutput<double>("Golden", "φ", "Golden ratio * F");
        }
        protected override void Solve(SolveAccess da)
        {
            var f = da.Get<double>(0);
            da.Set(0, Math.PI * f); da.Set(1, 2 * Math.PI * f); da.Set(2, Math.E * f); da.Set(3, (1 + Math.Sqrt(5)) / 2 * f);
        }
    }
}
