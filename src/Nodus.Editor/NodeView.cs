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
using System.Windows.Shapes;
using Nodus.Core.Data;
using Nodus.Core.Graph;
using Nodus.Core.Nodes;

namespace Nodus.Editor
{
    /// <summary>Visual representation of a node: header, input/output ports and optional inline control.</summary>
    internal sealed class NodeView : Border
    {
        public Node Node { get; }
        private readonly GraphCanvas _canvas;
        private readonly Border _header;
        private readonly TextBlock _title;
        private readonly Dictionary<Port, Ellipse> _ports = new Dictionary<Port, Ellipse>();
        private readonly Dictionary<InputPort, TextBlock> _inputLabels = new Dictionary<InputPort, TextBlock>();
        private TextBox _panelBox;
        private Slider _slider;
        private TextBlock _sliderValue;
        private CheckBox _toggle;
        private ComboBox _picker;
        private bool _updating;
        private bool _selected;

        public const double PortSize = 10;

        public NodeView(Node node, GraphCanvas canvas)
        {
            Node = node;
            _canvas = canvas;
            CornerRadius = new CornerRadius(5);
            BorderThickness = new Thickness(1.5);
            BorderBrush = Theme.NodeBorder;
            Background = Theme.NodeBody;
            MinWidth = 90;
            SnapsToDevicePixels = true;

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _title = new TextBlock { Foreground = Theme.Text, FontWeight = FontWeights.SemiBold, FontSize = 12, Margin = new Thickness(8, 3, 8, 3), TextTrimming = TextTrimming.CharacterEllipsis };
            _header = new Border { CornerRadius = new CornerRadius(4, 4, 0, 0), Child = _title, Cursor = Cursors.SizeAll };
            root.Children.Add(_header);

            var custom = BuildCustomControl();
            if (custom != null)
            {
                Grid.SetRow(custom, 1);
                root.Children.Add(custom);
            }

            var ports = BuildPorts();
            Grid.SetRow(ports, 2);
            root.Children.Add(ports);

            Child = root;
            Refresh();

            _header.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount == 2) { _canvas.RenameNode(this); e.Handled = true; }
                else _canvas.BeginNodeDrag(this, e);
            };
            MouseLeftButtonDown += (s, e) => { if (!e.Handled) _canvas.BeginNodeDrag(this, e); };
            ContextMenu = new ContextMenu();
            ContextMenuOpening += (s, e) => _canvas.FillNodeMenu(this, ContextMenu);
        }

        public bool IsSelected
        {
            get => _selected;
            set
            {
                _selected = value;
                BorderBrush = value ? Theme.NodeSelected : Theme.NodeBorder;
                BorderThickness = new Thickness(value ? 2 : 1.5);
            }
        }

        public IEnumerable<KeyValuePair<Port, Ellipse>> PortEllipses => _ports;

        public Ellipse EllipseOf(Port p) => _ports.TryGetValue(p, out var e) ? e : null;

        /// <summary>Rebuilds the port area (after inputs were added/removed).</summary>
        public void RebuildPorts()
        {
            var root = (Grid)Child;
            var old = root.Children.Cast<UIElement>().FirstOrDefault(c => Grid.GetRow(c) == 2);
            if (old != null) root.Children.Remove(old);
            _ports.Clear();
            _inputLabels.Clear();
            var p = BuildPorts();
            Grid.SetRow(p, 2);
            root.Children.Add(p);
            Refresh();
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
            var row = new StackPanel { Orientation = Orientation.Horizontal, Height = 18, HorizontalAlignment = input ? HorizontalAlignment.Left : HorizontalAlignment.Right };
            var el = new Ellipse
            {
                Width = PortSize,
                Height = PortSize,
                Fill = Theme.Port(p),
                Stroke = Theme.NodeBody,
                StrokeThickness = 1.5,
                Tag = p,
                Cursor = Cursors.Cross,
                Margin = new Thickness(input ? -PortSize / 2 - 1 : 4, 0, input ? 4 : -PortSize / 2 - 1, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            _ports[p] = el;
            var label = new TextBlock { Text = p.NickName, Foreground = Theme.TextDim, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Tag = p };
            if (input && ((InputPort)p).Optional) label.FontStyle = FontStyles.Italic;
            if (input) _inputLabels[(InputPort)p] = label;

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
            sb.AppendLine($"{p.Name}  ({p.DataType.Name}, {p.Access})");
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
                    var panel = new DockPanel { Margin = new Thickness(6, 4, 6, 0), Width = 200 };
                    _sliderValue = new TextBlock { Foreground = Theme.Text, Width = 52, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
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
                    panel.Children.Add(_sliderValue);
                    panel.Children.Add(_slider);
                    return panel;
                }
                case ToggleNode t:
                {
                    _toggle = new CheckBox { Content = "", Margin = new Thickness(8, 4, 8, 0), Foreground = Theme.Text };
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
                        Width = 220,
                        Height = 120,
                        Margin = new Thickness(6, 4, 6, 0),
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
                    return _panelBox;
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
                _title.Text = Node.DisplayName;
                _header.Background = Theme.Header(Node);
                Opacity = Node.Enabled ? 1.0 : 0.6;

                var sb = new StringBuilder();
                sb.AppendLine(Node.Info?.Name);
                if (!string.IsNullOrEmpty(Node.Info?.Description)) sb.AppendLine(Node.Info.Description);
                if (Node.Lacing != Lacing.Longest) sb.AppendLine($"Lacing: {Node.Lacing}");
                foreach (var m in Node.Messages) sb.AppendLine(m.ToString());
                if (Node.State != NodeState.Unsolved) sb.Append($"Solved in {Node.LastSolveTime.TotalMilliseconds:0.#} ms");
                _header.ToolTip = sb.ToString().TrimEnd();

                foreach (var kv in _inputLabels)
                {
                    var mod = kv.Key.Modifier;
                    var suffix = "";
                    if (mod.HasFlag(PortModifier.Collapse)) suffix += " ↓";
                    if (mod.HasFlag(PortModifier.Separate)) suffix += " ↑";
                    if (mod.HasFlag(PortModifier.Simplify)) suffix += " ~";
                    if (mod.HasFlag(PortModifier.Reverse)) suffix += " ⇄";
                    kv.Value.Text = kv.Key.NickName + suffix;
                    kv.Value.Foreground = mod != PortModifier.None ? Theme.ModifierMark : Theme.TextDim;
                }
                foreach (var kv in _ports)
                {
                    if (kv.Key is InputPort ip && !ip.IsConnected && ip.PersistentData.BranchCount > 0 && !ip.PersistentData.IsEmpty)
                        kv.Value.Stroke = Theme.ModifierMark;
                    else kv.Value.Stroke = Theme.NodeBody;
                }

                switch (Node)
                {
                    case SliderNode s:
                        _slider.Minimum = s.Min;
                        _slider.Maximum = s.Max;
                        _slider.SmallChange = Math.Pow(10, -s.Decimals);
                        _slider.TickFrequency = Math.Pow(10, -s.Decimals);
                        _slider.IsSnapToTickEnabled = true;
                        _slider.Value = s.Value;
                        UpdateSliderText();
                        break;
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
}
