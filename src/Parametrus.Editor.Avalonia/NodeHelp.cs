// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.


using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Parametrus.Core.Data;
using Parametrus.Core.Graph;

namespace Parametrus.Editor.Avalonia
{
    /// <summary>Help tooltip of a node: what it does, which inputs are required, what it returns.</summary>
    public static class NodeHelp
    {
        /// <summary>
        /// Attached property for XAML (<c>local:NodeHelp.Tip="{Binding}"</c>): tooltip with the node name, replaced by the
        /// full help (<see cref="Build"/>) when it opens, so the help is only built for nodes the user points at.
        /// </summary>
        public static readonly AttachedProperty<NodeInfo> TipProperty =
            AvaloniaProperty.RegisterAttached<Control, NodeInfo>("Tip", typeof(NodeHelp));

        public static NodeInfo GetTip(Control c) => c.GetValue(TipProperty);
        public static void SetTip(Control c, NodeInfo value) => c.SetValue(TipProperty, value);

        static NodeHelp()
        {
            TipProperty.Changed.AddClassHandler<Control>((c, e) =>
            {
                c.PropertyChanged -= OnTipOpen;
                if (!(e.NewValue is NodeInfo n)) { ToolTip.SetTip(c, null); return; }
                ToolTip.SetTip(c, new TextBlock { Text = n.Name });
                c.PropertyChanged += OnTipOpen;
            });
        }

        private static void OnTipOpen(object sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == ToolTip.IsOpenProperty && sender is Control c && ToolTip.GetIsOpen(c) && GetTip(c) is NodeInfo n)
                ToolTip.SetTip(c, Build(n));
        }

        public static Control Build(NodeInfo info)
        {
            Node node = null;
            try { node = NodeRegistry.Create(info.Id); } catch { }
            var root = new StackPanel { MaxWidth = 420, Margin = new Thickness(2), Spacing = 1 };
            var title = new StackPanel { Orientation = Orientation.Horizontal };
            title.Children.Add(new Border { Background = EditorTheme.NodeBody, CornerRadius = new CornerRadius(4), Padding = new Thickness(4), Margin = new Thickness(0, 0, 8, 0), Child = NodeIcons.Create(info, new SolidColorBrush(EditorTheme.Mix(EditorTheme.Accent(info?.Category), Colors.White, 0.4)), 22) });
            title.Children.Add(new TextBlock { Text = info?.Name, FontWeight = FontWeight.Bold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
            root.Children.Add(title);
            root.Children.Add(new TextBlock { Text = $"{info?.Category} › {info?.Subcategory}", Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 0, 0, 4) });
            if (!string.IsNullOrEmpty(info?.Description)) root.Children.Add(new TextBlock { Text = info.Description, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
            if (node != null)
            {
                if (node.Inputs.Count > 0)
                {
                    root.Children.Add(new TextBlock { Text = "Inputs", FontWeight = FontWeight.SemiBold });
                    foreach (var i in node.Inputs)
                    {
                        var kind = i.IsRequired ? "required" : i.Optional ? "optional" : "default " + Short(i.DefaultValue);
                        root.Children.Add(Line(i.IsRequired ? "●" : i.Optional ? "○" : "◐", $"{i.Name}  ({TypeName(i.DataType)}{AccessText(i.Access)}, {kind})", i.Description));
                    }
                    var req = node.Inputs.Where(i => i.IsRequired).Select(i => i.Name).ToList();
                    root.Children.Add(new TextBlock { Text = req.Count == 0 ? "No required inputs – works with its default values." : "Minimum to run: " + string.Join(", ", req), FontStyle = FontStyle.Italic, Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(0, 2, 0, 6), TextWrapping = TextWrapping.Wrap });
                }
                if (node.Outputs.Count > 0)
                {
                    root.Children.Add(new TextBlock { Text = "Outputs", FontWeight = FontWeight.SemiBold });
                    foreach (var o in node.Outputs) root.Children.Add(Line("→", $"{o.Name}  ({TypeName(o.DataType)}{AccessText(o.Access)})", o.Description));
                }
                try { node.OnRemoved(null); } catch { }
            }
            return root;
        }

        private static Control Line(string mark, string head, string description) => new TextBlock
        {
            Text = mark + " " + head + (string.IsNullOrEmpty(description) ? "" : " – " + description), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 0, 0, 1), FontSize = 11.5,
        };

        private static string Short(object v)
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
            if (t == typeof(bool)) return "boolean";
            if (t == typeof(string)) return "text";
            return t.Name;
        }
    }
}
