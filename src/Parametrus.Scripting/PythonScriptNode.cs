// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BigInteger = System.Numerics.BigInteger;
using System.Text;
using IronPython.Hosting;
using IronPython.Runtime;
using Microsoft.Scripting;
using Microsoft.Scripting.Hosting;
using Parametrus.Core.Data;
using Parametrus.Core.Geometry;
using Parametrus.Core.Graph;

namespace Parametrus.Scripting
{
    /// <summary>
    /// Python engine of the Python Script node: IronPython 3.4 (Apache-2.0), runs inside the Parametrus process.
    /// No Python installation and no host program needed; the same on Windows (net48/net8) and Linux.
    /// Built-in modules (math, re, sys, time, itertools, …) are available; the pure-Python standard library is not
    /// shipped – extra module folders can be added with PARAMETRUS_PYTHONPATH or a "python-lib" folder next to Parametrus.
    /// </summary>
    public static class PythonEngine
    {
        private static ScriptEngine _engine;
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, CompileResult> _cache = new Dictionary<string, CompileResult>();

        public static readonly string[] Keywords =
        {
            "False", "None", "True", "and", "as", "assert", "async", "await", "break", "class", "continue", "def", "del", "elif", "else",
            "except", "finally", "for", "from", "global", "if", "import", "in", "is", "lambda", "nonlocal", "not", "or", "pass",
            "raise", "return", "try", "while", "with", "yield",
        };

        /// <summary>Names put into every script scope (helpers and Parametrus types).</summary>
        public static readonly string[] Builtins = { "Print", "Warn", "Error", "Iteration", "Point3", "Vector3", "Line3", "Plane3", "Polyline3", "Interval", "DataTree", "DataPath" };

        public static ScriptEngine Engine
        {
            get
            {
                lock (Gate)
                {
                    if (_engine != null) return _engine;
                    var e = Python.CreateEngine();
                    e.Runtime.LoadAssembly(typeof(Point3).Assembly);     // "from Parametrus.Core.Geometry import …"
                    e.Runtime.LoadAssembly(typeof(ScriptNodeBase).Assembly);
                    var paths = e.GetSearchPaths().ToList();
                    var env = Parametrus.Core.Compat.LegacyNames.Env("PARAMETRUS_PYTHONPATH");
                    if (!string.IsNullOrWhiteSpace(env)) paths.AddRange(env.Split(Path.PathSeparator).Where(p => p.Length > 0));
                    try
                    {
                        var lib = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "python-lib");
                        if (Directory.Exists(lib)) paths.Add(lib);
                    }
                    catch { }
                    e.SetSearchPaths(paths);
                    return _engine = e;
                }
            }
        }

        public static string IsValidIdentifier(string s)
        {
            bool ok = !string.IsNullOrEmpty(s) && (char.IsLetter(s[0]) || s[0] == '_') && s.All(c => char.IsLetterOrDigit(c) || c == '_');
            if (!ok || Keywords.Contains(s)) return $"'{s}' is not a valid Python name.";
            if (Builtins.Contains(s)) return $"'{s}' is a reserved name in Python scripts.";
            return null;
        }

        private sealed class Listener : ErrorListener
        {
            public readonly CompileResult Result;
            public Listener(CompileResult r) { Result = r; }
            public override void ErrorReported(ScriptSource source, string message, SourceSpan span, int errorCode, Severity severity)
            {
                bool isErr = severity == Severity.Error || severity == Severity.FatalError;
                if (Result.Diagnostics.Contains((span.Start.Line, span.Start.Column, message, isErr))) return;   // IronPython may report twice
                Result.Diagnostics.Add((span.Start.Line, span.Start.Column, message, isErr));
                if (isErr) Result.Errors.Add($"Line {span.Start.Line}: {message}");
            }
        }

