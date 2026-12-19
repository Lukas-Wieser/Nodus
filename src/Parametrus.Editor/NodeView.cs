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
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Parametrus.Core.Data;
using System.Windows.Shapes;
using Parametrus.Core.Graph;
using Parametrus.Core.Nodes;

namespace Parametrus.Editor
{
    /// <summary>Visual representation of a node: header, input/output ports and optional inline control.</summary>
    internal sealed class NodeView : Border
    {
        public Node Node { get; }
        private readonly GraphCanvas _canvas;

        // inner layout changed (ports rebuilt, text, controls): the wire ends have to be recomputed
        protected override Size ArrangeOverride(Size arrangeBounds)
        {
            var r = base.ArrangeOverride(arrangeBounds);
            _canvas?.MarkWiresDirty();
            return r;
        }
        private readonly Border _header;
        private readonly TextBlock _title;
        private readonly FrameworkElement _glyph;
        private readonly Border _accent;
        private readonly Border _footer;
        private readonly TextBlock _hint;
        private readonly Border _badge;
        private readonly TextBlock _badgeText;
        private readonly Dictionary<Port, Ellipse> _ports = new Dictionary<Port, Ellipse>();
        private readonly Dictionary<InputPort, TextBlock> _inputLabels = new Dictionary<InputPort, TextBlock>();
        private TextBox _panelBox;
        private Slider _slider;
        private TextBlock _sliderValue;
        private CheckBox _toggle;
        private TextBox _sliderEdit;
        private TextBox _remoteKey;
        private ComboBox _remotePick;
        private ComboBox _picker;
        private TextBox _paramBox;
        private CheckBox _paramCheck;
        private bool _updating;
        private bool _selected;
        private FrameworkElement _info;
        private UIElement _custom;
        private readonly List<TextBlock> _portLabels = new List<TextBlock>();
        private readonly Dictionary<Port, TextBlock> _labelOf = new Dictionary<Port, TextBlock>();
        private bool _highlighted;

        public const double PortSize = 10;

        /// <summary>Takes over the current node body colour (settings).</summary>
        public void ApplyBodyColor() => Background = new LinearGradientBrush(Theme.NodeBodyTop.Color, Theme.NodeBody.Color, 90);

        public NodeView(Node node, GraphCanvas canvas)
        {
            Node = node;
            _canvas = canvas;
            CornerRadius = new CornerRadius(7);
            BorderThickness = new Thickness(1.2);
            BorderBrush = Theme.NodeBorder;
            ApplyBodyColor();
            MinWidth = 110;
            SnapsToDevicePixels = true;
            // The shadow/selection glow is a separate element behind the node (on the canvas shadow layer).
            // An Effect on the node itself would render its text through a bitmap, which gets blurry when zoomed.
            Shadow = new Border
            {
                CornerRadius = new CornerRadius(7),
                Background = Theme.NodeBody,
                IsHitTestVisible = false,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 3, Direction = 270, Opacity = 0.45, Color = Colors.Black },
            };
            void Bind(DependencyProperty target, DependencyProperty source) =>
                System.Windows.Data.BindingOperations.SetBinding(Shadow, target, new System.Windows.Data.Binding { Source = this, Path = new PropertyPath(source) });
            Bind(Canvas.LeftProperty, Canvas.LeftProperty);
            Bind(Canvas.TopProperty, Canvas.TopProperty);
            Bind(WidthProperty, ActualWidthProperty);
            Bind(HeightProperty, ActualHeightProperty);
            Bind(OpacityProperty, OpacityProperty);
            Bind(VisibilityProperty, VisibilityProperty);
            Loaded += (s, e) => _canvas.AttachShadow(Shadow);
            Unloaded += (s, e) => _canvas.DetachShadow(Shadow);

