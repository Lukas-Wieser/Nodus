// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Nodus.Core.Data;
using Nodus.Core.Graph;

namespace Nodus.Editor.Avalonia
{
    /// <summary>Info panel: the selected node with its messages, inputs and outputs (each section collapsible).</summary>
    public sealed class InspectorPanel : ScrollViewer
    {
        private readonly StackPanel _inspector = new StackPanel { Margin = new Thickness(8), Spacing = 4 };

        // a subclass gets no theme of its own: use the ScrollViewer template (else no scrolling at all)
        protected override Type StyleKeyOverride => typeof(ScrollViewer);

        public InspectorPanel()
        {
            Content = _inspector;
            Background = EditorTheme.Panel;
        }

        public void Update(GraphCanvas canvas)
        {
            var _canvas = canvas;
            _inspector.Children.Clear();
            var sel = _canvas.Selection.ToList();
            if (sel.Count != 1)
            {
                _inspector.Children.Add(Head(sel.Count == 0 ? "Nothing selected" : $"{sel.Count} nodes selected"));
                _inspector.Children.Add(Dim($"{_canvas.Graph.Nodes.Count} nodes, {_canvas.Graph.Wires.Count()} wires"));
                return;
            }
            var n = sel[0];
            _inspector.Children.Add(Head(n.DisplayName));
            if (n.Info != null) _inspector.Children.Add(Dim($"{n.Info.Category} › {n.Info.Subcategory}  ·  {n.Info.Id}"));
            if (!string.IsNullOrEmpty(n.Info?.Description)) _inspector.Children.Add(new TextBlock { Text = n.Info.Description, TextWrapping = TextWrapping.Wrap, Foreground = EditorTheme.TextDim, FontSize = 11 });
            if (n.Messages.Count > 0)
            {
                int err = n.Messages.Count(m => m.Level == MessageLevel.Error), warn = n.Messages.Count(m => m.Level == MessageLevel.Warning);
                var title = err > 0 ? $"Errors ({err})" + (warn > 0 ? $", warnings ({warn})" : "") : warn > 0 ? $"Warnings ({warn})" : $"Messages ({n.Messages.Count})";
                _inspector.Children.Add(Section(title, _messagesOpen, v => _messagesOpen = v, n.Messages.Select(m => (Control)new SelectableTextBlock
                {
                    Text = m.Text, TextWrapping = TextWrapping.Wrap, FontSize = 11,
                    Foreground = m.Level == MessageLevel.Error ? EditorTheme.Error : m.Level == MessageLevel.Warning ? EditorTheme.Warning : EditorTheme.TextDim,
                }), err > 0 ? EditorTheme.Error : warn > 0 ? EditorTheme.Warning : null));
            }
            if (n.Inputs.Count > 0)
                _inspector.Children.Add(Section($"Inputs ({n.Inputs.Count})", _inputsOpen, v => _inputsOpen = v, n.Inputs.Select(ip =>
                {
                    // the data the node actually got: from the wires, the stored value or the default
                    var stored = ip.PersistentData != null && !ip.PersistentData.IsEmpty;
                    var data = ip.CollectedData != null && !ip.CollectedData.IsEmpty ? ip.CollectedData : stored ? ip.PersistentData : null;
                    var source = ip.IsConnected
                        ? "from " + string.Join(", ", ip.Sources.Select(o => (o.Owner?.DisplayName ?? "?") + "." + o.DisplayName))
                        : stored ? "stored value" : ip.DefaultValue != null ? "default" : "";
                    var val = data != null ? Short(data) : !ip.IsConnected && ip.DefaultValue != null ? DisplayFormatter.Format(ip.DefaultValue) : "–";
                    return Port("in:" + n.Id + ":" + ip.Name, ip.DisplayName, data, source, val, ip.Description);
                })));
            if (n.Outputs.Count > 0)
                _inspector.Children.Add(Section($"Outputs ({n.Outputs.Count})", _outputsOpen, v => _outputsOpen = v,
                    n.Outputs.Select(op => Port("out:" + n.Id + ":" + op.Name, op.DisplayName, op.Data, "", op.Data == null || op.Data.IsEmpty ? "–" : Short(op.Data), op.Description))));
        }

