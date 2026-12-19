// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Parametrus.Core.Graph;
using Parametrus.Core.Nodes;
using Parametrus.Core.Serialization;

namespace Parametrus.Editor
{
    /// <summary>Creating, editing and unpacking custom components in the editor.</summary>
    internal static class ComponentEditing
    {
        public static void CreateFromSelection(GraphCanvas canvas)
        {
            var sel = canvas.SelectedViews.Select(v => v.Node).ToList();
            if (sel.Count == 0) { Info(canvas, "Select the nodes that should become the custom node first."); return; }
            var owner = Window.GetWindow(canvas);

            if (sel.Count == 1 && !(sel[0] is ComponentNode))
            {
                // one node: store the node itself with its current settings (no nested custom node)
                var node = sel[0];
                var pre = ComponentDefinition.PresetFrom(canvas.Graph, node, node.Label ?? node.Info?.Name ?? "Preset");
                pre.Subcategory = node.Info?.Category ?? "";
                var pdlg = new ComponentPropertiesDialog(pre, true, isNew: true) { Owner = owner };
                if (pdlg.ShowDialog() != true) return;
                pre.Id = ComponentDefinition.MakeId(pre.Name);
                if (pdlg.SaveToLibrary && !TrySave(owner, pre, NewFileName(pre))) return;
                ComponentLibrary.Register(pre);
                canvas.Snapshot();
                node.PresetName = pre.Name;
                canvas.RefreshViews();
                canvas.SetDirty(true);
                return;
            }

            var def = ComponentLibrary.FromSelection(canvas.Graph, sel, "New component", out var srcs, out var dsts);
            var dlg = new ComponentPropertiesDialog(def, true, isNew: true) { Owner = owner };
            if (dlg.ShowDialog() != true) return;
            def.Id = ComponentDefinition.MakeId(def.Name);

            if (dlg.SaveToLibrary && !TrySave(owner, def, NewFileName(def))) return;
            ComponentLibrary.Register(def);

            canvas.Snapshot();
            var inst = ComponentLibrary.ReplaceSelection(canvas.Graph, sel, def, srcs, dsts);
            canvas.ReloadViews(new[] { inst });
            canvas.SetDirty(true);
            canvas.RequestSolve();
        }

        public static void Edit(GraphCanvas canvas, ComponentNode node)
        {
            var def = ComponentLibrary.Find(node.Definition.Id) ?? node.Definition;
            var win = new ComponentEditorWindow(def, node) { Owner = Window.GetWindow(canvas) };
            if (win.ShowDialog() != true) return;
            canvas.Snapshot();
            ComponentLibrary.UpdateInstances(canvas.Graph, def);
            canvas.ReloadViews();
            canvas.SetDirty(true);
            canvas.RequestSolve();
        }

