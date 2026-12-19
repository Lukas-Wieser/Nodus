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
using System.Text.RegularExpressions;
using Parametrus.Core.Data;
using Parametrus.Core.Graph;

namespace Parametrus.Nodes.Standard
{
    [Node("std.text.combine", "Combine Text", "Text", "Build", Description = "Joins the texts A, B, ... into one.", Keywords = "join append string +")]
    public sealed class ConcatenateNode : Node, IVariableInputs
    {
        public int MinInputs => 1;
        public int MaxInputs => 26;

        protected override void DefinePorts()
        {
            AddInput<string>("A", "A", "Text", Access.Item, null, optional: true);
            AddInput<string>("B", "B", "Text", Access.Item, null, optional: true);
            AddOutput<string>("Result", "R", "Concatenated text");
        }

        public InputPort CreateVariableInput(int index) => CreateInput<string>("T", "T", "Text", Access.Item, null, true);

        protected override void RenameVariableInputs()
        {
            for (int i = 0; i < Inputs.Count; i++) { var n = ((char)('A' + i)).ToString(); Inputs[i].Name = n; Inputs[i].NickName = n; }
        }

        protected override void Solve(SolveAccess da)
        {
            da.Set(0, string.Concat(Enumerable.Range(0, Inputs.Count).Select(i => da.GetOrDefault<string>(i, ""))));
        }
    }

