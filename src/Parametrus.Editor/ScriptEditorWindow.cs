// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Highlighting;
using Parametrus.Core.Graph;
using Parametrus.Scripting;

namespace Parametrus.Editor
{
    /// <summary>Code editor for a C# Script node: code with highlighting, inputs/outputs, compile check.</summary>
    internal sealed class ScriptEditorWindow : Window
    {
        private readonly ScriptNode _node;
        private readonly TextEditor _editor = new TextEditor();
        private readonly ObservableCollection<ScriptParam> _ins, _outs;
        private readonly ListBox _errors = new ListBox();
        private readonly TextBlock _signature = new TextBlock();

        public ScriptEditorWindow(ScriptNode node)
        {
            _node = node;
            Title = $"C# Script – {node.DisplayName}";
            Width = 1100; Height = 720;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Theme.ChromeBackground;
            _ins = new ObservableCollection<ScriptParam>(node.InputDefs.Select(p => p.Clone()));
            _outs = new ObservableCollection<ScriptParam>(node.OutputDefs.Select(p => p.Clone()));

            _editor.Text = node.Code;
            _editor.FontFamily = new FontFamily("Consolas");
            _editor.FontSize = 13;
            _editor.ShowLineNumbers = true;
            _editor.SyntaxHighlighting = HighlightingManager.Instance.GetDefinition("C#");
            _editor.Options.ConvertTabsToSpaces = true;
            _editor.Options.IndentationSize = 4;
            _editor.Background = Brushes.White;
            _editor.Padding = new Thickness(4);

            var left = new DockPanel { Width = 330, Margin = new Thickness(8, 8, 4, 8) };
            var portsPanel = new StackPanel();
            portsPanel.Children.Add(Header("Inputs"));
            portsPanel.Children.Add(ParamGrid(_ins));
            portsPanel.Children.Add(ParamButtons(_ins, "x"));
            portsPanel.Children.Add(Header("Outputs"));
            portsPanel.Children.Add(ParamGrid(_outs));
            portsPanel.Children.Add(ParamButtons(_outs, "result"));
            portsPanel.Children.Add(new TextBlock
            {
                Foreground = Theme.TextDim, TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 10, 0, 0),
                Text = "Type: object, double, int, bool, string, Point3, Vector3, Line3, Plane3, Polyline3, Interval or a full .NET name " +
                       "(e.g. Tekla.Structures.Model.Beam).\nAccess: Item = one value per run, List = List<T>, Tree = DataTree.\n\n" +
                       "In the code: inputs are variables, outputs are assigned (result = …). Print(…) writes to Log, Warn(…)/Error(…) mark the node. " +
                       "Using lines at the top are allowed. Helper methods/classes go below a line '// ---- members ----'.\n\n" +
                       "The code runs with full rights on this PC (files, Tekla model).",
            });
            left.Children.Add(new ScrollViewer { Content = portsPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

            _signature.Foreground = Theme.TextDim;
            _signature.FontFamily = new FontFamily("Consolas");
            _signature.FontSize = 11;
            _signature.Margin = new Thickness(4, 8, 8, 4);
            _signature.TextTrimming = TextTrimming.CharacterEllipsis;
            _errors.Height = 110;
            _errors.FontFamily = new FontFamily("Consolas");
            _errors.FontSize = 11.5;
            _errors.MouseDoubleClick += (s, e) => { if (_errors.SelectedItem is ListBoxItem li && li.Tag is int line && line > 0) GoTo(line); };

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 8, 8) };
            Button B(string text, string tip, Action a, bool isDefault = false, bool isCancel = false)
            {
                var b = new Button { Content = text, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(6, 0, 0, 0), ToolTip = tip, IsDefault = isDefault, IsCancel = isCancel };
                b.Click += (s, e) => a();
                buttons.Children.Add(b);
                return b;
            }
            B("Check (F5)", "Compile and show errors without closing", () => Check());
            B("Apply", "Apply to the node and run", () => Apply(false));
            B("OK", "Apply and close", () => Apply(true));
            B("Cancel", "Discard changes", () => { DialogResult = false; }, isCancel: true);

            var right = new DockPanel { Margin = new Thickness(4, 0, 0, 0) };
            DockPanel.SetDock(_signature, Dock.Top);
            right.Children.Add(_signature);
            DockPanel.SetDock(buttons, Dock.Bottom);
            right.Children.Add(buttons);
            DockPanel.SetDock(_errors, Dock.Bottom);
            right.Children.Add(_errors);
            right.Children.Add(new Border { Child = _editor, BorderBrush = Theme.NodeBorder, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 6) });

            var root = new DockPanel();
            DockPanel.SetDock(left, Dock.Left);
            root.Children.Add(left);
            root.Children.Add(right);
            Content = root;

