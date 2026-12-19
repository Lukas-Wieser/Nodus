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
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Parametrus.Core.Data;
using Parametrus.Core.Geometry;
using Parametrus.Core.Graph;

namespace Parametrus.Scripting
{
    /// <summary>One input or output of a script node.</summary>
    public sealed class ScriptParam
    {
        public string Name { get; set; } = "x";
        /// <summary>Type alias (object, double, int, bool, string, Point3, Vector3, Line3, Plane3, Polyline3, Interval) or a full .NET type name.</summary>
        public string Type { get; set; } = "object";
        public Access Access { get; set; } = Access.Item;

        public ScriptParam Clone() => new ScriptParam { Name = Name, Type = Type, Access = Access };
    }

    /// <summary>Base class of the generated script class: helpers available inside the code.</summary>
    public abstract class ScriptBase
    {
        internal readonly StringBuilder LogText = new StringBuilder();
        internal readonly List<string> Warnings = new List<string>();
        internal readonly List<string> Errors = new List<string>();

        /// <summary>Writes a line to the Log output.</summary>
        protected void Print(object value) => LogText.AppendLine(value is string s ? s : DisplayFormatter.Format(value));
        protected void Print(string format, params object[] args) => LogText.AppendLine(string.Format(CultureInfo.InvariantCulture, format, args));
        /// <summary>Shows a warning on the node (orange).</summary>
        protected void Warn(string text) => Warnings.Add(text);
        /// <summary>Shows an error on the node (red).</summary>
        protected void Error(string text) => Errors.Add(text);
        /// <summary>Iteration index (0 for the first set of inputs).</summary>
        public int Iteration { get; internal set; }
    }

    public sealed class CompileResult
    {
        public Type ScriptType;
        public MethodInfo Run;
        public List<string> Errors = new List<string>();
        public List<(int Line, int Column, string Message, bool IsError)> Diagnostics = new List<(int, int, string, bool)>();
        /// <summary>Compiled code of a Python script.</summary>
        public Microsoft.Scripting.Hosting.CompiledCode Python;
        public bool Ok => ScriptType != null || Python != null;
    }

    /// <summary>Compiles script code with Roslyn. Results are cached by source hash.</summary>
    public static class ScriptCompiler
    {
        private static readonly Dictionary<string, CompileResult> _cache = new Dictionary<string, CompileResult>();
        private static List<MetadataReference> _refs;
        private static int _refAssemblyCount;

        public static readonly string[] TypeAliases = { "object", "double", "int", "bool", "string", "Point3", "Vector3", "Line3", "Plane3", "Polyline3", "Interval" };

        /// <summary>Code after this line becomes class members (helper methods, nested classes).</summary>
        public const string MembersMarker = "// ---- members ----";

        public static string CSharpType(ScriptParam p)
        {
            var t = string.IsNullOrWhiteSpace(p.Type) ? "object" : p.Type.Trim();
            if (p.Access == Access.Tree) return "DataTree";
            return p.Access == Access.List ? $"List<{t}>" : t;
        }

        public static Type ResolveType(string name)
        {
            switch ((name ?? "object").Trim())
            {
                case "object": case "": return typeof(object);
                case "double": return typeof(double);
                case "int": return typeof(int);
                case "bool": return typeof(bool);
                case "string": return typeof(string);
                case "Point3": return typeof(Point3);
                case "Vector3": return typeof(Vector3);
                case "Line3": return typeof(Line3);
                case "Plane3": return typeof(Plane3);
                case "Polyline3": return typeof(Polyline3);
                case "Interval": return typeof(Interval);
            }
            var t = Type.GetType(name, false);
            if (t != null) return t;
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try { t = a.GetType(name, false); } catch { t = null; }
                if (t != null) return t;
            }
            return null;
        }

        public static string IsValidIdentifier(string s) =>
            SyntaxFacts.IsValidIdentifier(s) && SyntaxFacts.GetKeywordKind(s) == SyntaxKind.None ? null : $"'{s}' is not a valid C# name.";