        /// <summary>Replaces an instance by a copy of its content and reconnects the wires.</summary>
        public static void Unpack(GraphCanvas canvas, ComponentNode inst)
        {
            var g = canvas.Graph;
            canvas.Snapshot();
            var ins = Enumerable.Range(0, inst.Inputs.Count).Select(i => g.Wires.Where(w => w.Target == inst.Inputs[i]).Select(w => w.Source).ToList()).ToList();
            var outs = Enumerable.Range(0, inst.Outputs.Count).Select(o => g.Wires.Where(w => w.Source == inst.Outputs[o]).Select(w => w.Target).ToList()).ToList();
            var innerNodes = inst.InnerGraph.Nodes.ToList();
            double ox = inst.X - (innerNodes.Count > 0 ? innerNodes.Average(n => n.X) : 0);
            double oy = inst.Y - (innerNodes.Count > 0 ? innerNodes.Average(n => n.Y) : 0);

            var before = new HashSet<Node>(g.Nodes);
            GraphSerializer.Deserialize(inst.Definition.Graph, g, newIds: true, offsetX: ox, offsetY: oy);
            var added = g.Nodes.Where(n => !before.Contains(n)).ToList();

            // hand over the model objects of the instance to the unpacked nodes
            if (added.Count == innerNodes.Count)
                for (int k = 0; k < added.Count; k++)
                {
                    if (added[k].GetType() != innerNodes[k].GetType()) continue;
                    var st = new Dictionary<string, string>();
                    innerNodes[k].WriteState(st);
                    if (st.Count > 0) added[k].ReadState(st);
                }

            var bIn = added.OfType<ComponentInputNode>().OrderBy(n => n.Y).ThenBy(n => n.X).ToList();
            var bOut = added.OfType<ComponentOutputNode>().OrderBy(n => n.Y).ThenBy(n => n.X).ToList();
            for (int i = 0; i < bIn.Count && i < ins.Count; i++)
            {
                if (ins[i].Count == 0) continue; // not connected: keep the node, it delivers its default
                var targets = g.Wires.Where(w => w.Source.Owner == bIn[i]).Select(w => w.Target).ToList();
                foreach (var src in ins[i]) foreach (var t in targets) g.Connect(src, t);
                g.Remove(bIn[i], false);
                added.Remove(bIn[i]);
            }
            for (int o = 0; o < bOut.Count && o < outs.Count; o++)
            {
                var src = g.Wires.Where(w => w.Target.Owner == bOut[o]).Select(w => w.Source).FirstOrDefault();
                if (src == null) continue;
                foreach (var t in outs[o]) g.Connect(src, t);
                g.Remove(bOut[o], false);
                added.Remove(bOut[o]);
            }
            g.Remove(inst, false);
            foreach (var n in added) g.Expire(n);
            canvas.ReloadViews(added);
            canvas.SetDirty(true);
            canvas.RequestSolve();
        }

