// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parametrus.GhImport
{
    /// <summary>Small JSON writer for ordered dictionaries/lists (indent 1, like the reference script).</summary>
    public static class MiniJson
    {
        /// <summary>Shortest round-trip text of a double, always with a decimal point or exponent.</summary>
        public static string Repr(double d)
        {
            if (double.IsNaN(d)) return "nan";
            if (double.IsInfinity(d)) return d > 0 ? "inf" : "-inf";
            var s = d.ToString("R", CultureInfo.InvariantCulture);
            if (s.IndexOf('E') >= 0) return s.Replace('E', 'e');
            return s.IndexOf('.') >= 0 ? s : s + ".0";
        }

        public static string Write(object value)
        {
            var sb = new StringBuilder();
            WriteValue(sb, value, 0);
            return sb.ToString();
        }

        private static void Indent(StringBuilder sb, int level)
        {
            sb.Append('\n');
            sb.Append(' ', level);
        }

        private static void WriteValue(StringBuilder sb, object v, int level)
        {
            switch (v)
            {
                case null: sb.Append("null"); return;
                case string s: WriteString(sb, s); return;
                case bool b: sb.Append(b ? "true" : "false"); return;
                case int i: sb.Append(i.ToString(CultureInfo.InvariantCulture)); return;
                case long l: sb.Append(l.ToString(CultureInfo.InvariantCulture)); return;
                case double d: sb.Append(double.IsNaN(d) || double.IsInfinity(d) ? "null" : Repr(d)); return;
                case IDictionary<string, object> dict:
                    if (dict.Count == 0) { sb.Append("{}"); return; }
                    sb.Append('{');
                    bool first = true;
                    foreach (var kv in dict)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        Indent(sb, level + 1);
                        WriteString(sb, kv.Key);
                        sb.Append(": ");
                        WriteValue(sb, kv.Value, level + 1);
                    }
                    Indent(sb, level);
                    sb.Append('}');
                    return;
                case IEnumerable list:
                    var items = new List<object>();
                    foreach (var x in list) items.Add(x);
                    if (items.Count == 0) { sb.Append("[]"); return; }
                    sb.Append('[');
                    for (int k = 0; k < items.Count; k++)
                    {
                        if (k > 0) sb.Append(',');
                        Indent(sb, level + 1);
                        WriteValue(sb, items[k], level + 1);
                    }
                    Indent(sb, level);
                    sb.Append(']');
                    return;
            }
            WriteString(sb, Convert.ToString(v, CultureInfo.InvariantCulture));
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (var c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        /// <summary>Parses JSON: objects as ordered dictionaries, arrays as lists, numbers as double.</summary>
        public static object Parse(string text)
        {
            int p = 0;
            var v = Value(text, ref p);
            Ws(text, ref p);
            if (p != text.Length) throw new FormatException("Unexpected text after JSON value.");
            return v;
        }

        private static void Ws(string s, ref int p) { while (p < s.Length && char.IsWhiteSpace(s[p])) p++; }

        private static object Value(string s, ref int p)
        {
            Ws(s, ref p);
            if (p >= s.Length) throw new FormatException("Unexpected end of JSON.");
            char c = s[p];
            if (c == '{')
            {
                var d = new Dictionary<string, object>();
                p++; Ws(s, ref p);
                if (p < s.Length && s[p] == '}') { p++; return d; }
                while (true)
                {
                    Ws(s, ref p);
                    if (p >= s.Length || s[p] != '"') throw new FormatException("Key expected.");
                    var k = Text(s, ref p);
                    Ws(s, ref p);
                    if (p >= s.Length || s[p] != ':') throw new FormatException("':' expected.");
                    p++;
                    d[k] = Value(s, ref p);
                    Ws(s, ref p);
                    if (p < s.Length && s[p] == ',') { p++; continue; }
                    if (p < s.Length && s[p] == '}') { p++; return d; }
                    throw new FormatException("',' or '}' expected.");
                }
            }
            if (c == '[')
            {
                var l = new List<object>();
                p++; Ws(s, ref p);
                if (p < s.Length && s[p] == ']') { p++; return l; }
                while (true)
                {
                    l.Add(Value(s, ref p));
                    Ws(s, ref p);
                    if (p < s.Length && s[p] == ',') { p++; continue; }
                    if (p < s.Length && s[p] == ']') { p++; return l; }
                    throw new FormatException("',' or ']' expected.");
                }
            }
            if (c == '"') return Text(s, ref p);
            if (string.CompareOrdinal(s, p, "true", 0, 4) == 0) { p += 4; return true; }
            if (string.CompareOrdinal(s, p, "false", 0, 5) == 0) { p += 5; return false; }
            if (string.CompareOrdinal(s, p, "null", 0, 4) == 0) { p += 4; return null; }
            int st = p;
            while (p < s.Length && "+-0123456789.eE".IndexOf(s[p]) >= 0) p++;
            if (p == st) throw new FormatException($"Unexpected character '{c}'.");
            return double.Parse(s.Substring(st, p - st), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        private static string Text(string s, ref int p)
        {
            var sb = new StringBuilder();
            p++;
            while (p < s.Length && s[p] != '"')
            {
                char c = s[p++];
                if (c != '\\') { sb.Append(c); continue; }
                if (p >= s.Length) break;
                char e = s[p++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u': sb.Append((char)Convert.ToInt32(s.Substring(p, 4), 16)); p += 4; break;
                    default: sb.Append(e); break;
                }
            }
            if (p >= s.Length) throw new FormatException("Unterminated string.");
            p++;
            return sb.ToString();
        }
    }
}