    [Node("std.text.join", "Join Text", "Text", "Build", Description = "Joins a list of texts with a separator.", Keywords = "implode concatenate separator")]
    public sealed class JoinTextNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<string>("Texts", "T", "Texts", Access.List);
            AddInput<string>("Separator", "S", "Separator", Access.Item, ", ");
            AddOutput<string>("Result", "R", "Joined text");
        }
        protected override void Solve(SolveAccess da) => da.Set(0, string.Join(da.GetOrDefault("Separator", ""), da.GetList<string>(0).Select(s => s ?? "")));
    }

    [Node("std.text.split", "Split Text", "Text", "Modify", Description = "Splits a text at any of the separator characters.", Keywords = "explode tokenize")]
    public sealed class SplitTextNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<string>("Text", "T", "Text");
            AddInput<string>("Separators", "S", "Separator characters (use \\n for newline, \\t for tab)", Access.Item, ",");
            AddInput<bool>("Remove Empty", "E", "Remove empty fragments", Access.Item, false);
            AddOutput<string>("Fragments", "F", "Parts", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var sep = da.GetOrDefault("Separators", ",").Replace("\\n", "\n").Replace("\\t", "\t").Replace("\\r", "\r");
            var opt = da.GetOrDefault(2, false) ? StringSplitOptions.RemoveEmptyEntries : StringSplitOptions.None;
            da.SetList(0, da.Get<string>(0).Split(sep.ToCharArray(), opt));
        }
    }

    [Node("std.text.replace", "Replace Text", "Text", "Modify", Description = "Replaces occurrences of a text (optionally as regular expression).", Keywords = "substitute regex")]
    public sealed class ReplaceTextNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<string>("Text", "T", "Text");
            AddInput<string>("Find", "F", "Text to find");
            AddInput<string>("Replace", "R", "Replacement", Access.Item, "");
            AddInput<bool>("Regex", "X", "Treat Find as regular expression", Access.Item, false);
            AddOutput<string>("Result", "R", "Result");
        }
        protected override void Solve(SolveAccess da)
        {
            var t = da.Get<string>(0); var f = da.Get<string>(1); var r = da.GetOrDefault(2, "") ?? "";
            da.Set(0, da.GetOrDefault(3, false) ? Regex.Replace(t, f, r) : t.Replace(f, r));
        }
    }

    [Node("std.text.format", "Format Text", "Text", "Build", Description = "Composite format: 'Beam {0} L={1:0.0}' with values 0, 1, ... (invariant culture).", Keywords = "string format template placeholder")]
    public sealed class FormatTextNode : Node, IVariableInputs
    {
        public int MinInputs => 1;
        public int MaxInputs => 21;

        protected override void DefinePorts()
        {
            AddInput<string>("Format", "F", "Format pattern", Access.Item, "{0}");
            AddInput<object>("0", "0", "Value 0", Access.Item, null, optional: true);
            AddInput<object>("1", "1", "Value 1", Access.Item, null, optional: true);
            AddOutput<string>("Text", "T", "Formatted text");
        }

        public InputPort CreateVariableInput(int index) => CreateInput<object>("v", "v", "Value", Access.Item, null, true);

        protected override void RenameVariableInputs()
        {
            for (int i = 1; i < Inputs.Count; i++) { Inputs[i].Name = (i - 1).ToString(CultureInfo.InvariantCulture); Inputs[i].NickName = Inputs[i].Name; Inputs[i].Description = "Value " + Inputs[i].Name; }
        }

        protected override void Solve(SolveAccess da)
        {
            var args = Enumerable.Range(1, Inputs.Count - 1).Select(i => da.GetRaw(i)).ToArray();
            da.Set(0, string.Format(CultureInfo.InvariantCulture, da.Get<string>(0), args));
        }
    }

    [Node("std.text.info", "Text Info", "Text", "Info", Description = "Length and tests of a text.", Keywords = "length contains starts ends")]
    public sealed class TextInfoNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<string>("Text", "T", "Text");
            AddInput<string>("Search", "S", "Search text", Access.Item, null, optional: true);
            AddInput<bool>("Case Sensitive", "C", "Case sensitive search", Access.Item, true);
            AddOutput<int>("Length", "L", "Number of characters");
            AddOutput<bool>("Contains", "C", "Text contains Search");
            AddOutput<bool>("Starts With", "S", "Text starts with Search");
            AddOutput<bool>("Ends With", "E", "Text ends with Search");
            AddOutput<int>("Index", "i", "First index of Search (-1 if missing)");
        }
        protected override void Solve(SolveAccess da)
        {
            var t = da.Get<string>(0);
            da.Set(0, t.Length);
            if (!da.TryGet<string>(1, out var s) || s == null) return;
            var cmp = da.GetOrDefault(2, true) ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            da.Set(1, t.IndexOf(s, cmp) >= 0);
            da.Set(2, t.StartsWith(s, cmp));
            da.Set(3, t.EndsWith(s, cmp));
            da.Set(4, t.IndexOf(s, cmp));
        }
    }

    public enum TextCase { Upper, Lower, Title, Trim }

    [Node("std.text.case", "Change Case", "Text", "Modify", Description = "Upper, lower, title case or trim.", Keywords = "upper lower trim capital")]
    public sealed class TextCaseNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<string>("Text", "T", "Text");
            AddInput<TextCase>("Mode", "M", "Upper, Lower, Title, Trim", Access.Item, "Upper");
            AddOutput<string>("Result", "R", "Result");
        }
        protected override void Solve(SolveAccess da)
        {
            var t = da.Get<string>(0);
            switch (da.GetOrDefault(1, TextCase.Upper))
            {
                case TextCase.Lower: da.Set(0, t.ToLowerInvariant()); break;
                case TextCase.Title: da.Set(0, CultureInfo.InvariantCulture.TextInfo.ToTitleCase(t.ToLowerInvariant())); break;
                case TextCase.Trim: da.Set(0, t.Trim()); break;
                default: da.Set(0, t.ToUpperInvariant()); break;
            }
        }
    }

    [Node("std.text.substring", "Substring", "Text", "Modify", Description = "Part of a text.", Keywords = "slice mid left right")]
    public sealed class SubstringNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<string>("Text", "T", "Text");
            AddInput<int>("Start", "S", "Start index (negative = from end)", Access.Item, 0);
            AddInput<int>("Length", "L", "Length (-1 = to end)", Access.Item, -1);
            AddOutput<string>("Result", "R", "Substring");
        }
        protected override void Solve(SolveAccess da)
        {
            var t = da.Get<string>(0); var s = da.Get<int>(1); var l = da.Get<int>(2);
            if (s < 0) s += t.Length; s = Math.Max(0, Math.Min(t.Length, s));
            if (l < 0 || s + l > t.Length) l = t.Length - s;
            da.Set(0, t.Substring(s, l));
        }
    }

    [Node("std.text.regex", "Regex Match", "Text", "Info", Description = "Matches a regular expression; returns success, match and groups.", Keywords = "regular expression pattern parse")]
    public sealed class RegexMatchNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<string>("Text", "T", "Text");
            AddInput<string>("Pattern", "P", "Regular expression", Access.Item, "\\d+");
            AddOutput<bool>("Success", "S", "Pattern found");
            AddOutput<string>("Matches", "M", "All matches", Access.List);
            AddOutput<string>("Groups", "G", "Groups of the first match", Access.List);
        }
        protected override void Solve(SolveAccess da)
        {
            var t = da.Get<string>(0);
            var r = new Regex(da.Get<string>(1));
            var ms = r.Matches(t).Cast<Match>().ToList();
            da.Set(0, ms.Count > 0);
            da.SetList(1, ms.Select(m => m.Value));
            da.SetList(2, ms.Count > 0 ? ms[0].Groups.Cast<Group>().Skip(1).Select(g => g.Value) : Enumerable.Empty<string>());
        }
    }

    [Node("std.text.tonumber", "Text To Number", "Text", "Convert", Description = "Parses a number (accepts '.' and ',' as decimal separator).", Keywords = "parse double convert")]
    public sealed class TextToNumberNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<string>("Text", "T", "Text");
            AddOutput<double>("Number", "N", "Parsed number");
            AddOutput<bool>("Valid", "V", "Parsing succeeded");
        }
        protected override void Solve(SolveAccess da)
        {
            var t = da.Get<string>(0).Trim();
            var ok = double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                  || double.TryParse(t.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out d);
            if (ok) da.Set(0, d);
            da.Set(1, ok);
        }
    }

    [Node("std.text.fromnumber", "Number To Text", "Text", "Convert", Description = "Formats a number, e.g. '0.00', 'F1', '000'.", Keywords = "format string convert")]
    public sealed class NumberToTextNode : Node
    {
        protected override void DefinePorts()
        {
            AddInput<double>("Number", "N", "Number");
            AddInput<string>("Format", "F", ".NET numeric format", Access.Item, "0.##");
            AddInput<string>("Culture", "C", "Culture name (empty = invariant, e.g. de-AT)", Access.Item, "");
            AddOutput<string>("Text", "T", "Formatted text");
        }
        protected override void Solve(SolveAccess da)
        {
            var c = da.GetOrDefault(2, "");
            var ci = string.IsNullOrWhiteSpace(c) ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(c);
            da.Set(0, da.Get<double>(0).ToString(da.GetOrDefault(1, "0.##"), ci));
        }
    }
}