        /// <summary>Builds the full source. User "using" lines at the top are moved out of the method (line numbers stay).</summary>
        public static string BuildSource(string code, IList<ScriptParam> inputs, IList<ScriptParam> outputs)
        {
            var lines = (code ?? "").Replace("\r\n", "\n").Split('\n');
            var usings = new List<string>();
            for (int i = 0; i < lines.Length; i++)
            {
                var t = lines[i].Trim();
                if (t.StartsWith("using ", StringComparison.Ordinal) && t.EndsWith(";", StringComparison.Ordinal) && !t.Contains("(")) { usings.Add(t); lines[i] = ""; }
                else if (t.Length > 0 && !t.StartsWith("//", StringComparison.Ordinal)) break;
            }
            var sb = new StringBuilder();
            foreach (var u in new[] { "using System;", "using System.Collections.Generic;", "using System.Linq;", "using System.Text;", "using Parametrus.Core.Data;", "using Parametrus.Core.Geometry;" })
                sb.AppendLine(u);
            foreach (var u in usings) sb.AppendLine(u);
            sb.AppendLine("public sealed class __ParametrusScript : Parametrus.Scripting.ScriptBase");
            sb.AppendLine("{");
            foreach (var o in outputs) sb.AppendLine($"    public object {o.Name};");
            sb.Append("    public void __Run(");
            sb.Append(string.Join(", ", inputs.Select(i => $"{CSharpType(i)} {i.Name}")));
            sb.AppendLine(")");
            sb.AppendLine("    {");
            // optional class members (methods, nested classes) after a "// ---- members ----" line
            int m = Array.FindIndex(lines, l => l.Trim().StartsWith(MembersMarker, StringComparison.OrdinalIgnoreCase));
            var body = m < 0 ? lines : lines.Take(m).ToArray();
            sb.AppendLine("#line 1 \"script\"");
            sb.AppendLine(string.Join("\n", body));
            sb.AppendLine("#line default");
            sb.AppendLine("    }");
            if (m >= 0)
            {
                sb.AppendLine($"#line {m + 2} \"script\"");
                sb.AppendLine(string.Join("\n", lines.Skip(m + 1)));
                sb.AppendLine("#line default");
            }
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static List<MetadataReference> References()
        {
            var asms = AppDomain.CurrentDomain.GetAssemblies();
            if (_refs != null && asms.Length == _refAssemblyCount) return _refs;
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void AddAsm(Assembly a)
            {
                try { if (!a.IsDynamic && !string.IsNullOrEmpty(a.Location) && File.Exists(a.Location)) paths.Add(a.Location); } catch { }
            }
            foreach (var a in asms)
            {
                AddAsm(a);
                // pull in direct references too (e.g. Tekla.Structures.Model via Parametrus.Tekla)
                try { foreach (var r in a.GetReferencedAssemblies()) { try { AddAsm(Assembly.Load(r)); } catch { } } } catch { }
            }
            // .NET (Core) hosts: the framework is in the trusted platform assemblies list
            if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
                foreach (var p in tpa.Split(Path.PathSeparator)) if (p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) paths.Add(p);
            var refs = new List<MetadataReference>();
            foreach (var p in paths)
            {
                try { refs.Add(MetadataReference.CreateFromFile(p)); } catch { }
            }
            _refs = refs;
            _refAssemblyCount = AppDomain.CurrentDomain.GetAssemblies().Length;
            return refs;
        }

        public static CompileResult Compile(string source)
        {
            string key;
            using (var sha = SHA256.Create()) key = Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(source)));
            lock (_cache) if (_cache.TryGetValue(key, out var c)) return c;

