using System;
using System.Collections.Generic;
using System.IO;
using Path = Avalonia.Controls.Shapes.Path;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Nodus.Core.Graph;
using Nodus.Core.Nodes;

namespace Nodus.Editor.Avalonia
{
    /// <summary>
    /// Node icons of the WPF editor (16×16 design grid), drawn with Avalonia. The icon table is not duplicated: the WPF
    /// source file Nodus.Editor/NodeIcons.cs is embedded and its entries ("id" = "s:/f:/sf:/t:...") are read at start-up,
    /// so a new icon added there shows up in both editors.
    /// </summary>
    public static class NodeIcons
    {
        private static Dictionary<string, string> _map;

        /// <summary>id → definition ("s:" stroke path, "f:" fill path, "sf:stroke|fill", "t:" text).</summary>
        public static IReadOnlyDictionary<string, string> Map => _map ?? (_map = Load());

        private static Dictionary<string, string> Load()
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                using (var s = typeof(NodeIcons).Assembly.GetManifestResourceStream("Nodus.Editor.Avalonia.NodeIcons.wpf.cs"))
                {
                    if (s == null) return map;
                    var src = new StreamReader(s, Encoding.UTF8).ReadToEnd();
                    Parse(src, map);
                }
            }
            catch { }
            return map;
        }

        private static readonly Regex Literal = new Regex("\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.Compiled);

        /// <summary>Reads const strings and the [\"id\"] = expr entries (string literals and consts joined by +).</summary>
        public static void Parse(string src, IDictionary<string, string> map)
        {
            var consts = new Dictionary<string, string>();
            foreach (Match m in Regex.Matches(src, "private const string (\\w+) = \"((?:[^\"\\\\]|\\\\.)*)\";"))
                consts[m.Groups[1].Value] = Regex.Unescape(m.Groups[2].Value);
            var entry = new Regex("\\[\"([^\"]+)\"\\]\\s*=\\s*((?:\"(?:[^\"\\\\]|\\\\.)*\"|\\w+)(?:\\s*\\+\\s*(?:\"(?:[^\"\\\\]|\\\\.)*\"|\\w+))*)");
            foreach (Match m in entry.Matches(src))
            {
                var sb = new StringBuilder();
                bool ok = true;
                foreach (var part in Regex.Split(m.Groups[2].Value, "\\s*\\+\\s*(?=(?:[^\"]*\"[^\"]*\")*[^\"]*$)"))
                {
                    var p = part.Trim();
                    var lit = Literal.Match(p);
                    if (lit.Success && lit.Index == 0) sb.Append(Regex.Unescape(lit.Groups[1].Value));
                    else if (consts.TryGetValue(p, out var c)) sb.Append(c);
                    else { ok = false; break; }
                }
                if (ok) map[m.Groups[1].Value] = sb.ToString();
            }
        }

        public static bool Has(string id) => id != null && Map.ContainsKey(id);

        /// <summary>Creates the icon of a node (size in px, coloured with the brush).</summary>
        public static Control Create(NodeInfo info, IBrush brush, double size = 16)
        {
            string def = null;
            if (info != null) Map.TryGetValue(info.Id, out def);
            if (def == null && info != null && ComponentLibrary.Find(info.Id) is ComponentDefinition cd)
                def = "t:" + (string.IsNullOrWhiteSpace(cd.Symbol) ? "★" : cd.Symbol.Trim());
            if (def == null) return Text(EditorTheme.Glyph(info?.Category), brush, size);
            try
            {
                if (def.StartsWith("t:", StringComparison.Ordinal)) return Text(def.Substring(2), brush, size);
                var canvas = new Canvas { Width = 16, Height = 16 };
                if (def.StartsWith("sf:", StringComparison.Ordinal))
                {
                    var parts = def.Substring(3).Split('|');
                    canvas.Children.Add(Fill(parts[1], brush, 0.85));
                    canvas.Children.Add(Stroke(parts[0], brush));
                }
                else if (def.StartsWith("f:", StringComparison.Ordinal)) canvas.Children.Add(Fill(def.Substring(2), brush, 1));
                else canvas.Children.Add(Stroke(def.Substring(2), brush));
                return new Viewbox { Width = size, Height = size, Child = canvas };
            }
            catch (Exception)
            {
                return Text(EditorTheme.Glyph(info?.Category), brush, size);
            }
        }

        /// <summary>Ids whose path data does not parse (checked by a test).</summary>
        public static IEnumerable<string> InvalidIcons()
        {
            foreach (var kv in Map)
            {
                if (kv.Value.StartsWith("t:", StringComparison.Ordinal)) continue;
                var body = kv.Value.Substring(kv.Value.IndexOf(':') + 1);
                bool ok = true;
                foreach (var part in body.Split('|'))
                    try { StreamGeometry.Parse(part); } catch { ok = false; }
                if (!ok) yield return kv.Key;
            }
        }

        private static Path Stroke(string data, IBrush brush) => new Path
        {
            Data = StreamGeometry.Parse(data), Stroke = brush, StrokeThickness = 1.5,
            StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round,
        };

        private static Path Fill(string data, IBrush brush, double opacity) => new Path { Data = StreamGeometry.Parse(data), Fill = brush, Opacity = opacity };

        private static Control Text(string text, IBrush brush, double size)
        {
            var len = text?.Length ?? 1;
            var fs = len <= 1 ? size * 0.95 : len == 2 ? size * 0.7 : len == 3 ? size * 0.5 : size * 0.4;
            return new Border
            {
                Width = size, Height = size,
                Child = new TextBlock
                {
                    Text = text, Foreground = brush, FontSize = fs, FontWeight = FontWeight.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
        }
    }
}