        // ports the user folded (kept while the program runs)
        private static readonly HashSet<string> _closedPorts = new HashSet<string>();

        /// <summary>One port: name with item count, foldable; the data below.</summary>
        private static Control Port(string key, string name, DataTree data, string source, string value, string tip)
        {
            bool open = !_closedPorts.Contains(key);
            var body = new SelectableTextBlock { Text = value, Foreground = EditorTheme.Text, FontSize = 11, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("monospace"), IsVisible = open, Margin = new Thickness(12, 0, 0, 2) };
            var arrow = new TextBlock { Text = open ? "▾" : "▸", Width = 12, Foreground = EditorTheme.TextDim, FontSize = 11 };
            var count = data == null || data.IsEmpty ? "" : data.BranchCount > 1 ? $"  {data.DataCount} items, {data.BranchCount} branches" : $"  {data.DataCount} item{(data.DataCount == 1 ? "" : "s")}";
            var head = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand) };
            head.Children.Add(arrow);
            head.Children.Add(new TextBlock { Text = name, Foreground = EditorTheme.PortIn, FontSize = 11 });
            head.Children.Add(new TextBlock { Text = count + (source.Length > 0 ? "  ·  " + source : ""), Foreground = EditorTheme.TextDim, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis });
            head.PointerPressed += (s, e) =>
            {
                body.IsVisible = !body.IsVisible;
                arrow.Text = body.IsVisible ? "▾" : "▸";
                if (body.IsVisible) _closedPorts.Remove(key); else _closedPorts.Add(key);
                e.Handled = true;
            };
            if (!string.IsNullOrEmpty(tip)) ToolTip.SetTip(head, tip);
            return new StackPanel { Children = { head, body } };
        }

        private static bool _inputsOpen = true, _outputsOpen = true, _messagesOpen = true;

        /// <summary>Collapsible inspector section (state kept while the program runs).</summary>
        private static Control Section(string title, bool open, Action<bool> remember, IEnumerable<Control> rows, IBrush titleBrush = null)
        {
            var body = new StackPanel { Spacing = 2, IsVisible = open, Margin = new Thickness(10, 0, 0, 0) };
            foreach (var r in rows) body.Children.Add(r);
            var arrow = new TextBlock { Text = open ? "▾" : "▸", Width = 12, Foreground = EditorTheme.TextDim, FontSize = 12 };
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand) };
            head.Children.Add(arrow);
            head.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, FontSize = 12, Foreground = titleBrush ?? EditorTheme.Text });
            head.PointerPressed += (s, e) =>
            {
                body.IsVisible = !body.IsVisible;
                arrow.Text = body.IsVisible ? "▾" : "▸";
                remember(body.IsVisible);
                e.Handled = true;
            };
            return new StackPanel { Children = { head, body } };
        }

        private static string Short(DataTree t)
        {
            var s = t.ToDisplayString(20, 10);
            return s.Length > 1500 ? s.Substring(0, 1500) + "…" : s;
        }

        private static TextBlock Head(string t, double size = 14) => new TextBlock { Text = t, FontWeight = FontWeight.SemiBold, FontSize = size, Foreground = EditorTheme.Text, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
        private static TextBlock Dim(string t) => new TextBlock { Text = t, Foreground = EditorTheme.TextDim, FontSize = 11, TextWrapping = TextWrapping.Wrap };

        private static Control Row(string name, string value, string tip)
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = name, Foreground = EditorTheme.PortIn, FontSize = 11 });
            sp.Children.Add(new SelectableTextBlock { Text = value, Foreground = EditorTheme.Text, FontSize = 11, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("monospace") });
            if (!string.IsNullOrEmpty(tip)) ToolTip.SetTip(sp, tip);
            return sp;
        }
    }
}