        public static void Export(Window owner, ComponentDefinition def)
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export custom node", Filter = "Parametrus custom node (*.prmtrsc)|*.prmtrsc",
                FileName = Path.GetFileName(NewFileName(def)),
            };
            if (dlg.ShowDialog(owner) != true) return;
            try { File.WriteAllText(dlg.FileName, def.ToJson()); }
            catch (Exception ex) { MessageBox.Show(owner, ex.Message, "Parametrus", MessageBoxButton.OK, MessageBoxImage.Warning); }
        }

        /// <summary>Removes a custom node from the library; its file goes to the recycle bin. Instances in open files keep working (the definition is embedded).</summary>
        public static void Delete(Window owner, ComponentDefinition def)
        {
            var file = def.SourceFile;
            var msg = file != null && File.Exists(file)
                ? $"Delete the custom node '{def.Name}' from the library?\n\nThe file is moved to the recycle bin:\n{file}\n\nNodes already placed in open files keep working."
                : $"Remove the custom node '{def.Name}' from the ribbon?\n\nIt is not stored in a library folder (only embedded in a file), so it comes back when such a file is opened.";
            if (MessageBox.Show(owner, msg, "Parametrus", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            if (file != null && File.Exists(file))
            {
                try
                {
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(file, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(owner, $"The file could not be deleted:\n{ex.Message}", "Parametrus", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }
            ComponentLibrary.Remove(def.Id);
        }

        internal static string NewFileName(ComponentDefinition def)
        {
            var safe = new string(def.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray()).Trim();
            if (safe.Length == 0) safe = "component";
            var dir = UserSettings.PersonalComponentFolder;
            var file = Path.Combine(dir, safe + ComponentDefinition.FileExtension);
            for (int i = 2; File.Exists(file); i++) file = Path.Combine(dir, $"{safe} {i}{ComponentDefinition.FileExtension}");
            return file;
        }

        internal static bool TrySave(Window owner, ComponentDefinition def, string file)
        {
            try { ComponentLibrary.Save(def, file); return true; }
            catch (Exception ex)
            {
                MessageBox.Show(owner, $"The component could not be saved to\n{file}\n\n{ex.Message}", "Parametrus", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }

        private static void Info(FrameworkElement e, string text) =>
            MessageBox.Show(Window.GetWindow(e), text, "Parametrus", MessageBoxButton.OK, MessageBoxImage.Information);

        internal static bool Contains(NodeGraph g, string id) =>
            g.Nodes.OfType<ComponentNode>().Any(c => c.Definition.Id == id || Contains(c.InnerGraph, id));
    }

    /// <summary>Name, category, symbol and description of a component.</summary>
    internal sealed class ComponentPropertiesDialog : Window
    {
        private readonly ComponentDefinition _def;
        private readonly TextBox _name, _cat, _sub, _sym, _desc;
        private readonly CheckBox _save;

        public bool SaveToLibrary => _save.IsChecked == true;

        public ComponentPropertiesDialog(ComponentDefinition def, bool saveDefault, bool isNew)
        {
            _def = def;
            Title = isNew ? "Create custom node" : "Custom node properties";
            Width = 460; SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;
            Background = Theme.ChromeBackground;

            var grid = new Grid { Margin = new Thickness(12) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            int row = 0;
            TextBox Field(string label, string value, string tip, bool multi = false)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var l = new TextBlock { Text = label, Foreground = Theme.Text, VerticalAlignment = multi ? VerticalAlignment.Top : VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4) };
                Grid.SetRow(l, row); grid.Children.Add(l);
                var t = new TextBox { Text = value ?? "", Margin = new Thickness(0, 3, 0, 3), ToolTip = tip, AcceptsReturn = multi, TextWrapping = multi ? TextWrapping.Wrap : TextWrapping.NoWrap, Height = multi ? 70 : 24, VerticalContentAlignment = multi ? VerticalAlignment.Top : VerticalAlignment.Center };
                Grid.SetRow(t, row); Grid.SetColumn(t, 1); grid.Children.Add(t);
                row++;
                return t;
            }
            _name = Field("Name", def.Name, "Shown as node title and in the ribbon");
            _cat = Field("Ribbon tab", def.Category, "Category / ribbon tab (default: Custom)");
            _sub = Field("Group", def.Subcategory, "Group inside the tab (optional)");
            _sym = Field("Symbol", def.Symbol, "1–3 characters used as icon, e.g. ⊥, HEA, ★");
            _desc = Field("Description", def.Description, "What the node does – shown in the help tooltip", true);

            var ports = new ComponentNode(def);
            var info = new TextBlock
            {
                Foreground = Theme.TextDim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 4), FontSize = 11,
                Text = $"Inputs: {(ports.Inputs.Count == 0 ? "–" : string.Join(", ", ports.Inputs.Select(i => i.Name + (i.IsRequired ? " *" : ""))))}\n" +
                       $"Outputs: {(ports.Outputs.Count == 0 ? "–" : string.Join(", ", ports.Outputs.Select(o => o.Name)))}\n" +
                       "Port names and order can be changed later with “Edit custom node…”.",
            };
            ports.OnRemoved(null);
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(info, row); Grid.SetColumnSpan(info, 2); grid.Children.Add(info); row++;

            _save = new CheckBox
            {
                Content = "Save in my component library (" + UserSettings.PersonalComponentFolder + ")", IsChecked = saveDefault,
                Foreground = Theme.Text, Margin = new Thickness(0, 4, 0, 4), ToolTip = "Without this the node only lives in the current .prmtrs file.",
            };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(_save, row); Grid.SetColumnSpan(_save, 2); grid.Children.Add(_save); row++;

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            var ok = new Button { Content = isNew ? "Create" : "OK", Width = 80, IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
            ok.Click += (s, e) =>
            {
                if (string.IsNullOrWhiteSpace(_name.Text)) { _name.Focus(); return; }
                _def.Name = _name.Text.Trim();
                _def.Category = string.IsNullOrWhiteSpace(_cat.Text) ? "Custom" : _cat.Text.Trim();
                _def.Subcategory = _sub.Text.Trim();
                _def.Symbol = _sym.Text.Trim();
                _def.Description = _desc.Text.Trim();
                DialogResult = true;
            };
            buttons.Children.Add(ok);
            buttons.Children.Add(new Button { Content = "Cancel", Width = 80, IsCancel = true });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(buttons, row); Grid.SetColumnSpan(buttons, 2); grid.Children.Add(buttons);

            Content = grid;
            Loaded += (s, e) => { _name.Focus(); _name.SelectAll(); };
        }
    }

    /// <summary>Edits the inner graph of a component. Saving updates every instance in the open file.</summary>
    internal sealed class ComponentEditorWindow : Window
    {
        private readonly ComponentDefinition _def;
        private readonly GraphCanvas _canvas = new GraphCanvas { SolveDisabled = true };
        private readonly CheckBox _save;
        private readonly TextBlock _status;

        /// <param name="instance">Instance the editor was opened from: its current input data (and the remote senders around it)
        /// feed the live preview. Null = edit without data (default values only).</param>
        public ComponentEditorWindow(ComponentDefinition def, ComponentNode instance = null)
        {
            _def = def;
            Title = $"Edit custom node – {def.Name}";
            Width = 1200; Height = 760;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Theme.ChromeBackground;

            var bar = new DockPanel { Margin = new Thickness(6, 4, 6, 4), LastChildFill = true };
            Button B(string text, string tip, RoutedEventHandler h)
            {
                var b = new Button { Content = text, Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 6, 0), ToolTip = tip };
                b.Click += h;
                DockPanel.SetDock(b, Dock.Left);
                bar.Children.Add(b);
                return b;
            }
            B("Save & update", "Save the custom node and update all its instances in the open file", (s, e) => SaveAndClose());
            B("Properties…", "Name, ribbon tab, symbol, description", (s, e) =>
            {
                var d = new ComponentPropertiesDialog(_def, _save.IsChecked == true, isNew: false) { Owner = this };
                if (d.ShowDialog() == true) { _save.IsChecked = d.SaveToLibrary; Title = $"Edit custom node – {_def.Name}"; }
            });
            B("Cancel", "Discard the changes", (s, e) => { DialogResult = false; });
            var preview = new CheckBox { Content = "Live preview", Foreground = Theme.Text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0), ToolTip = "Solve the content (inputs: data of the instance the editor was opened from, otherwise their Default values) and show its geometry in the 3D view on the right. Tekla objects created by the preview are deleted when the window closes." };
            preview.Click += (s, e) => { _canvas.SolveDisabled = preview.IsChecked != true; _canvas.Recompute(); };
            DockPanel.SetDock(preview, Dock.Left);
            bar.Children.Add(preview);
            _save = new CheckBox { Content = "Save in library", IsChecked = true, Foreground = Theme.Text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), ToolTip = def.SourceFile ?? UserSettings.PersonalComponentFolder };
            DockPanel.SetDock(_save, Dock.Left);
            bar.Children.Add(_save);
            bar.Children.Add(new TextBlock
            {
                Text = "Ports: “Component Input/Output” nodes (Params › Component). Rename them to name the ports; top-to-bottom = port order. An input with a Default value is optional.",
                Foreground = Theme.TextDim, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 11,
            });
            _status = new TextBlock { Foreground = Theme.Text, Margin = new Thickness(8, 2, 8, 2), FontSize = 11 };

            var dock = new DockPanel();
            DockPanel.SetDock(bar, Dock.Top);
            dock.Children.Add(bar);
            DockPanel.SetDock(_status, Dock.Bottom);
            dock.Children.Add(_status);
            var ribbon = new NodeRibbon(_canvas);
            DockPanel.SetDock(ribbon, Dock.Top);
            dock.Children.Add(ribbon);
            // canvas | splitter | 3D preview of the nodes inside the custom node (filled while "Live preview" is on)
            var work = new Grid();
            work.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            work.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            work.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(380), MinWidth = 0 });
            work.Children.Add(_canvas);
            var splitter = new GridSplitter { Width = 5, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Theme.ChromeBackground, ResizeBehavior = GridResizeBehavior.PreviousAndNext };
            Grid.SetColumn(splitter, 1);
            work.Children.Add(splitter);
            var view3d = new PreviewPanel(_canvas);
            Grid.SetColumn(view3d, 2);
            work.Children.Add(view3d);
            dock.Children.Add(work);
            Content = dock;

            var graph = GraphSerializer.Deserialize(def.Graph).Graph;
            int injected = 0, inputs = graph.Nodes.OfType<ComponentInputNode>().Count();
            if (instance?.InnerGraph != null)
            {
                // snapshot of the data that currently reaches the instance (same node ids as in the definition;
                // fallback: same port order top-to-bottom)
                var mine = graph.Nodes.OfType<ComponentInputNode>().OrderBy(n => n.Y).ThenBy(n => n.X).ToList();
                var theirs = instance.InnerGraph.Nodes.OfType<ComponentInputNode>().OrderBy(n => n.Y).ThenBy(n => n.X).ToList();
                for (int k = 0; k < mine.Count; k++)
                {
                    var src = instance.InnerGraph.Find(mine[k].Id) as ComponentInputNode ?? (k < theirs.Count ? theirs[k] : null);
                    var data = src?.Injected;
                    if ((data == null || data.IsEmpty) && k < instance.Inputs.Count) data = instance.Inputs[k].CollectedData;
                    if (data == null || data.IsEmpty) continue;
                    mine[k].Injected = data.Duplicate();
                    injected++;
                }
                graph.Host = instance;   // remote receivers inside find the senders of the surrounding graph
            }
            _status.Text = instance == null ? "Opened without an instance: inputs use their Default values."
                : injected > 0 ? $"Inputs: data of the selected instance ({injected} of {inputs} input(s)). Switch on Live preview to solve."
                : "The instance has no input data yet (solve the main file first, F5): inputs use their Default values.";
            _canvas.LoadGraph(graph);
            // with data from the instance, solve right away – unless the content would write to the Tekla model
            if (injected > 0 && !WritesTekla(graph))
            {
                preview.IsChecked = true;
                _canvas.SolveDisabled = false;
                Loaded += (s, e) => _canvas.Recompute();
            }
            Loaded += (s, e) => { _canvas.ZoomToFit(); _canvas.Focus(); };
            Closed += (s, e) =>
            {
                // preview objects belong to nobody: delete them
                foreach (var n in _canvas.Graph.Nodes.ToList()) _canvas.Graph.Remove(n, true);
            };
        }

        private static bool WritesTekla(NodeGraph g, int depth = 0) =>
            g.Nodes.Any(n => n is ComponentNode cn ? cn.InnerGraph != null && depth < 20 && WritesTekla(cn.InnerGraph, depth + 1)
                : Parametrus.Core.Hosting.Host.Current.IsModelWriter(n));

        private void SaveAndClose()
        {
            var g = _canvas.Graph;
            if (ComponentEditing.Contains(g, _def.Id))
            {
                MessageBox.Show(this, "A custom node cannot contain itself.", "Parametrus", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!g.Nodes.OfType<ComponentOutputNode>().Any() &&
                MessageBox.Show(this, "The custom node has no “Component Output” and will not return anything. Save anyway?", "Parametrus", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            _def.Graph = ComponentLibrary.StripOwnedObjects(GraphSerializer.Serialize(g));
            _def.Revision++;
            if (_save.IsChecked == true && !ComponentEditing.TrySave(this, _def, _def.SourceFile ?? ComponentEditing.NewFileName(_def))) return;
            ComponentLibrary.Register(_def);
            DialogResult = true;
        }
    }
}