        /// <summary>Compiles the code (syntax check). Cached by source; the result's Code is set when it compiles.</summary>
        public static CompileResult Compile(string code)
        {
            code = (code ?? "").Replace("\r\n", "\n");
            lock (Gate) if (_cache.TryGetValue(code, out var c)) return c;
            var res = new CompileResult();
            var src = Engine.CreateScriptSourceFromString(code, "script", SourceCodeKind.Statements);
            try { res.Python = src.Compile(new Listener(res)); }
            catch (Exception ex) { res.Errors.Add(ex.Message); res.Diagnostics.Add((0, 0, ex.Message, true)); }
            if (res.Python == null && res.Errors.Count == 0) { res.Errors.Add("The code could not be compiled."); res.Diagnostics.Add((0, 0, res.Errors[0], true)); }
            lock (Gate) { if (_cache.Count > 200) _cache.Clear(); _cache[code] = res; }
            return res;
        }

        /// <summary>Runs compiled code in a new scope with the given variables; print() output goes to <paramref name="log"/>.</summary>
        public static ScriptScope Run(CompiledCode code, IDictionary<string, object> variables, StringBuilder log)
        {
            lock (Gate)
            {
                var e = Engine;
                var scope = e.CreateScope();
                foreach (var kv in variables) scope.SetVariable(kv.Key, kv.Value);
                using (var ms = new MemoryStream())
                {
                    e.Runtime.IO.SetOutput(ms, Encoding.UTF8);
                    e.Runtime.IO.SetErrorOutput(ms, Encoding.UTF8);
                    try { code.Execute(scope); }
                    finally
                    {
                        log.Append(Encoding.UTF8.GetString(ms.ToArray()));
                        e.Runtime.IO.RedirectToConsole();
                    }
                }
                return scope;
            }
        }

        /// <summary>"ZeroDivisionError: … (line 4)" for an exception raised by script code (innermost script line).</summary>
        public static string Describe(Exception ex)
        {
            var eo = Engine.GetService<ExceptionOperations>();
            string msg;
            try
            {
                eo.GetExceptionMessage(ex, out var message, out var typeName);
                msg = message != null && typeName != null && message.StartsWith(typeName, StringComparison.Ordinal) ? message : $"{typeName}: {message}";
            }
            catch { msg = $"{ex.GetType().Name}: {ex.Message}"; }
            try
            {
                var f = eo.GetStackFrames(ex)?.FirstOrDefault(fr => fr.GetFileName() == "script");
                if (f != null) msg += $" (line {f.GetFileLineNumber()})";
            }
            catch { }
            return msg;
        }

        /// <summary>Python values → Parametrus values (Python int/long/list/tuple/dict).</summary>
        public static object FromPython(object v)
        {
            switch (v)
            {
                case BigInteger b: return b >= int.MinValue && b <= int.MaxValue ? (object)(int)b : (double)b;
                case string _: return v;
                case PythonDictionary d: return d;
                case IList l when v is PythonList || v is PythonTuple: return l.Cast<object>().Select(FromPython).ToList();
                default: return v;
            }
        }