            var res = new CompileResult();
            var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest));
            var comp = CSharpCompilation.Create("ParametrusScript_" + key.Substring(0, 8).Replace('/', '_').Replace('+', '_'),
                new[] { tree }, References(),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release, allowUnsafe: false));
            using (var ms = new MemoryStream())
            {
                var emit = comp.Emit(ms);
                foreach (var d in emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error || d.Severity == DiagnosticSeverity.Warning))
                {
                    var span = d.Location.GetMappedLineSpan();
                    bool inScript = span.Path == "script";
                    int line = inScript ? span.StartLinePosition.Line + 1 : 0, col = span.StartLinePosition.Character + 1;
                    var isErr = d.Severity == DiagnosticSeverity.Error;
                    res.Diagnostics.Add((line, col, d.GetMessage(CultureInfo.InvariantCulture), isErr));
                    if (isErr) res.Errors.Add(line > 0 ? $"Line {line}: {d.GetMessage(CultureInfo.InvariantCulture)}" : d.GetMessage(CultureInfo.InvariantCulture));
                }
                if (emit.Success)
                {
                    var asm = Assembly.Load(ms.ToArray());
                    res.ScriptType = asm.GetType("__ParametrusScript");
                    res.Run = res.ScriptType?.GetMethod("__Run");
                }
            }
            lock (_cache) _cache[key] = res;
            return res;
        }
    }

    /// <summary>Common part of the script nodes (C#, Python): code, user-defined ports, persistence, value conversion.
    /// Ports depend on the saved state (IDynamicPorts), so the serializer restores the state before input values.</summary>
    public abstract class ScriptNodeBase : Node, IDynamicPorts
    {
        public string Code { get; private set; }
        public List<ScriptParam> InputDefs { get; } = new List<ScriptParam> { new ScriptParam { Name = "a", Type = "double" }, new ScriptParam { Name = "b", Type = "double" } };
        public List<ScriptParam> OutputDefs { get; } = new List<ScriptParam> { new ScriptParam { Name = "result" } };

        /// <summary>Set by the host for scripts from files that were not confirmed by the user.</summary>
        public bool Blocked { get; set; }

        protected readonly StringBuilder Log = new StringBuilder();

        protected ScriptNodeBase(string defaultCode) { Code = defaultCode; }

        // ---- language specific parts (also used by the code editor)

        /// <summary>Language name shown in titles ("C#", "Python").</summary>
        public abstract string Language { get; }
        /// <summary>AvaloniaEdit highlighting definition name.</summary>
        public abstract string HighlightingName { get; }
        /// <summary>Short help shown in the editor next to the ports.</summary>
        public abstract string EditorHelp { get; }
        /// <summary>One line describing how inputs/outputs appear in the code.</summary>
        public abstract string Signature(IList<ScriptParam> inputs, IList<ScriptParam> outputs);
        /// <summary>Null when the name can be used for a port, else the reason.</summary>
        public abstract string ValidateName(string name);
        /// <summary>Names a port may not have.</summary>
        public virtual IReadOnlyCollection<string> ReservedNames => new[] { "Log", "Print", "Warn", "Error" };
        /// <summary>Compiles the code without running it (editor check).</summary>
        public abstract CompileResult Check(string code, IList<ScriptParam> inputs, IList<ScriptParam> outputs);
        /// <summary>Runs the script for one set of inputs.</summary>
        protected abstract void RunScript(SolveAccess da);
        /// <summary>Called after code or ports changed (drop cached compilations).</summary>
        protected virtual void OnScriptChanged() { }

        protected override void DefinePorts() => BuildPorts();

        private void BuildPorts()
        {
            Inputs.Clear();
            Outputs.Clear();
            foreach (var p in InputDefs ?? new List<ScriptParam> { new ScriptParam { Name = "a", Type = "double" }, new ScriptParam { Name = "b", Type = "double" } })
                AddInput(PortType(p), p.Name, p.Name, $"{ParamDescription(p)} – script input", p.Access, null, optional: true);
            foreach (var p in OutputDefs ?? new List<ScriptParam> { new ScriptParam { Name = "result" } })
                AddOutput(PortType(p), p.Name, p.Name, "Script output", p.Access);
            AddOutput<string>("Log", "Log", "Text written with Print()", Access.Item);
        }

        protected virtual string ParamDescription(ScriptParam p) => ScriptCompiler.CSharpType(p);

        private static Type PortType(ScriptParam p) => p.Access == Access.Tree ? typeof(object) : (ScriptCompiler.ResolveType(p.Type) ?? typeof(object));

        /// <summary>Changes code and ports. Wires are kept by port name; the caller must re-create the editor view.</summary>
        public void SetScript(string code, IEnumerable<ScriptParam> inputs, IEnumerable<ScriptParam> outputs)
        {
            var g = Graph;
            var inWires = g?.Wires.Where(w => w.Target.Owner == this).Select(w => (w.Source, w.Target.Name)).ToList();
            var outWires = g?.Wires.Where(w => w.Source.Owner == this).Select(w => (w.Source.Name, w.Target)).ToList();
            var persistent = Inputs.ToDictionary(i => i.Name, i => i.PersistentData);
            if (g != null) { foreach (var i in Inputs) g.DisconnectAll(i); foreach (var o in Outputs) g.DisconnectAll(o); }

            Code = code ?? "";
            var ins = inputs.Select(p => p.Clone()).ToList();
            var outs = outputs.Select(p => p.Clone()).ToList();
            InputDefs.Clear(); InputDefs.AddRange(ins);
            OutputDefs.Clear(); OutputDefs.AddRange(outs);
            BuildPorts();
            foreach (var i in Inputs) if (persistent.TryGetValue(i.Name, out var pd) && pd != null) i.PersistentData = pd;
            if (g != null)
            {
                foreach (var (src, name) in inWires) { var p = Input(name); if (p != null) g.Connect(src, p); }
                foreach (var (name, dst) in outWires) { var p = Output(name); if (p != null) g.Connect(p, dst); }
            }
            OnScriptChanged();
            Expire();
        }

        protected override void BeforeSolve() { Log.Clear(); }

        protected override void Solve(SolveAccess da)
        {
            if (Blocked) { da.Error("Script blocked: this file comes from outside. Right-click → 'Allow this script to run' if you trust it."); return; }
            RunScript(da);
        }

        /// <summary>Appends the log text of this run and sets the Log output.</summary>
        protected void SetLog(SolveAccess da, string text)
        {
            Log.Append(text);
            da.Set(OutputDefs.Count, Log.ToString().TrimEnd());
        }

        private static readonly MethodInfo TryGetM = typeof(SolveAccess).GetMethods().First(m => m.Name == "TryGet" && m.IsGenericMethod && m.GetParameters()[0].ParameterType == typeof(int));
        private static readonly MethodInfo GetListM = typeof(SolveAccess).GetMethods().First(m => m.Name == "GetList" && m.IsGenericMethod && m.GetParameters()[0].ParameterType == typeof(int));

        /// <summary>Reads input i as declared: Item → T, List → List&lt;T&gt;, Tree → DataTree.</summary>
        protected static object ReadInput(SolveAccess da, int i, ScriptParam p)
        {
            if (p.Access == Access.Tree) return da.GetTree(i) ?? new DataTree();
            var t = ScriptCompiler.ResolveType(p.Type) ?? typeof(object);
            if (p.Access == Access.List) return GetListM.MakeGenericMethod(t).Invoke(da, new object[] { i });
            var a = new object[] { i, null };
            var ok = (bool)TryGetM.MakeGenericMethod(t).Invoke(da, a);
            return ok ? a[1] : (t.IsValueType ? Activator.CreateInstance(t) : null);
        }

        protected static void WriteOutput(SolveAccess da, int o, ScriptParam p, object v)
        {
            if (v == null) return;
            switch (p.Access)
            {
                case Access.Tree:
                    if (v is DataTree t) da.SetTree(o, t);
                    else if (v is IEnumerable e && !(v is string)) da.SetTree(o, ToTree(e));
                    else da.SetTree(o, DataTree.FromItem(v));
                    break;
                case Access.List:
                    if (v is IEnumerable le && !(v is string)) da.SetList(o, le); else da.SetList(o, new[] { v });
                    break;
                default:
                    da.Set(o, v);
                    break;
            }
        }

        /// <summary>A flat sequence becomes one branch; a sequence of sequences becomes one branch per element.</summary>
        private static DataTree ToTree(IEnumerable e)
        {
            var items = e.Cast<object>().ToList();
            if (items.Count > 0 && items.All(x => x is IEnumerable && !(x is string) && !(x is DataTree)))
                return DataTree.FromBranches(items.Cast<IEnumerable>());
            return DataTree.FromList(items);
        }

        // ---------------- persistence

        public override void WriteState(IDictionary<string, string> s)
        {
            s["code"] = Code;
            s["inputs"] = ParamsToJson(InputDefs);
            s["outputs"] = ParamsToJson(OutputDefs);
        }

        public override void ReadState(IReadOnlyDictionary<string, string> s)
        {
            var code = s.TryGetValue("code", out var c) ? c : Code;
            var ins = s.TryGetValue("inputs", out var i) ? ParamsFromJson(i) : InputDefs.ToList();
            var outs = s.TryGetValue("outputs", out var o) ? ParamsFromJson(o) : OutputDefs.ToList();
            SetScript(code, ins, outs);
        }

        public static string ParamsToJson(IEnumerable<ScriptParam> ps)
        {
            var a = new JsonArray();
            foreach (var p in ps) a.Add(new JsonObject { ["name"] = p.Name, ["type"] = p.Type, ["access"] = p.Access.ToString() });
            return a.ToJsonString();
        }

        public static List<ScriptParam> ParamsFromJson(string json)
        {
            var list = new List<ScriptParam>();
            if (JsonNode.Parse(json) is JsonArray a)
                foreach (var j in a.OfType<JsonObject>())
                    list.Add(new ScriptParam
                    {
                        Name = (string)j["name"] ?? "x",
                        Type = (string)j["type"] ?? "object",
                        Access = Enum.TryParse<Access>((string)j["access"], out var acc) ? acc : Access.Item,
                    });
            return list;
        }

        public static List<ScriptParam> ParseParams(IEnumerable<string> specs) => specs.Select(sp =>
        {
            var a = sp.Split(':');
            return new ScriptParam { Name = a[0], Type = a.Length > 1 ? a[1] : "object", Access = a.Length > 2 && Enum.TryParse<Access>(a[2], out var acc) ? acc : Access.Item };
        }).ToList();
    }

    [Node("script.csharp", "C# Script", "Script", "Code",
        Description = "Runs your own C# code. Inputs and outputs are defined in the code editor (double-click the node). " +
                      "Outputs are assigned like variables; Print() writes to the Log output. The code runs with full rights on this PC.",
        Keywords = "code csharp c# program custom formula expression script")]
    public sealed class ScriptNode : ScriptNodeBase
    {
        public const string DefaultCode =
            "// Inputs and outputs are variables with the port names.\n" +
            "// Example: a and b are numbers, result is an output.\n" +
            "result = a + b;\n" +
            "Print(\"a + b = \" + result);\n";

        public ScriptNode() : base(DefaultCode) { }

        private CompileResult _compiled;
        public CompileResult LastCompile => _compiled;

        public override string Language => "C#";
        public override string HighlightingName => "C#";
        public override string EditorHelp =>
            "Type: object, double, int, bool, string, Point3, Vector3, Line3, Plane3, Polyline3, Interval or a full .NET name.\n" +
            "Access: Item = one value per run, List = List<T>, Tree = DataTree.\n\n" +
            "In the code: inputs are variables, outputs are assigned (result = …). Print(…) writes to Log, Warn(…)/Error(…) mark the node. " +
            "Using lines at the top are allowed. Helper methods/classes go below a line '// ---- members ----'.\n\n" +
            "The code runs with full rights on this computer (files, model).";

        public override string Signature(IList<ScriptParam> ins, IList<ScriptParam> outs) =>
            "void Run(" + string.Join(", ", ins.Select(i => $"{ScriptCompiler.CSharpType(i)} {i.Name}")) + ")   →   " +
            string.Join(", ", outs.Select(o => o.Name)) + (outs.Count > 0 ? ", " : "") + "Log";

        public override string ValidateName(string name) => ScriptCompiler.IsValidIdentifier(name);

        public override CompileResult Check(string code, IList<ScriptParam> ins, IList<ScriptParam> outs) =>
            ScriptCompiler.Compile(ScriptCompiler.BuildSource(code, ins, outs));

        protected override void OnScriptChanged() => _compiled = null;

        public string Source => ScriptCompiler.BuildSource(Code, InputDefs, OutputDefs);

        public CompileResult CompileNow() => _compiled = ScriptCompiler.Compile(Source);

        protected override void RunScript(SolveAccess da)
        {
            if (_compiled == null) CompileNow();
            if (!_compiled.Ok)
            {
                foreach (var e in _compiled.Errors.Take(5)) da.Error(e);
                return;
            }
            var inst = (ScriptBase)Activator.CreateInstance(_compiled.ScriptType);
            inst.Iteration = da.Iteration;
            var args = new object[InputDefs.Count];
            for (int i = 0; i < InputDefs.Count; i++) args[i] = ReadInput(da, i, InputDefs[i]);
            try { _compiled.Run.Invoke(inst, args); }
            catch (TargetInvocationException tie)
            {
                var ex = tie.InnerException ?? tie;
                da.Error($"{ex.GetType().Name}: {ex.Message}{ScriptLine(ex)}");
            }
            foreach (var w in inst.Warnings) da.Warn(w);
            foreach (var e in inst.Errors) da.Error(e);
            for (int o = 0; o < OutputDefs.Count; o++)
            {
                var v = _compiled.ScriptType.GetField(OutputDefs[o].Name).GetValue(inst);
                WriteOutput(da, o, OutputDefs[o], v);
            }
            SetLog(da, inst.LogText.ToString());
        }

        private static string ScriptLine(Exception ex)
        {
            var st = new System.Diagnostics.StackTrace(ex, true);
            var f = st.GetFrames()?.FirstOrDefault(fr => fr.GetFileName() == "script");
            return f != null ? $" (line {f.GetFileLineNumber()})" : "";
        }

        public static readonly string[] StairTowerInputs = { "Origin:Point3", "Rotation:double", "Height:double", "Flights:int", "FlightWidth:double", "FlightGap:double", "LandingDepth:double", "TargetRise:double", "StepRule:double", "TreadThickness:double", "HandrailHeight:double", "StairHandrailHeight:double", "PostSpacing:double", "BraceEvery:int" };
        public static readonly string[] StairTowerOutputs = { "ColumnBase:Point3:List", "ColumnHeight:double", "BeamStart:Point3:List", "BeamEnd:Point3:List", "StringerStart:Point3:List", "StringerEnd:Point3:List", "TreadOutline:Point3:Tree", "TreadProfile:string", "BraceStart:Point3:List", "BraceEnd:Point3:List", "HandrailStart:Point3:List", "HandrailEnd:Point3:List", "KneeRailStart:Point3:List", "KneeRailEnd:Point3:List", "PostBase:Point3:List", "PostHeight:double:List", "LandingOutline:Point3:Tree", "Report:string" };


        /// <summary>Built-in nodes that can be replaced by an editable C# script: node id → template name.
        /// The script ports are the node ports (names without spaces, same order, see <see cref="ParamsOf"/>).</summary>
        public static readonly IReadOnlyDictionary<string, string> NodeTemplates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["std.struct.stairtowerframe"] = "StairTowerFrame",
        };

        /// <summary>Template name for a node that can be opened as C# script, else null.</summary>
        public static string TemplateFor(Node node) =>
            node?.Info?.Id != null && NodeTemplates.TryGetValue(node.Info.Id, out var t) && Template(t) != null ? t : null;

        /// <summary>Port name as C# identifier ("Landing Levels" → "LandingLevels").</summary>
        public static string ScriptName(string portName)
        {
            var s = new string((portName ?? "").Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
            if (s.Length == 0 || char.IsDigit(s[0])) s = "_" + s;
            return s;
        }

        /// <summary>Script parameters with the names, types and access of the given ports.</summary>
        public static List<ScriptParam> ParamsOf(IEnumerable<Port> ports) => ports.Select(p => new ScriptParam
        {
            Name = ScriptName(p.Name),
            Type = ScriptCompiler.TypeAliases.FirstOrDefault(a => ScriptCompiler.ResolveType(a) == p.DataType) ?? p.DataType?.FullName ?? "object",
            Access = p.Access,
        }).ToList();

        /// <summary>Loads an embedded template (e.g. the stair tower code).</summary>
        public static string Template(string name)
        {
            var asm = typeof(ScriptNode).Assembly;
            var res = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("." + name + ".script.txt", StringComparison.OrdinalIgnoreCase));
            if (res == null) return null;
            using (var s = asm.GetManifestResourceStream(res))
            using (var r = new StreamReader(s)) return r.ReadToEnd();
        }
    }
}