            InputBindings.Add(new KeyBinding(new RelayCommand(() => Check()), Key.F5, ModifierKeys.None));
            InputBindings.Add(new KeyBinding(new RelayCommand(() => Apply(true)), Key.Enter, ModifierKeys.Control));
            _ins.CollectionChanged += (s, e) => UpdateSignature();
            _outs.CollectionChanged += (s, e) => UpdateSignature();
            UpdateSignature();
            Loaded += (s, e) => { _editor.Focus(); Check(); };
        }

        private static TextBlock Header(string t) => new TextBlock { Text = t, Foreground = Theme.Text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 4) };

        private DataGrid ParamGrid(ObservableCollection<ScriptParam> items)
        {
            var g = new DataGrid
            {
                ItemsSource = items, AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false, CanUserSortColumns = false,
                HeadersVisibility = DataGridHeadersVisibility.Column, MinHeight = 60, MaxHeight = 220, SelectionMode = DataGridSelectionMode.Single,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            };
            g.Columns.Add(new DataGridTextColumn { Header = "Name", Binding = new Binding("Name") { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus }, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            var view = new FrameworkElementFactory(typeof(TextBlock));
            view.SetBinding(TextBlock.TextProperty, new Binding("Type"));
            view.SetValue(TextBlock.MarginProperty, new Thickness(2, 0, 2, 0));
            var edit = new FrameworkElementFactory(typeof(ComboBox));
            edit.SetValue(ComboBox.IsEditableProperty, true);
            edit.SetValue(ComboBox.ItemsSourceProperty, ScriptCompiler.TypeAliases);
            edit.SetBinding(ComboBox.TextProperty, new Binding("Type") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
            g.Columns.Add(new DataGridTemplateColumn
            {
                Header = "Type", Width = 105,
                CellTemplate = new DataTemplate { VisualTree = view },
                CellEditingTemplate = new DataTemplate { VisualTree = edit },
            });
            g.Columns.Add(new DataGridComboBoxColumn { Header = "Access", Width = 62, ItemsSource = Enum.GetValues(typeof(Access)), SelectedItemBinding = new Binding("Access") });
            g.CellEditEnding += (s, e) => Dispatcher.BeginInvoke(new Action(UpdateSignature));
            g.Tag = "grid";
            return g;
        }

        private FrameworkElement ParamButtons(ObservableCollection<ScriptParam> items, string baseName)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
            Button B(string t, string tip, Action a) { var b = new Button { Content = t, Width = 28, Margin = new Thickness(0, 0, 3, 0), ToolTip = tip }; b.Click += (s, e) => a(); p.Children.Add(b); return b; }
            DataGrid Grid() => (DataGrid)((StackPanel)p.Parent).Children[((StackPanel)p.Parent).Children.IndexOf(p) - 1];
            B("+", "Add", () =>
            {
                var n = baseName; int k = 2;
                while (items.Any(i => i.Name == n)) n = baseName + k++;
                items.Add(new ScriptParam { Name = n, Type = "object" });
            });
            B("−", "Remove selected", () => { if (Grid().SelectedItem is ScriptParam sp) items.Remove(sp); });
            B("▲", "Move up", () => Move(items, Grid(), -1));
            B("▼", "Move down", () => Move(items, Grid(), 1));
            return p;
        }

        private static void Move(ObservableCollection<ScriptParam> items, DataGrid g, int d)
        {
            if (!(g.SelectedItem is ScriptParam sp)) return;
            int i = items.IndexOf(sp), j = i + d;
            if (j < 0 || j >= items.Count) return;
            items.Move(i, j);
            g.SelectedItem = sp;
        }

        private void UpdateSignature()
        {
            _signature.Text = "void Run(" + string.Join(", ", _ins.Select(i => $"{ScriptCompiler.CSharpType(i)} {i.Name}")) + ")   →   " +
                              string.Join(", ", _outs.Select(o => o.Name)) + (_outs.Count > 0 ? ", " : "") + "Log";
        }

        private string Validate()
        {
            var names = _ins.Select(i => i.Name).Concat(_outs.Select(o => o.Name)).ToList();
            foreach (var n in names) { var err = ScriptCompiler.IsValidIdentifier(n); if (err != null) return err; }
            var dup = names.GroupBy(n => n).FirstOrDefault(g => g.Count() > 1);
            if (dup != null) return $"The name '{dup.Key}' is used twice.";
            if (names.Contains("Log") || names.Contains("Print") || names.Contains("Warn") || names.Contains("Error")) return "Log, Print, Warn and Error are reserved names.";
            foreach (var p in _ins.Concat(_outs))
                if (p.Access != Access.Tree && ScriptCompiler.ResolveType(p.Type) == null) return $"Unknown type '{p.Type}' ({p.Name}).";
            return null;
        }

        private bool Check()
        {
            _errors.Items.Clear();
            var v = Validate();
            if (v != null) { _errors.Items.Add(new ListBoxItem { Content = v, Foreground = Brushes.Firebrick }); return false; }
            var res = ScriptCompiler.Compile(ScriptCompiler.BuildSource(_editor.Text, _ins.ToList(), _outs.ToList()));
            foreach (var d in res.Diagnostics.OrderBy(d => d.IsError ? 0 : 1).ThenBy(d => d.Line))
                _errors.Items.Add(new ListBoxItem
                {
                    Content = (d.Line > 0 ? $"Line {d.Line}, col {d.Column}: " : "") + d.Message,
                    Foreground = d.IsError ? Brushes.Firebrick : Brushes.DarkGoldenrod, Tag = d.Line,
                    ToolTip = "Double-click to go to the line",
                });
            if (res.Ok && !res.Diagnostics.Any()) _errors.Items.Add(new ListBoxItem { Content = "✓ Compiled without errors.", Foreground = Brushes.SeaGreen });
            return res.Ok;
        }

        private void GoTo(int line)
        {
            if (line < 1 || line > _editor.Document.LineCount) return;
            var l = _editor.Document.GetLineByNumber(line);
            _editor.Select(l.Offset, l.Length);
            _editor.ScrollToLine(line);
            _editor.Focus();
        }

        private void Apply(bool close)
        {
            var v = Validate();
            if (v != null) { MessageBox.Show(this, v, "Parametrus", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            Check();   // errors are also shown on the node; applying broken code is allowed
            Applied?.Invoke(_editor.Text, _ins.Select(p => p.Clone()).ToList(), _outs.Select(p => p.Clone()).ToList());
            if (close) DialogResult = true;
        }

        /// <summary>code, inputs, outputs</summary>
        public event Action<string, List<ScriptParam>, List<ScriptParam>> Applied;

        private sealed class RelayCommand : ICommand
        {
            private readonly Action _a;
            public RelayCommand(Action a) { _a = a; }
            public event EventHandler CanExecuteChanged { add { } remove { } }
            public bool CanExecute(object p) => true;
            public void Execute(object p) => _a();
        }
    }

    /// <summary>Editor-side helpers for script nodes.</summary>
    internal static class ScriptEditing
    {
        public static void Edit(GraphCanvas canvas, ScriptNode node)
        {
            var win = new ScriptEditorWindow(node) { Owner = Window.GetWindow(canvas) };
            bool snap = false;
            win.Applied += (code, ins, outs) =>
            {
                if (!snap) { canvas.Snapshot(); snap = true; }
                node.Blocked = false;   // the user just looked at / wrote the code
                node.SetScript(code, ins, outs);
                canvas.ReloadViews(new[] { node });
                canvas.SetDirty(true);
                canvas.RequestSolve();
            };
            win.ShowDialog();
        }

        /// <summary>Replaces a Stair Tower Layout node by an equivalent, editable C# Script node (same ports, wires and values).</summary>
        public static void StairTowerToScript(GraphCanvas canvas, Node layout)
        {
            var g = canvas.Graph;
            canvas.Snapshot();
            var sc = new ScriptNode { Label = layout.Label ?? "Stair Tower (script)" };
            sc.SetScript(ScriptNode.Template("StairTower"), ScriptNode.ParseParams(ScriptNode.StairTowerInputs), ScriptNode.ParseParams(ScriptNode.StairTowerOutputs));
            for (int i = 0; i < layout.Inputs.Count && i < sc.Inputs.Count; i++) sc.Inputs[i].PersistentData = layout.Inputs[i].PersistentData;
            var ins = g.Wires.Where(w => w.Target.Owner == layout).Select(w => (w.Source, w.Target.Index)).ToList();
            var outs = g.Wires.Where(w => w.Source.Owner == layout).Select(w => (w.Source.Index, w.Target)).ToList();
            var grp = g.GroupOf(layout);
            g.Add(sc, layout.X, layout.Y);
            g.Remove(layout, notify: false);
            foreach (var (src, i) in ins) if (i < sc.Inputs.Count) g.Connect(src, sc.Inputs[i]);
            foreach (var (o, dst) in outs) if (o < sc.Outputs.Count) g.Connect(sc.Outputs[o], dst);
            if (grp != null) { grp.Members.Add(sc.Id); if (!g.Groups.Contains(grp)) g.Groups.Add(grp); }
            canvas.ReloadViews(new[] { sc });
            canvas.SetDirty(true);
            canvas.RequestSolve();
            Edit(canvas, sc);
        }

        /// <summary>All script nodes, also inside custom nodes.</summary>
        public static List<ScriptNode> FindScripts(NodeGraph g)
        {
            var list = g.Nodes.OfType<ScriptNode>().ToList();
            foreach (var c in g.Nodes.OfType<Parametrus.Core.Nodes.ComponentNode>()) list.AddRange(FindScripts(c.InnerGraph));
            return list;
        }
    }
}
