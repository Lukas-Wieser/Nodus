// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Parametrus.Core.Data;
using Parametrus.Core.Graph;

namespace Parametrus.Editor
{
    /// <summary>Builds the help tooltip of a node: what it does, which inputs are required, what it returns.</summary>
    internal static class NodeHelp
    {
        public static FrameworkElement Build(NodeInfo info, Node node, bool includeState)
        {
            var root = new StackPanel { MaxWidth = 420, Margin = new Thickness(2) };
            var accent = new SolidColorBrush(Theme.Accent(info?.Category));

            var title = new StackPanel { Orientation = Orientation.Horizontal };
            title.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(0x2C, 0x32, 0x3A)), CornerRadius = new CornerRadius(4), Padding = new Thickness(4), Margin = new Thickness(0, 0, 8, 0), Child = NodeIcons.Create(info, new SolidColorBrush(Theme.Mix(Theme.Accent(info?.Category), Colors.White, 0.4)), 22) });
            title.Children.Add(new TextBlock { Text = info?.Name ?? node?.GetType().Name, FontWeight = FontWeights.Bold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
            root.Children.Add(title);
            if (info != null)
                root.Children.Add(new TextBlock { Text = $"{info.Category} › {info.Subcategory}", Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 0, 0, 4) });
            if (!string.IsNullOrEmpty(info?.Description))
                root.Children.Add(new TextBlock { Text = info.Description, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });

            if (node != null)
            {
                if (node.Inputs.Count > 0)
                {
                    root.Children.Add(Section("Inputs"));
                    foreach (var i in node.Inputs) root.Children.Add(InputLine(i, includeState));
                    var req = node.Inputs.Where(i => i.IsRequired).Select(i => i.Name).ToList();
                    root.Children.Add(new TextBlock
                    {
                        Text = req.Count == 0 ? "No required inputs – works with its default values." : "Minimum to run: " + string.Join(", ", req),
                        FontStyle = FontStyles.Italic, Foreground = Brushes.DimGray, FontSize = 11, Margin = new Thickness(0, 2, 0, 6), TextWrapping = TextWrapping.Wrap
                    });
                }
                if (node.Outputs.Count > 0)
                {
                    root.Children.Add(Section("Outputs"));
                    foreach (var o in node.Outputs)
                        root.Children.Add(Line("→", Brushes.SteelBlue, $"{o.Name}  ({TypeName(o.DataType)}{AccessText(o.Access)})", o.Description));
                }
                if (includeState)
                {
                    if (node.Lacing != Lacing.RepeatLast) root.Children.Add(new TextBlock { Text = "Matching: " + node.Lacing, Margin = new Thickness(0, 6, 0, 0) });
                    foreach (var m in node.Messages)
                        root.Children.Add(new TextBlock
                        {
                            Text = m.ToString(), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0),
                            Foreground = m.Level == MessageLevel.Error ? Brushes.Firebrick : m.Level == MessageLevel.Warning ? Brushes.DarkOrange : Brushes.DimGray
                        });
                    if (node.State != NodeState.Unsolved)
                        root.Children.Add(new TextBlock { Text = $"Solved in {node.LastSolveTime.TotalMilliseconds:0.#} ms", Foreground = Brushes.Gray, FontSize = 10, Margin = new Thickness(0, 4, 0, 0) });
                }
            }
            return root;
        }

        private static TextBlock Section(string text) =>
            new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 2) };

        private static FrameworkElement InputLine(InputPort i, bool includeState)
        {
            string mark; Brush color; string kind;
            if (i.IsRequired) { mark = "●"; color = includeState && i.IsMissing ? Brushes.Firebrick : Brushes.SeaGreen; kind = includeState && i.IsMissing ? "required – missing" : "required"; }
            else if (i.Optional) { mark = "○"; color = Brushes.Gray; kind = "optional"; }
            else { mark = "◐"; color = Brushes.SteelBlue; kind = "default " + FormatDefault(i.DefaultValue); }
            return Line(mark, color, $"{i.Name}  ({TypeName(i.DataType)}{AccessText(i.Access)}, {kind})", i.Description);
        }

        private static FrameworkElement Line(string mark, Brush color, string head, string description)
        {
            var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 0, 0, 1) };
            tb.Inlines.Add(new System.Windows.Documents.Run(mark + " ") { Foreground = color });
            tb.Inlines.Add(new System.Windows.Documents.Run(head) { FontWeight = FontWeights.SemiBold });
            if (!string.IsNullOrEmpty(description)) tb.Inlines.Add(new System.Windows.Documents.Run(" – " + description) { Foreground = Brushes.DimGray });
            return tb;
        }

        private static string FormatDefault(object v)
        {
            if (v == null) return "–";
            var s = DisplayFormatter.Format(v);
            return s.Length > 30 ? s.Substring(0, 30) + "…" : s;
        }

        private static string AccessText(Access a) => a == Access.List ? ", list" : a == Access.Tree ? ", tree" : "";

        public static string TypeName(Type t)
        {
            if (t == null || t == typeof(object)) return "any";
            if (t == typeof(double)) return "number";
            if (t == typeof(int)) return "integer";
            if (t == typeof(bool)) return "true/false";
            if (t == typeof(string)) return "text";
            return t.Name.EndsWith("3") ? t.Name.Substring(0, t.Name.Length - 1).ToLowerInvariant() : t.Name;
        }
    }
}