            var root = new Grid();
            for (int r = 0; r < 4; r++) root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var accent = Theme.Accent(node.Info?.Category);
            var headGrid = new Grid();
            headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _accent = new Border { Width = 4, CornerRadius = new CornerRadius(6, 0, 0, 0), Background = new SolidColorBrush(accent) };
            bool large = UserSettings.Current.LargeNodeIcons;
            _glyph = NodeIcons.Create(node.Info, new SolidColorBrush(Theme.Mix(accent, Colors.White, 0.45)), large ? 30 : 16);
            _glyph.Margin = large ? new Thickness(8, 6, 2, 6) : new Thickness(7, 4, 0, 4);
            _glyph.VerticalAlignment = VerticalAlignment.Center;
            _title = new TextBlock { Foreground = Theme.Text, FontWeight = FontWeights.SemiBold, FontSize = 12.5, Margin = new Thickness(6, 4, 6, 4), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var info = new Border
            {
                Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 6, 0),
                BorderBrush = Theme.TextDim, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Help,
                Child = new TextBlock { Text = "i", FontSize = 10.5, FontWeight = FontWeights.Bold, FontStyle = FontStyles.Italic, FontFamily = new FontFamily("Georgia"), Foreground = Theme.TextDim, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            _info = info;
            headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _badgeText = new TextBlock { FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _badge = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, Child = _badgeText, Visibility = Visibility.Collapsed };
            Grid.SetColumn(_glyph, 1); Grid.SetColumn(_title, 2); Grid.SetColumn(_badge, 3); Grid.SetColumn(info, 4);
            headGrid.Children.Add(_accent); headGrid.Children.Add(_glyph); headGrid.Children.Add(_title); headGrid.Children.Add(_badge); headGrid.Children.Add(info);
            _header = new Border { CornerRadius = new CornerRadius(6, 6, 0, 0), Child = headGrid, Cursor = Cursors.SizeAll };
            var helpTip = new ToolTip();
            _header.ToolTip = helpTip;
            ToolTipService.SetShowDuration(_header, 60000);
            ToolTipService.SetInitialShowDelay(_header, 350);
            _header.ToolTipOpening += (s, e) => helpTip.Content = NodeHelp.Build(Node.Info, Node, true);
            root.Children.Add(_header);

            _hint = new TextBlock { Foreground = Theme.HintText, FontSize = 10.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 3, 8, 4), MaxWidth = 240 };
            _footer = new Border { Child = _hint, Background = Theme.FooterBackground, CornerRadius = new CornerRadius(0, 0, 6, 6), Visibility = Visibility.Collapsed };
            Grid.SetRow(_footer, 3);
            root.Children.Add(_footer);

            var custom = BuildCustomControl();
            _custom = custom;
            if (custom != null)
            {
                Grid.SetRow(custom, 1);
                root.Children.Add(custom);
            }

            Child = root;
            // general text size (Settings): the node content is scaled, the ports move with it
            var fs = UserSettings.Current.FontScale;
            if (Math.Abs(fs - 1) > 1e-3) root.LayoutTransform = new ScaleTransform(fs, fs);
            AddPorts();
            Refresh();

            _header.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount == 2)
                {
                    // double click = full/compact; Alt + double click = symbol only; Ctrl + double click = open/edit
                    if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) SetCollapse(CollapseLevel == 2 ? 0 : 2);
                    else if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) SetCollapse(CollapseLevel == 0 ? 1 : 0);
                    else if (Node is Parametrus.Core.Nodes.ComponentNode cn) ComponentEditing.Edit(_canvas, cn);
                    else if (Node is Parametrus.Scripting.ScriptNode sn) ScriptEditing.Edit(_canvas, sn);
                    else if (Node is Parametrus.Nodes.Standard.StairTowerLayoutNode &&
                             MessageBox.Show(Window.GetWindow(this), "The Stair Tower Layout is built-in C#. Replace it by an editable C# Script node with the same inputs, outputs and result?", "Parametrus", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                        ScriptEditing.StairTowerToScript(_canvas, Node);
                    else _canvas.RenameNode(this);
                    e.Handled = true;
                }
                else _canvas.BeginNodeDrag(this, e);
            };
            MouseLeftButtonDown += (s, e) =>
            {
                if (e.Handled) return;
                _canvas.BeginNodeDrag(this, e);
            };
            ApplyCollapsed();
            ContextMenu = new ContextMenu();
            ContextMenuOpening += (s, e) => _canvas.FillNodeMenu(this, ContextMenu);
        }

        public bool IsSelected
        {
            get => _selected;
            set
            {
                if (_selected == value) return;
                _selected = value;
                UpdateBorder();
                _canvas.NotifySelection();
            }
        }

        private static readonly Color OkColor = Color.FromRgb(0x5C, 0xD6, 0x7A), MaybeColor = Color.FromRgb(0xF2, 0xC1, 0x4E), NoColor = Color.FromRgb(0xE0, 0x55, 0x55);

        /// <summary>While a wire is dragged over this node: shows which ports fit (green), may fit (yellow) or do not fit (dimmed).</summary>
        public void HighlightPorts(Port from, Port under, Ellipse underDot = null)
        {
            _highlighted = true;
            foreach (var kv in _ports.GroupBy(k => k.Value).Select(gr => new KeyValuePair<Port, Ellipse>(BestPort(gr.Select(x => x.Key), from), gr.Key)))
            {
                var p = kv.Key; var el = kv.Value;
                _labelOf.TryGetValue(p, out var lbl);
                bool opposite = from is OutputPort ? p is InputPort : p is OutputPort;
                if (!opposite)
                {
                    el.Opacity = 0.25; el.Effect = null; el.RenderTransform = null;
                    if (lbl != null) lbl.Opacity = 0.4;
                    continue;
                }
                var c = from is OutputPort ? PortCompatibility.Check(from.DataType, p.DataType) : PortCompatibility.Check(p.DataType, from.DataType);
                var col = c == Compatibility.Yes ? OkColor : c == Compatibility.Maybe ? MaybeColor : NoColor;
                bool hot = p == under || (underDot != null && el == underDot);
                el.Opacity = c == Compatibility.No && !hot ? 0.35 : 1;
                el.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = col, ShadowDepth = 0, BlurRadius = hot ? 16 : 9, Opacity = 1 };
                el.RenderTransformOrigin = new Point(0.5, 0.5);
                double k = hot ? 1.8 : c == Compatibility.No ? 1 : 1.3;
                el.RenderTransform = new ScaleTransform(k, k);
                if (lbl != null)
                {
                    lbl.Opacity = c == Compatibility.No && !hot ? 0.45 : 1;
                    lbl.Foreground = new SolidColorBrush(col);
                    lbl.FontWeight = hot ? FontWeights.Bold : FontWeights.Normal;
                }
            }
        }

        /// <summary>Of several ports on one dot: the one that fits the dragged wire best.</summary>
        private static Port BestPort(IEnumerable<Port> ports, Port from)
        {
            Port best = null; int bestScore = -1;
            foreach (var p in ports)
            {
                bool opposite = from is OutputPort ? p is InputPort : p is OutputPort;
                int score = 0;
                if (opposite)
                {
                    var c = from is OutputPort ? PortCompatibility.Check(from.DataType, p.DataType) : PortCompatibility.Check(p.DataType, from.DataType);
                    score = c == Compatibility.Yes ? 3 : c == Compatibility.Maybe ? 2 : 1;
                }
                if (score > bestScore) { best = p; bestScore = score; }
            }
            return best;
        }

        /// <summary>Removes the wire drag highlight.</summary>
        public void ClearPortHighlight()
        {
            if (!_highlighted) return;
            _highlighted = false;
            foreach (var kv in _ports)
            {
                kv.Value.Opacity = 1; kv.Value.Effect = null; kv.Value.RenderTransform = null;
                if (_labelOf.TryGetValue(kv.Key, out var lbl)) { lbl.Opacity = 1; lbl.FontWeight = FontWeights.Normal; lbl.Foreground = Theme.BodyTextDim; }
            }
            Refresh();   // restores the colors of the input labels
        }

        /// <summary>Sets the display size (0 full, 1 compact, 2 symbol only) with undo.</summary>
        public void SetCollapse(int level)
        {
            if (level == Node.Collapse) return;
            _canvas.Snapshot();
            Node.Collapse = level;
            ApplyCollapsed();
            _canvas.SetDirty(true);
        }

        public int CollapseLevel => Math.Max(0, Math.Min(2, Node.Collapse));
        public bool IsCollapsed => CollapseLevel > 0;
        private int _builtLevel = -1;

        private string CollapsedTitle => Node is RemoteNodeBase rn ? rn.Key : FullTitle;
        private string FullTitle => (string.IsNullOrEmpty(Node.PresetName) ? "" : "★ ") + Node.DisplayName;

        /// <summary>Shows or hides labels, controls and the name according to <see cref="Node.Collapse"/>.</summary>
        public void ApplyCollapsed()
        {
            int lvl = CollapseLevel;
            bool c = lvl > 0;
            var vis = c ? Visibility.Collapsed : Visibility.Visible;
            _info.Visibility = vis;
            if (_custom != null) _custom.Visibility = vis;
            MinWidth = c ? 0 : 110;
            _title.Visibility = lvl == 2 ? Visibility.Collapsed : Visibility.Visible;
            _title.FontSize = c ? 11 : 12.5;
            _title.MaxWidth = c ? 130 : double.PositiveInfinity;
            _title.Text = c ? CollapsedTitle : FullTitle;
            if (c) _footer.Visibility = Visibility.Collapsed;
            if (_builtLevel >= 0 && (_builtLevel > 0) != c) RebuildPorts();   // merged dots <-> port rows
            _builtLevel = lvl;
        }

        /// <summary>Smallest text box width: the box never gets narrower than the node itself (title, ports, minimum width).</summary>
        private double MinBoxWidth()
        {
            var root = (Grid)Child;
            double w = MinWidth;
            foreach (UIElement c in root.Children)
            {
                var row = Grid.GetRow(c);
                if (row == 1 || row == 3) continue;   // the text box itself, the message footer
                c.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                w = Math.Max(w, c.DesiredSize.Width);
            }
            var border = BorderThickness.Left + BorderThickness.Right;
            return Math.Max(40, Math.Ceiling(w - 12 - border));   // 12 = margin of the box host
        }

        private void UpdateBorder()
        {
            Brush b = Theme.NodeBorder; double t = 1.2;
            if (Node.State == NodeState.Error) { b = Theme.HeaderError; t = 2; }
            else if (Node.State == NodeState.Warning) { b = Theme.HeaderWarning; t = 2; }
            // thicker when zoomed out; in steps, because every change of the thickness re-lays out the node
            double k = _zoom >= 0.9 ? 1 : _zoom >= 0.55 ? 1.6 : _zoom >= 0.3 ? 2.5 : _zoom >= 0.15 ? 4 : 8;
            if (_selected) { b = Theme.NodeSelected; t = 2.2 * k; }
            else t = Math.Min(t * k, 3);
            BorderBrush = b;
            BorderThickness = new Thickness(t);
            if (Shadow.Effect is System.Windows.Media.Effects.DropShadowEffect fx)
            {
                fx.Color = _selected ? ((SolidColorBrush)Theme.NodeSelected).Color : Colors.Black;
                fx.ShadowDepth = _selected ? 0 : 3;
                fx.BlurRadius = _selected ? 18 * k : 12;
                fx.Opacity = _selected ? 0.9 : 0.45;
            }
        }

        /// <summary>Drop shadow / selection glow drawn behind the node.</summary>
        public Border Shadow { get; }

        public IEnumerable<KeyValuePair<Port, Ellipse>> PortEllipses => _ports;

        public Ellipse EllipseOf(Port p) => _ports.TryGetValue(p, out var e) ? e : null;

        /// <summary>Rebuilds the port area (after inputs were added/removed).</summary>
        public void RebuildPorts()
        {
            AddPorts();
            Refresh();
        }

        private UIElement _portsElement;

        private void AddPorts()
        {
            var root = (Grid)Child;
            if (_portsElement != null) root.Children.Remove(_portsElement);
            _ports.Clear();
            _inputLabels.Clear();
            _portLabels.Clear();
            _labelOf.Clear();
            _portsElement = IsCollapsed ? BuildMergedPorts() : BuildPorts();
            Grid.SetRow(_portsElement, IsCollapsed ? 0 : 2);
            root.Children.Add(_portsElement);
            _builtLevel = CollapseLevel;
        }

        /// <summary>Collapsed node: all inputs on one dot at the left, all outputs on one dot at the right (visual only).</summary>
        private UIElement BuildMergedPorts()
        {
            var g = new Grid { VerticalAlignment = VerticalAlignment.Center };
            if (Node.Inputs.Count > 0) g.Children.Add(MergedDot(Node.Inputs.Cast<Port>().ToList(), true));
            if (Node.Outputs.Count > 0) g.Children.Add(MergedDot(Node.Outputs.Cast<Port>().ToList(), false));
            return g;
        }

        private FrameworkElement MergedDot(List<Port> ports, bool input)
        {
            var first = ports[0];
            double size = ports.Count > 1 ? PortSize + 3 : PortSize;
            var el = new Ellipse
            {
                Width = size, Height = size,
                Fill = ports.Count > 1 ? Theme.NodeBody : Theme.Port(first),
                Stroke = Theme.Port(first),
                StrokeThickness = ports.Count > 1 ? 2.5 : 1.5,
                Tag = ports.Count == 1 ? (object)first : new MergedPorts(Node, ports, input),
                Cursor = Cursors.Cross,
                HorizontalAlignment = input ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(input ? -size / 2 - 1 : 0, 0, input ? 0 : -size / 2 - 1, 0),
            };
            foreach (var p in ports) _ports[p] = el;
            var tip = new ToolTip();
            el.ToolTip = tip;
            ToolTipService.SetShowDuration(el, 60000);
            el.ToolTipOpening += (s, e) => tip.Content = string.Join(Environment.NewLine, ports.Select(p => $"{p.Name}  ({NodeHelp.TypeName(p.DataType)}{(p is InputPort ip && ip.IsConnected ? ", connected" : p is OutputPort op && op.Targets.Any() ? ", connected" : "")})"));
            el.MouseLeftButtonDown += (s, e) =>
            {
                if (ports.Count == 1) _canvas.BeginWireDrag(first, e);
                else { e.Handled = true; _canvas.PickPortToDrag(el, ports); }
            };
            return el;
        }

        private UIElement BuildPorts()
        {
            var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 16 });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel();
            foreach (var i in Node.Inputs) left.Children.Add(PortRow(i, true));
            var right = new StackPanel();
            foreach (var o in Node.Outputs) right.Children.Add(PortRow(o, false));
            Grid.SetColumn(right, 2);
            g.Children.Add(left);
            g.Children.Add(right);
            return g;
        }

        private FrameworkElement PortRow(Port p, bool input)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Height = 20, HorizontalAlignment = input ? HorizontalAlignment.Left : HorizontalAlignment.Right };
            var optional = input && !((InputPort)p).IsRequired;
            var el = new Ellipse
            {
                Width = PortSize,
                Height = PortSize,
                Fill = optional ? Theme.NodeBody : Theme.Port(p),
                Stroke = optional ? Theme.Port(p) : Theme.NodeBody,
                StrokeThickness = optional ? 2 : 1.5,
                Tag = p,
                Cursor = Cursors.Cross,
                Margin = new Thickness(input ? -PortSize / 2 - 1 : 4, 0, input ? 4 : -PortSize / 2 - 1, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            _ports[p] = el;
            var label = new TextBlock { Text = p.Name, Foreground = Theme.BodyTextDim, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Tag = p };
            if (optional && ((InputPort)p).Optional) label.FontStyle = FontStyles.Italic;
            if (input) _inputLabels[(InputPort)p] = label;
            _portLabels.Add(label);
            _labelOf[p] = label;

            var tip = new ToolTip();
            row.ToolTip = tip;
            ToolTipService.SetShowDuration(row, 60000);
            row.ToolTipOpening += (s, e) => tip.Content = PortTooltip(p);

            el.MouseLeftButtonDown += (s, e) => { _canvas.BeginWireDrag(p, e); };
            row.ContextMenu = new ContextMenu();
            row.ContextMenuOpening += (s, e) => { _canvas.FillPortMenu(p, row.ContextMenu); e.Handled = false; };
            row.Background = Brushes.Transparent;

            if (input) { row.Children.Add(el); row.Children.Add(label); }
            else { row.Children.Add(label); row.Children.Add(el); }
            return row;
        }

        private static object PortTooltip(Port p)
        {
            var sb = new StringBuilder();
            var kind = p is InputPort rp ? (rp.IsRequired ? (rp.IsMissing ? ", REQUIRED – not connected" : ", required") : rp.Optional ? ", optional" : ", has default") : "";
            sb.AppendLine($"{p.Name}  ({NodeHelp.TypeName(p.DataType)}, {p.Access}{kind})");
            if (!string.IsNullOrEmpty(p.Description)) sb.AppendLine(p.Description);
            DataTree data;
            if (p is InputPort ip)
            {
                if (ip.Modifier != PortModifier.None) sb.AppendLine($"Modifier: {ip.Modifier}");
                if (!ip.IsConnected && ip.PersistentData.BranchCount > 0) sb.AppendLine("(stored value)");
                data = ip.CollectedData;
            }
            else data = ((OutputPort)p).Data;
            sb.AppendLine();
            sb.Append(data == null || data.BranchCount == 0 ? "<no data>" : data.ToDisplayString(20, 10));
            return new TextBlock { Text = sb.ToString(), FontFamily = new FontFamily("Consolas"), FontSize = 11 };
        }

        private FrameworkElement BuildCustomControl()
        {
            switch (Node)
            {
                case SliderNode s:
                {
                    var panel = new DockPanel { Margin = new Thickness(6, 4, 6, 0), Width = 200, ToolTip = "Double-click to type a value" };
                    _sliderValue = new TextBlock { Foreground = Theme.BodyText, Width = 52, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                    DockPanel.SetDock(_sliderValue, Dock.Right);
                    _slider = new Slider { VerticalAlignment = VerticalAlignment.Center };
                    _slider.ValueChanged += (o, e) =>
                    {
                        if (_updating) return;
                        s.Value = _slider.Value;
                        UpdateSliderText();
                        _canvas.RequestSolve();
                    };
                    _slider.PreviewMouseLeftButtonDown += (o, e) => e.Handled = false;
                    _slider.MouseLeftButtonDown += (o, e) => e.Handled = true;
                    _sliderEdit = new TextBox { Visibility = Visibility.Collapsed, VerticalContentAlignment = VerticalAlignment.Center, FontFamily = new FontFamily("Consolas"), Height = 22 };
                    panel.PreviewMouseLeftButtonDown += (o, e) =>
                    {
                        if (e.ClickCount != 2 || _sliderEdit.IsVisible) return;
                        e.Handled = true;
                        BeginSliderEdit(s);
                    };
                    _sliderEdit.KeyDown += (o, e) =>
                    {
                        if (e.Key == Key.Enter) { EndSliderEdit(s, true); e.Handled = true; }
                        else if (e.Key == Key.Escape) { EndSliderEdit(s, false); e.Handled = true; }
                    };
                    _sliderEdit.LostKeyboardFocus += (o, e) => { if (_sliderEdit.IsVisible) EndSliderEdit(s, true); };
                    panel.Children.Add(_sliderValue);
                    panel.Children.Add(_sliderEdit);
                    panel.Children.Add(_slider);
                    return panel;
                }
                case RemoteSenderNode rs:
                {
                    _remoteKey = new TextBox { Text = rs.Key, Margin = new Thickness(8, 4, 8, 0), MinWidth = 140, Height = 22, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Name of the channel – receivers with the same name get the data" };
                    void Commit()
                    {
                        if (_remoteKey.Text.Trim() == rs.Key) return;
                        _canvas.Snapshot();
                        var old = rs.Key;
                        rs.AutoKey = false; rs.Key = _remoteKey.Text; _remoteKey.Text = rs.Key;
                        // receivers follow the rename (like renaming a variable)
                        foreach (var r in _canvas.Graph.Nodes.OfType<RemoteReceiverNode>().Where(r => RemoteNodeBase.Same(r.Key, old))) r.Key = rs.Key; _canvas.SetDirty(true); _canvas.RefreshViews(); _canvas.RequestSolve(); }
                    _remoteKey.KeyDown += (o, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };
                    _remoteKey.LostKeyboardFocus += (o, e) => Commit();
                    return _remoteKey;
                }
                case RemoteReceiverNode rr:
                {
                    _remotePick = new ComboBox { IsEditable = true, Text = rr.Key, Margin = new Thickness(8, 4, 8, 0), MinWidth = 140, ToolTip = "Name of the sender to read from" };
                    _remotePick.DropDownOpened += (o, e) =>
                    {
                        var keys = _canvas.Graph.Nodes.OfType<RemoteSenderNode>().Select(n => n.Key).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(k => k).ToList();
                        var t = _remotePick.Text;
                        _remotePick.ItemsSource = keys;
                        _remotePick.Text = t;
                    };
                    void Commit() { var t = _remotePick.Text?.Trim(); if (string.IsNullOrEmpty(t) || t == rr.Key) return; _canvas.Snapshot(); rr.AutoKey = false; rr.Key = t; _canvas.SetDirty(true); _canvas.RefreshViews(); _canvas.RequestSolve(); }
                    _remotePick.SelectionChanged += (o, e) => { if (_remotePick.SelectedItem is string k) { _remotePick.Text = k; Commit(); } };
                    _remotePick.KeyDown += (o, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };
                    _remotePick.LostKeyboardFocus += (o, e) => { if (!_remotePick.IsKeyboardFocusWithin) Commit(); };
                    return _remotePick;
                }
                case BooleanParamNode bp:
                {
                    var ip = bp.Inputs[0];
                    _paramCheck = new CheckBox { Margin = new Thickness(8, 4, 8, 0), Foreground = Theme.BodyText, IsThreeState = false, ToolTip = "Value when nothing is connected (click to switch)" };
                    _paramCheck.Click += (o, e) =>
                    {
                        _canvas.SetPersistentFromText(ip, _paramCheck.IsChecked == true ? "True" : "False");
                        _paramCheck.Content = _paramCheck.IsChecked == true ? "True" : "False";
                    };
                    return _paramCheck;
                }
                case ParamNode pn when !(pn is DataParamNode):
                {
                    var ip = pn.Inputs[0];
                    _paramBox = new TextBox
                    {
                        Margin = new Thickness(8, 4, 8, 0), MinWidth = 110, MaxHeight = 140,
                        AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                        FontFamily = new FontFamily("Consolas"), FontSize = 11,
                        Background = Theme.PanelBackground, Foreground = Theme.PanelText,
                        ToolTip = "Values when nothing is connected – one per line (points as x,y,z, '.' as decimal separator). Enter = new line, Ctrl+Enter or leaving the box = apply.",
                    };
                    void Commit()
                    {
                        if (ip.IsConnected) return;
                        var now = GraphCanvas.PersistentText(ip);
                        if (_paramBox.Text.Replace("\r\n", "\n").Trim() == now.Replace("\r\n", "\n").Trim()) return;
                        _canvas.SetPersistentFromText(ip, _paramBox.Text);
                        _paramBox.Text = GraphCanvas.PersistentText(ip);
                    }
                    _paramBox.LostKeyboardFocus += (o, e) => Commit();
                    _paramBox.PreviewKeyDown += (o, e) =>
                    {
                        if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { Commit(); e.Handled = true; }
                        else if (e.Key == Key.Escape) { _paramBox.Text = GraphCanvas.PersistentText(ip); e.Handled = true; }
                    };
                    return _paramBox;
                }
                case ToggleNode t:
                {
                    _toggle = new CheckBox { Content = "", Margin = new Thickness(8, 4, 8, 0), Foreground = Theme.BodyText };
                    _toggle.Click += (o, e) => { t.Value = _toggle.IsChecked == true; _toggle.Content = t.Value ? "True" : "False"; _canvas.RequestSolve(); };
                    return _toggle;
                }
                case ButtonNode b:
                {
                    var btn = new Button { Content = "Run", Margin = new Thickness(8, 4, 8, 0), Padding = new Thickness(10, 2, 10, 2) };
                    btn.Click += (o, e) => b.Press();
                    return btn;
                }
                case PanelNode p:
                {
                    _panelBox = new TextBox
                    {
                        Width = p.BoxWidth,
                        Height = p.BoxHeight,
                        AcceptsReturn = true,
                        TextWrapping = TextWrapping.NoWrap,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                        FontFamily = new FontFamily("Consolas"),
                        FontSize = 11,
                        Background = Theme.PanelBackground,
                        Foreground = Theme.PanelText,
                    };
                    _panelBox.LostKeyboardFocus += (o, e) =>
                    {
                        if (p.Inputs[0].IsConnected || _panelBox.Text == p.Text) return;
                        _canvas.Snapshot();
                        p.Text = _panelBox.Text;
                        _canvas.RequestSolve();
                    };
                    var host = new Grid { Margin = new Thickness(6, 4, 6, 0) };
                    host.Children.Add(_panelBox);
                    var grip = new Thumb { Width = 12, Height = 12, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Cursor = Cursors.SizeNWSE, ToolTip = "Drag to resize" };
                    grip.Template = GripTemplate();
                    grip.DragStarted += (o, e) => _canvas.Snapshot();
                    grip.DragDelta += (o, e) =>
                    {
                        p.BoxWidth = Math.Max(MinBoxWidth(), _panelBox.Width + e.HorizontalChange);
                        p.BoxHeight = Math.Max(20, _panelBox.Height + e.VerticalChange);
                        _panelBox.Width = p.BoxWidth;
                        _panelBox.Height = p.BoxHeight;
                    };
                    grip.DragCompleted += (o, e) => _canvas.SetDirty(true);
                    grip.PreviewMouseLeftButtonDown += (o, e) => { /* keep the node from starting a drag */ };
                    grip.MouseLeftButtonDown += (o, e) => e.Handled = true;
                    host.Children.Add(grip);
                    Loaded += (o, e) =>
                    {
                        var min = MinBoxWidth();
                        if (_panelBox.Width < min) { p.BoxWidth = min; _panelBox.Width = min; }
                    };
                    return host;
                }
                case ValuePickerNode v:
                {
                    _picker = new ComboBox { Margin = new Thickness(6, 4, 6, 0), MinWidth = 120 };
                    _picker.SelectionChanged += (o, e) =>
                    {
                        if (_updating || _picker.SelectedIndex < 0) return;
                        v.SelectedIndex = _picker.SelectedIndex;
                        _canvas.RequestSolve();
                    };
                    return _picker;
                }
            }
            return null;
        }

        private void BeginSliderEdit(SliderNode s)
        {
            _sliderEdit.Text = s.Value.ToString("0.##########", CultureInfo.InvariantCulture);
            _slider.Visibility = Visibility.Collapsed;
            _sliderValue.Visibility = Visibility.Collapsed;
            _sliderEdit.Visibility = Visibility.Visible;
            Dispatcher.BeginInvoke(new Action(() => { _sliderEdit.Focus(); _sliderEdit.SelectAll(); }), System.Windows.Threading.DispatcherPriority.Input);
        }

        private void EndSliderEdit(SliderNode s, bool apply)
        {
            var txt = _sliderEdit.Text.Trim().Replace(',', '.');
            _sliderEdit.Visibility = Visibility.Collapsed;
            _slider.Visibility = Visibility.Visible;
            _sliderValue.Visibility = Visibility.Visible;
            if (apply && double.TryParse(txt, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && Math.Abs(v - s.Value) > 1e-12)
            {
                _canvas.Snapshot();
                int dot = txt.IndexOf('.');
                if (dot >= 0 && txt.IndexOfAny(new[] { 'e', 'E' }) < 0) s.Decimals = Math.Max(s.Decimals, Math.Min(6, txt.Length - dot - 1));
                if (v < s.Min) s.Min = v;     // typed values outside the range extend it
                if (v > s.Max) s.Max = v;
                s.Value = v;
                s.Expire();
                _canvas.SetDirty(true);
                _canvas.RequestSolve();
            }
            Refresh();
        }

        private static ControlTemplate GripTemplate()
        {
            var t = new ControlTemplate(typeof(Thumb));
            var path = new FrameworkElementFactory(typeof(Path));
            path.SetValue(Path.DataProperty, Geometry.Parse("M11,1 L1,11 M11,5 L5,11 M11,9 L9,11"));
            path.SetValue(Path.StrokeProperty, Theme.TextDim);
            path.SetValue(Path.StrokeThicknessProperty, 1.2);
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            bd.AppendChild(path);
            t.VisualTree = bd;
            return t;
        }

        private double _zoom = 1;

        /// <summary>Called when the canvas zoom changes: selection stays visible when zoomed out.</summary>
        /// <summary>Below this zoom only the node body is drawn (no texts, symbols, ports).</summary>
        public const double DetailZoom = 0.45;
        private bool _lowDetail;

        public void SetZoom(double zoom)
        {
            if (Math.Abs(zoom - _zoom) < 1e-3) return;
            _zoom = zoom;
            UpdateBorder();
            bool low = zoom < DetailZoom;
            if (low != _lowDetail && Child is UIElement content)
            {
                _lowDetail = low;
                content.Visibility = low ? Visibility.Hidden : Visibility.Visible;   // Hidden keeps the size: no re-layout
            }
        }

        private void UpdateSliderText()
        {
            if (Node is SliderNode s) _sliderValue.Text = s.Value.ToString("F" + Math.Max(0, s.Decimals), CultureInfo.InvariantCulture);
        }

        /// <summary>Updates title, colors, messages and inline controls from the node state.</summary>
        public void Refresh()
        {
            _updating = true;
            try
            {
                _title.Text = IsCollapsed ? CollapsedTitle : FullTitle;
                if (!string.IsNullOrEmpty(Node.PresetName)) _title.ToolTip = "From custom preset '" + Node.PresetName + "'";
                _header.Background = Theme.HeaderGradient(Node);
                _title.Foreground = Theme.HeaderText(Node);
                UpdateBorder();
                if (Node.State == NodeState.Error) { _badge.Visibility = Visibility.Visible; _badge.Background = Theme.HeaderError; _badgeText.Text = "✕"; }
                else if (Node.State == NodeState.Warning) { _badge.Visibility = Visibility.Visible; _badge.Background = Theme.HeaderWarning; _badgeText.Text = "?"; }
                else _badge.Visibility = Visibility.Collapsed;
                Opacity = Node.Enabled ? 1.0 : 0.6;
                _header.Opacity = Node.Preview ? 1.0 : 0.5;   // preview off: dimmed header

                // footer hint: missing required inputs first, otherwise the first error/warning
                var missing = Node.Inputs.Where(i => i.IsMissing).Select(i => i.Name).ToList();
                string hint = null;
                Brush hintColor = Theme.HintText;
                if (missing.Count > 0) hint = "Needs: " + string.Join(", ", missing);
                else
                {
                    var msg = Node.Messages.FirstOrDefault(m => m.Level == MessageLevel.Error) ?? Node.Messages.FirstOrDefault(m => m.Level == MessageLevel.Warning);
                    if (msg != null) { hint = msg.Text; if (msg.Level == MessageLevel.Error) hintColor = Theme.Missing; }
                }
                if (hint != null && hint.Length > 120) hint = hint.Substring(0, 117) + "…";
                _hint.Text = hint ?? "";
                _hint.Foreground = hintColor;
                _footer.Visibility = hint == null || IsCollapsed ? Visibility.Collapsed : Visibility.Visible;

                foreach (var kv in _inputLabels)
                {
                    var mod = kv.Key.Modifier;
                    var suffix = "";
                    if (mod.HasFlag(PortModifier.Collapse)) suffix += " ↓";
                    if (mod.HasFlag(PortModifier.Separate)) suffix += " ↑";
                    if (mod.HasFlag(PortModifier.Compact)) suffix += " ~";
                    if (mod.HasFlag(PortModifier.Reverse)) suffix += " ⇄";
                    kv.Value.Text = kv.Key.Name + (kv.Key.IsRequired ? " *" : "") + suffix;
                    kv.Value.Foreground = kv.Key.IsMissing ? Theme.Missing : mod != PortModifier.None ? Theme.ModifierMark : Theme.BodyTextDim;
                }
                foreach (var kv in _ports)
                {
                    if (!(kv.Key is InputPort ip)) continue;
                    if (ip.IsMissing) kv.Value.Stroke = Theme.Missing;
                    else if (!ip.IsConnected && ip.PersistentData.BranchCount > 0 && !ip.PersistentData.IsEmpty) kv.Value.Stroke = Theme.ModifierMark;
                    else kv.Value.Stroke = ip.IsRequired ? Theme.NodeBody : Theme.Port(ip);
                }

                switch (Node)
                {
                    case RemoteSenderNode rsn:
                        if (!_remoteKey.IsKeyboardFocusWithin && _remoteKey.Text != rsn.Key) _remoteKey.Text = rsn.Key;
                        _remoteKey.ToolTip = rsn.AutoKey ? "Name taken from the connected input – type to set your own" : "Name of the channel – receivers with the same name get the data";
                        break;
                    case RemoteReceiverNode rrn:
                        if (!_remotePick.IsKeyboardFocusWithin && _remotePick.Text != rrn.Key) _remotePick.Text = rrn.Key;
                        break;
                    case SliderNode s:
                        _slider.Minimum = s.Min;
                        _slider.Maximum = s.Max;
                        _slider.SmallChange = Math.Pow(10, -s.Decimals);
                        _slider.TickFrequency = Math.Pow(10, -s.Decimals);
                        _slider.IsSnapToTickEnabled = true;
                        _slider.Value = s.Value;
                        UpdateSliderText();
                        break;
                    case BooleanParamNode bp when _paramCheck != null:
                    {
                        var ip = bp.Inputs[0];
                        var v = ip.PersistentData.AllData().FirstOrDefault();
                        _paramCheck.IsChecked = v is bool bv && bv;
                        _paramCheck.Content = ip.IsConnected ? "(connected)" : _paramCheck.IsChecked == true ? "True" : "False";
                        _paramCheck.IsEnabled = !ip.IsConnected;
                        break;
                    }
                    case ParamNode pn when _paramBox != null:
                    {
                        var ip = pn.Inputs[0];
                        _paramBox.IsReadOnly = ip.IsConnected;
                        _paramBox.Opacity = ip.IsConnected ? 0.5 : 1;
                        var ptxt = ip.IsConnected ? "(connected)" : GraphCanvas.PersistentText(ip);
                        if (!_paramBox.IsKeyboardFocusWithin && _paramBox.Text != ptxt) _paramBox.Text = ptxt;
                        break;
                    }
                    case ToggleNode t:
                        _toggle.IsChecked = t.Value;
                        _toggle.Content = t.Value ? "True" : "False";
                        break;
                    case PanelNode p:
                        _panelBox.IsReadOnly = p.Inputs[0].IsConnected;
                        var txt = p.Inputs[0].IsConnected ? p.DisplayText : p.Text;
                        if (!_panelBox.IsKeyboardFocusWithin && _panelBox.Text != txt) _panelBox.Text = txt;
                        break;
                    case ValuePickerNode v:
                        var names = v.Items.Select(i => i.Key).ToList();
                        if (!_picker.Items.Cast<string>().SequenceEqual(names))
                        {
                            _picker.Items.Clear();
                            foreach (var n in names) _picker.Items.Add(n);
                        }
                        _picker.SelectedIndex = Math.Min(v.SelectedIndex, names.Count - 1);
                        break;
                }
            }
            finally { _updating = false; }
        }
    }

    /// <summary>Tag of the single dot that stands for several ports of a collapsed node.</summary>
    internal sealed class MergedPorts
    {
        public MergedPorts(Node node, List<Port> ports, bool input) { Node = node; Ports = ports; IsInput = input; }
        public Node Node { get; }
        public List<Port> Ports { get; }
        public bool IsInput { get; }
    }
}
