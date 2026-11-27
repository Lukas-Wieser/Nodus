// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Nodus.Nodes.Standard
{
    /// <summary>
    /// Small recursive-descent expression evaluator.
    /// Supports + - * / % ^, unary -, comparisons (&lt; &gt; &lt;= &gt;= == !=), &amp;&amp; ||, !,
    /// functions (sin, cos, tan, asin, acos, atan, atan2, sqrt, abs, floor, ceil, round, ln, log, exp, min, max, pow, if, clamp)
    /// and constants (pi, e). Angles are radians. Variables are case-insensitive.
    /// </summary>
    public sealed class ExpressionEvaluator
    {
        private readonly string _src;
        private int _pos;
        private readonly IReadOnlyDictionary<string, double> _vars;

        private ExpressionEvaluator(string src, IReadOnlyDictionary<string, double> vars)
        {
            _src = src ?? "";
            _vars = vars;
        }

        public static double Evaluate(string expression, IReadOnlyDictionary<string, double> variables = null)
        {
            var vars = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            if (variables != null) foreach (var kv in variables) vars[kv.Key] = kv.Value;
            var e = new ExpressionEvaluator(expression, vars);
            var v = e.ParseOr();
            e.SkipWs();
            if (e._pos < e._src.Length) throw new FormatException($"Unexpected '{e._src[e._pos]}' at position {e._pos + 1}.");
            return v;
        }

        private void SkipWs() { while (_pos < _src.Length && char.IsWhiteSpace(_src[_pos])) _pos++; }

        private bool Match(string tok)
        {
            SkipWs();
            if (string.CompareOrdinal(_src, _pos, tok, 0, tok.Length) == 0)
            {
                _pos += tok.Length;
                return true;
            }
            return false;
        }

        private static bool B(double v) => Math.Abs(v) > 1e-12;

        private double ParseOr()
        {
            var l = ParseAnd();
            while (Match("||")) { var r = ParseAnd(); l = B(l) || B(r) ? 1 : 0; }
            return l;
        }

        private double ParseAnd()
        {
            var l = ParseCompare();
            while (Match("&&")) { var r = ParseCompare(); l = B(l) && B(r) ? 1 : 0; }
            return l;
        }

        private double ParseCompare()
        {
            var l = ParseAdd();
            while (true)
            {
                if (Match("<=")) l = l <= ParseAdd() ? 1 : 0;
                else if (Match(">=")) l = l >= ParseAdd() ? 1 : 0;
                else if (Match("==")) l = Math.Abs(l - ParseAdd()) < 1e-9 ? 1 : 0;
                else if (Match("!=")) l = Math.Abs(l - ParseAdd()) >= 1e-9 ? 1 : 0;
                else if (Match("<")) l = l < ParseAdd() ? 1 : 0;
                else if (Match(">")) l = l > ParseAdd() ? 1 : 0;
                else return l;
            }
        }

        private double ParseAdd()
        {
            var l = ParseMul();
            while (true)
            {
                if (Match("+")) l += ParseMul();
                else if (Match("-")) l -= ParseMul();
                else return l;
            }
        }

        private double ParseMul()
        {
            var l = ParseUnary();
            while (true)
            {
                if (Match("*")) l *= ParseUnary();
                else if (Match("/")) l /= ParseUnary();
                else if (Match("%")) { var r = ParseUnary(); l = l - r * Math.Floor(l / r); }
                else return l;
            }
        }

        private double ParseUnary()
        {
            if (Match("-")) return -ParseUnary();
            if (Match("+")) return ParseUnary();
            if (Match("!")) return B(ParseUnary()) ? 0 : 1;
            return ParsePow();
        }

        private double ParsePow()
        {
            var b = ParsePrimary();
            if (Match("^")) return Math.Pow(b, ParseUnary()); // right associative
            return b;
        }

        private double ParsePrimary()
        {
            SkipWs();
            if (_pos >= _src.Length) throw new FormatException("Unexpected end of expression.");
            char c = _src[_pos];
            if (c == '(')
            {
                _pos++;
                var v = ParseOr();
                if (!Match(")")) throw new FormatException("Missing ')'.");
                return v;
            }
            if (char.IsDigit(c) || c == '.')
            {
                int start = _pos;
                while (_pos < _src.Length && (char.IsDigit(_src[_pos]) || _src[_pos] == '.')) _pos++;
                if (_pos < _src.Length && (_src[_pos] == 'e' || _src[_pos] == 'E'))
                {
                    int save = _pos;
                    _pos++;
                    if (_pos < _src.Length && (_src[_pos] == '+' || _src[_pos] == '-')) _pos++;
                    if (_pos < _src.Length && char.IsDigit(_src[_pos])) { while (_pos < _src.Length && char.IsDigit(_src[_pos])) _pos++; }
                    else _pos = save;
                }
                return double.Parse(_src.Substring(start, _pos - start), CultureInfo.InvariantCulture);
            }
            if (char.IsLetter(c) || c == '_')
            {
                int start = _pos;
                while (_pos < _src.Length && (char.IsLetterOrDigit(_src[_pos]) || _src[_pos] == '_')) _pos++;
                var name = _src.Substring(start, _pos - start);
                if (Match("("))
                {
                    var args = new List<double>();
                    if (!Match(")"))
                    {
                        do { args.Add(ParseOr()); } while (Match(","));
                        if (!Match(")")) throw new FormatException($"Missing ')' after arguments of {name}.");
                    }
                    return Call(name.ToLowerInvariant(), args);
                }
                if (_vars.TryGetValue(name, out var val)) return val;
                switch (name.ToLowerInvariant())
                {
                    case "pi": return Math.PI;
                    case "e": return Math.E;
                    case "true": return 1;
                    case "false": return 0;
                }
                throw new FormatException($"Unknown variable '{name}'.");
            }
            throw new FormatException($"Unexpected '{c}' at position {_pos + 1}.");
        }

        private static double Call(string f, List<double> a)
        {
            void N(int n) { if (a.Count != n) throw new FormatException($"{f}() expects {n} argument(s)."); }
            switch (f)
            {
                case "sin": N(1); return Math.Sin(a[0]);
                case "cos": N(1); return Math.Cos(a[0]);
                case "tan": N(1); return Math.Tan(a[0]);
                case "asin": N(1); return Math.Asin(a[0]);
                case "acos": N(1); return Math.Acos(a[0]);
                case "atan": N(1); return Math.Atan(a[0]);
                case "atan2": N(2); return Math.Atan2(a[0], a[1]);
                case "sqrt": N(1); return Math.Sqrt(a[0]);
                case "abs": N(1); return Math.Abs(a[0]);
                case "floor": N(1); return Math.Floor(a[0]);
                case "ceil": N(1); return Math.Ceiling(a[0]);
                case "round":
                    if (a.Count == 1) return Math.Round(a[0], MidpointRounding.AwayFromZero);
                    N(2); return Math.Round(a[0], (int)a[1], MidpointRounding.AwayFromZero);
                case "ln": N(1); return Math.Log(a[0]);
                case "log": if (a.Count == 2) return Math.Log(a[0], a[1]); N(1); return Math.Log10(a[0]);
                case "exp": N(1); return Math.Exp(a[0]);
                case "pow": N(2); return Math.Pow(a[0], a[1]);
                case "min": if (a.Count == 0) throw new FormatException("min() needs arguments."); { var m = a[0]; foreach (var x in a) m = Math.Min(m, x); return m; }
                case "max": if (a.Count == 0) throw new FormatException("max() needs arguments."); { var m = a[0]; foreach (var x in a) m = Math.Max(m, x); return m; }
                case "if": N(3); return B(a[0]) ? a[1] : a[2];
                case "clamp": N(3); return Math.Max(a[1], Math.Min(a[2], a[0]));
                case "deg": N(1); return a[0] * 180.0 / Math.PI;
                case "rad": N(1); return a[0] * Math.PI / 180.0;
                case "sign": N(1); return Math.Sign(a[0]);
                default: throw new FormatException($"Unknown function '{f}'.");
            }
        }
    }
}