        /// <summary>Parametrus values → Python: lists become Python lists, everything else stays a .NET object.</summary>
        public static object ToPython(object v)
        {
            if (v is IList l && !(v is string) && !(v is DataTree))
            {
                var pl = new PythonList();
                foreach (var x in l) pl.append(x);
                return pl;
            }
            return v;
        }
    }

    [Node("script.python", "Python Script", "Script", "Code",
        Description = "Runs your own Python code (IronPython 3.4, built in – no Python installation needed). Inputs and outputs are defined in the " +
                      "code editor (double-click the node). Outputs are assigned like variables; print() writes to the Log output. " +
                      "The code runs with full rights on this PC.",
        Keywords = "code python py program custom formula expression script ironpython")]
    public sealed class PythonScriptNode : ScriptNodeBase
    {
        public const string DefaultCode =
            "# Inputs and outputs are variables with the port names.\n" +
            "# Example: a and b are numbers, result is an output.\n" +
            "result = a + b\n" +
            "print(\"a + b =\", result)\n";

        public PythonScriptNode() : base(DefaultCode) { }

        private CompileResult _compiled;
        public CompileResult LastCompile => _compiled;

        public override string Language => "Python";
        public override string HighlightingName => "Python";
        public override IReadOnlyCollection<string> ReservedNames => base.ReservedNames.Concat(PythonEngine.Builtins).Distinct().ToList();

        public override string EditorHelp =>
            "Type: object, double, int, bool, string, Point3, Vector3, Line3, Plane3, Polyline3, Interval or a full .NET name. " +
            "Inputs are converted to this type before the run.\n" +
            "Access: Item = one value per run, List = Python list, Tree = DataTree.\n\n" +
            "In the code: inputs are variables, outputs are assigned (result = …). print(…) writes to Log, Warn(…)/Error(…) mark the node. " +
            "Point3, Vector3, Line3, Plane3, Polyline3, Interval, DataTree are available without import; .NET via 'import System' / 'import clr'.\n\n" +
            "Engine: IronPython 3.4 built into Parametrus (Python 3.4 syntax, no installation, Windows and Linux). Modules math, re, " +
            "time, itertools work; json, random, datetime etc. need the standard library via PARAMETRUS_PYTHONPATH; no numpy.\n\n" +
            "The code runs with full rights on this computer (files, model).";

        public override string Signature(IList<ScriptParam> ins, IList<ScriptParam> outs) =>
            "inputs: " + (ins.Count == 0 ? "–" : string.Join(", ", ins.Select(i => $"{i.Name} ({ParamDescription(i)})"))) + "   →   " +
            string.Join(", ", outs.Select(o => o.Name)) + (outs.Count > 0 ? ", " : "") + "Log";

        protected override string ParamDescription(ScriptParam p)
        {
            var t = string.IsNullOrWhiteSpace(p.Type) ? "object" : p.Type.Trim();
            return p.Access == Access.Tree ? "DataTree" : p.Access == Access.List ? $"list of {t}" : t;
        }

        public override string ValidateName(string name) => PythonEngine.IsValidIdentifier(name);

        public override CompileResult Check(string code, IList<ScriptParam> ins, IList<ScriptParam> outs) => PythonEngine.Compile(code);

        protected override void OnScriptChanged() => _compiled = null;

        public CompileResult CompileNow() => _compiled = PythonEngine.Compile(Code);

        protected override void RunScript(SolveAccess da)
        {
            if (_compiled == null) CompileNow();
            if (!_compiled.Ok)
            {
                foreach (var e in _compiled.Errors.Take(5)) da.Error(e);
                return;
            }
            var warnings = new List<string>();
            var errors = new List<string>();
            var log = new StringBuilder();
            var vars = new Dictionary<string, object>
            {
                ["Print"] = new Action<object>(v => log.AppendLine(v is string s ? s : DisplayFormatter.Format(PythonEngine.FromPython(v)))),
                ["Warn"] = new Action<object>(v => warnings.Add(Convert.ToString(v))),
                ["Error"] = new Action<object>(v => errors.Add(Convert.ToString(v))),
                ["Iteration"] = da.Iteration,
                ["Point3"] = typeof(Point3), ["Vector3"] = typeof(Vector3), ["Line3"] = typeof(Line3), ["Plane3"] = typeof(Plane3),
                ["Polyline3"] = typeof(Polyline3), ["Interval"] = typeof(Interval), ["DataTree"] = typeof(DataTree), ["DataPath"] = typeof(DataPath),
            };
            // wrap .NET types so Python can call their constructors: Point3(1, 2, 3)
            foreach (var k in vars.Keys.ToList()) if (vars[k] is Type t) vars[k] = IronPython.Runtime.Types.DynamicHelpers.GetPythonTypeFromType(t);
            for (int i = 0; i < InputDefs.Count; i++) vars[InputDefs[i].Name] = PythonEngine.ToPython(ReadInput(da, i, InputDefs[i]));

            ScriptScope scope = null;
            try { scope = PythonEngine.Run(_compiled.Python, vars, log); }
            catch (SkipIterationException) { throw; }
            catch (Exception ex) { da.Error(PythonEngine.Describe(ex)); }
            foreach (var w in warnings) da.Warn(w);
            foreach (var e in errors) da.Error(e);
            if (scope != null)
                for (int o = 0; o < OutputDefs.Count; o++)
                    if (scope.TryGetVariable(OutputDefs[o].Name, out object v))
                        WriteOutput(da, o, OutputDefs[o], PythonEngine.FromPython(v));
            SetLog(da, log.ToString());
        }
    }
}
