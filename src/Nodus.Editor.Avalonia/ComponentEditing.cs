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
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Nodus.Core.Graph;
using Nodus.Core.Nodes;
using Nodus.Core.Serialization;

namespace Nodus.Editor.Avalonia
{
    /// <summary>Folders with custom nodes (*.nodusc): own folder plus the folders of the shared user settings file.</summary>
    public static class ComponentFolders
    {
        private static string AppData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        /// <summary>&lt;AppData&gt;/Nodus/Components (Windows %APPDATA%, Linux ~/.config) – same place as the WPF editor.</summary>
        public static string Personal => Path.Combine(AppData, "Nodus", "Components");

        /// <summary>Own folder + "ComponentFolders" of Nodus/user-settings.json (written by the WPF editor; read only here).</summary>
        public static IEnumerable<string> All()
        {
            yield return Personal;
            List<string> extra = new List<string>();
            try
            {
                var file = Path.Combine(AppData, "Nodus", "user-settings.json");
                if (File.Exists(file) && JsonNode.Parse(File.ReadAllText(file))?["ComponentFolders"] is JsonArray a)
                    extra.AddRange(a.Select(x => (string)x).Where(x => !string.IsNullOrWhiteSpace(x)).Select(Environment.ExpandEnvironmentVariables));
            }
            catch { }
            foreach (var f in extra) yield return f;
        }

        public static List<string> Load() => ComponentLibrary.LoadFolders(All());

        public static string NewFileName(ComponentDefinition def)
        {
            var safe = new string(def.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == '/' || c == '\\' ? '_' : c).ToArray()).Trim();
            if (safe.Length == 0) safe = "component";
            var file = Path.Combine(Personal, safe + ComponentDefinition.FileExtension);
            for (int i = 2; File.Exists(file); i++) file = Path.Combine(Personal, $"{safe} {i}{ComponentDefinition.FileExtension}");
            return file;
        }
    }

    /// <summary>Graph operations on custom nodes (no UI).</summary>
    public static class ComponentOps
    {
        /// <summary>Moves a file to the trash (Windows recycle bin, freedesktop trash on Linux); returns an error text or null.</summary>
        public static string MoveToTrash(string file)
        {
            try
            {
                if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows))
                {
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(file, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                    return null;
                }
                var data = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
                if (string.IsNullOrEmpty(data)) data = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
                var trash = System.IO.Path.Combine(data, "Trash");
                System.IO.Directory.CreateDirectory(System.IO.Path.Combine(trash, "files"));
                System.IO.Directory.CreateDirectory(System.IO.Path.Combine(trash, "info"));
                var name = System.IO.Path.GetFileName(file);
                var baseName = System.IO.Path.GetFileNameWithoutExtension(file);
                var ext = System.IO.Path.GetExtension(file);
                for (int i = 2; System.IO.File.Exists(System.IO.Path.Combine(trash, "files", name)) || System.IO.File.Exists(System.IO.Path.Combine(trash, "info", name + ".trashinfo")); i++)
                    name = baseName + "." + i + ext;
                System.IO.File.WriteAllText(System.IO.Path.Combine(trash, "info", name + ".trashinfo"),
                    "[Trash Info]\nPath=" + Uri.EscapeUriString(System.IO.Path.GetFullPath(file)) + "\nDeletionDate=" + DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss") + "\n");
                System.IO.File.Move(file, System.IO.Path.Combine(trash, "files", name));
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        /// <summary>Replaces an instance by a copy of its content and reconnects the wires; returns the added nodes.</summary>
        public static List<Node> Unpack(NodeGraph g, ComponentNode inst)
        {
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
            return added;
        }

        public static bool Contains(NodeGraph g, string id) =>
            g.Nodes.OfType<ComponentNode>().Any(c => c.Definition.Id == id || (c.InnerGraph != null && Contains(c.InnerGraph, id)));

        internal static bool WritesModel(NodeGraph g, int depth = 0) =>
            g.Nodes.Any(n => n is ComponentNode cn ? cn.InnerGraph != null && depth < 20 && WritesModel(cn.InnerGraph, depth + 1)
                : Nodus.Core.Hosting.Host.Current.IsModelWriter(n));

        public static bool TrySave(ComponentDefinition def, string file, out string error)
        {
            error = null;
            try { Directory.CreateDirectory(Path.GetDirectoryName(file)); ComponentLibrary.Save(def, file); return true; }
            catch (Exception ex) { error = $"The custom node could not be saved to\n{file}\n\n{ex.Message}"; return false; }
        }
    }

    /// <summary>Creating, editing, unpacking and exporting custom nodes in the editor.</summary>
    public static class ComponentEditing
    {
        public static async Task CreateFromSelection(Window owner, GraphCanvas canvas)
        {
            var sel = canvas.Selection.ToList();
            if (sel.Count == 0) { await Dialogs.Info(owner, "Nodus", "Select the nodes that should become the custom node first."); return; }

            if (sel.Count == 1 && !(sel[0] is ComponentNode))
            {
                // one node: store the node itself with its current settings (no nested custom node)
                var node = sel[0];
                var pre = ComponentDefinition.PresetFrom(canvas.Graph, node, node.Label ?? node.Info?.Name ?? "Preset");
                pre.Subcategory = node.Info?.Category ?? "";
                var save = await ComponentPropertiesDialog.Show(owner, pre, true, isNew: true);
                if (save == null) return;
                pre.Id = ComponentDefinition.MakeId(pre.Name);
                if (save == true && !ComponentOps.TrySave(pre, ComponentFolders.NewFileName(pre), out var err)) { await Dialogs.Info(owner, "Nodus", err); return; }
                ComponentLibrary.Register(pre);
                canvas.Snapshot();
                node.PresetName = pre.Name;
                canvas.MarkChanged(false);
                return;
            }

            var def = ComponentLibrary.FromSelection(canvas.Graph, sel, "New component", out var srcs, out var dsts);
            var saveLib = await ComponentPropertiesDialog.Show(owner, def, true, isNew: true);
            if (saveLib == null) return;
            def.Id = ComponentDefinition.MakeId(def.Name);
            if (saveLib == true && !ComponentOps.TrySave(def, ComponentFolders.NewFileName(def), out var e2)) { await Dialogs.Info(owner, "Nodus", e2); return; }
            ComponentLibrary.Register(def);

            canvas.Snapshot();
            var inst = ComponentLibrary.ReplaceSelection(canvas.Graph, sel, def, srcs, dsts);
            canvas.SetSelection(inst);
            canvas.MarkChanged();
        }

        public static async Task<bool> Edit(Window owner, GraphCanvas canvas, ComponentNode node)
        {
            var def = ComponentLibrary.Find(node.Definition.Id) ?? node.Definition;
            var win = new ComponentEditorWindow(def, node);
            var ok = await win.ShowDialog<bool>(owner);
            if (!ok) return false;
            canvas.Snapshot();
            ComponentLibrary.UpdateInstances(canvas.Graph, def);
            canvas.MarkChanged();
            return true;
        }

        public static async Task Export(Window owner, ComponentDefinition def)
        {
            var f = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export custom node", DefaultExtension = "nodusc", SuggestedFileName = Path.GetFileName(ComponentFolders.NewFileName(def)),
                FileTypeChoices = new[] { new FilePickerFileType("Nodus custom node") { Patterns = new[] { "*.nodusc" } } },
            });
            var path = f?.TryGetLocalPath();
            if (path == null) return;
            try { File.WriteAllText(path, def.ToJson()); }
            catch (Exception ex) { await Dialogs.Info(owner, "Nodus", ex.Message); }
        }
    }

    /// <summary>Name, category, symbol and description of a custom node.</summary>
    public sealed class ComponentPropertiesDialog : Window
    {
        private readonly ComponentDefinition _def;
        private readonly TextBox _name, _cat, _sub, _sym, _desc;
        private readonly CheckBox _save;
        private bool? _result;

        /// <summary>null = cancelled, otherwise "save in library".</summary>
        public static async Task<bool?> Show(Window owner, ComponentDefinition def, bool saveDefault, bool isNew)
        {
            var d = new ComponentPropertiesDialog(def, saveDefault, isNew);
            await d.ShowDialog(owner);
            return d._result;
        }

        public ComponentPropertiesDialog(ComponentDefinition def, bool saveDefault, bool isNew)
        {
            _def = def;
            Title = isNew ? "Create custom node" : "Custom node properties";
            Width = 480; SizeToContent = SizeToContent.Height; CanResize = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var grid = new Grid { Margin = new Thickness(12), ColumnDefinitions = new ColumnDefinitions("110,*") };
            int row = 0;
            TextBox Field(string label, string value, string tip, bool multi = false)
            {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var l = new TextBlock { Text = label, VerticalAlignment = multi ? VerticalAlignment.Top : VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4) };
                Grid.SetRow(l, row); grid.Children.Add(l);
                var t = new TextBox { Text = value ?? "", Margin = new Thickness(0, 3), AcceptsReturn = multi, TextWrapping = multi ? TextWrapping.Wrap : TextWrapping.NoWrap, Height = multi ? 70 : double.NaN };
                ToolTip.SetTip(t, tip);
                Grid.SetRow(t, row); Grid.SetColumn(t, 1); grid.Children.Add(t);
                row++;
                return t;
            }
            _name = Field("Name", def.Name, "Shown as node title and in the node search");
            _cat = Field("Category", def.Category, "Category (default: Custom)");
            _sub = Field("Group", def.Subcategory, "Group inside the category (optional)");
            _sym = Field("Symbol", def.Symbol, "1–3 characters used as icon, e.g. ⊥, HEA, ★");
            _desc = Field("Description", def.Description, "What the node does", true);

            var ports = new ComponentNode(def);
            var info = new TextBlock
            {
                Foreground = EditorTheme.TextDim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 4), FontSize = 11,
                Text = $"Inputs: {(ports.Inputs.Count == 0 ? "–" : string.Join(", ", ports.Inputs.Select(i => i.Name + (i.IsRequired ? " *" : ""))))}\n" +
                       $"Outputs: {(ports.Outputs.Count == 0 ? "–" : string.Join(", ", ports.Outputs.Select(o => o.Name)))}\n" +
                       "Port names and order can be changed later with “Edit custom node…”.",
            };
            ports.OnRemoved(null);
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(info, row); Grid.SetColumnSpan(info, 2); grid.Children.Add(info); row++;

            _save = new CheckBox { Content = "Save in my library (" + ComponentFolders.Personal + ")", IsChecked = saveDefault, Margin = new Thickness(0, 4) };
            ToolTip.SetTip(_save, "Without this the node only lives in the current .nodus file.");
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(_save, row); Grid.SetColumnSpan(_save, 2); grid.Children.Add(_save); row++;

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 6, Margin = new Thickness(0, 8, 0, 0) };
            var ok = new Button { Content = isNew ? "Create" : "OK", MinWidth = 80, IsDefault = true };
            ok.Click += (s, e) =>
            {
                if (string.IsNullOrWhiteSpace(_name.Text)) { _name.Focus(); return; }
                _def.Name = _name.Text.Trim();
                _def.Category = string.IsNullOrWhiteSpace(_cat.Text) ? "Custom" : _cat.Text.Trim();
                _def.Subcategory = (_sub.Text ?? "").Trim();
                _def.Symbol = (_sym.Text ?? "").Trim();
                _def.Description = (_desc.Text ?? "").Trim();
                _result = _save.IsChecked == true;
                Close();
            };
            var cancel = new Button { Content = "Cancel", MinWidth = 80, IsCancel = true };
            cancel.Click += (s, e) => Close();
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(buttons, row); Grid.SetColumnSpan(buttons, 2); grid.Children.Add(buttons);

            Content = grid;
            Opened += (s, e) => { _name.Focus(); _name.SelectAll(); };
        }
    }

    /// <summary>Edits the inner graph of a custom node. Saving updates every instance in the open file.</summary>
    public sealed class ComponentEditorWindow : Window
    {
        private readonly ComponentDefinition _def;
        private readonly GraphCanvas _canvas = new GraphCanvas { SolveDisabled = true };
        private readonly CheckBox _save, _preview;
        private readonly TextBlock _status;

        public GraphCanvas Canvas => _canvas;

        /// <param name="instance">Instance the editor was opened from: its current input data feeds the live preview.</param>
        public ComponentEditorWindow(ComponentDefinition def, ComponentNode instance = null)
        {
            _def = def;
            Title = $"Edit custom node – {def.Name}";
            Width = 1200; Height = 760;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = EditorTheme.Panel;
            Icon = AvaloniaEditor.Icon();

            var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(6, 4) };
            void B(string text, string tip, Action a) { var b = new Button { Content = text }; ToolTip.SetTip(b, tip); b.Click += (s, e) => a(); bar.Children.Add(b); }
            B("Save & update", "Save the custom node and update all its instances in the open file", () => _ = SaveAndClose());
            B("Properties…", "Name, category, symbol, description", async () =>
            {
                var r = await ComponentPropertiesDialog.Show(this, _def, _save.IsChecked == true, isNew: false);
                if (r != null) { _save.IsChecked = r; Title = $"Edit custom node – {_def.Name}"; }
            });
            B("Add node…", "Search and add a node (or double click on the canvas)", () => Dialogs.AddNode(this, _canvas, _canvas.ScreenCenterWorld));
            B("Cancel", "Discard the changes", () => Close(false));
            _preview = new CheckBox { Content = "Live preview", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0) };
            ToolTip.SetTip(_preview, "Solve the content (inputs: data of the instance the editor was opened from, otherwise their Default values). Objects created by the preview are deleted when the window closes.");
            _preview.IsCheckedChanged += (s, e) => { _canvas.SolveDisabled = _preview.IsChecked != true; _canvas.Recompute(); };
            bar.Children.Add(_preview);
            _save = new CheckBox { Content = "Save in library", IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(_save, def.SourceFile ?? ComponentFolders.Personal);
            bar.Children.Add(_save);

            var hint = new TextBlock
            {
                Text = "Ports: “Component Input/Output” nodes (Params › Component). Rename them to name the ports; top-to-bottom = port order. An input with a Default value is optional.",
                Foreground = EditorTheme.TextDim, FontSize = 11, Margin = new Thickness(8, 0, 8, 4), TextWrapping = TextWrapping.Wrap,
            };
            _status = new TextBlock { Foreground = EditorTheme.Text, Margin = new Thickness(8, 2), FontSize = 11 };

            var dock = new DockPanel();
            DockPanel.SetDock(bar, Dock.Top); dock.Children.Add(bar);
            var ribbon = new NodeRibbon(_canvas);
            DockPanel.SetDock(ribbon, Dock.Top); dock.Children.Add(ribbon);
            DockPanel.SetDock(hint, Dock.Top); dock.Children.Add(hint);
            DockPanel.SetDock(_status, Dock.Bottom); dock.Children.Add(_status);
            // 3D preview and Info panel dock like in the main window (own layout)
            var preview3d = new PreviewView(_canvas);
            var info = new InspectorPanel();
            var panes = new SideDock(_canvas, AvaloniaEditor.ReadSetting("componentPanelLayout"), false, ("3D preview", preview3d), ("Info", info));
            panes.LayoutChanged += () => AvaloniaEditor.WriteSetting("componentPanelLayout", panes.Serialize());
            dock.Children.Add(panes);
            Content = dock;
            _canvas.SelectionChanged += (s, e) => info.Update(_canvas);
            _canvas.Solved += (s, e) => info.Update(_canvas);
            info.Update(_canvas);
            Closing += (s, e) => { foreach (var p in panes.Panes.Where(p => p.IsFloating).ToList()) panes.DockPane(p); };

            _canvas.AddNodeRequested += p => Dialogs.AddNode(this, _canvas, p);
            _canvas.EditTextRequested += (t, txt, apply) => _ = Dialogs.EditText(this, t, txt, apply);
            _canvas.ComponentEditRequested += cn => _ = ComponentEditing.Edit(this, _canvas, cn);

            var graph = GraphSerializer.Deserialize(def.Graph).Graph;
            int injected = 0, inputs = graph.Nodes.OfType<ComponentInputNode>().Count();
            if (instance?.InnerGraph != null)
            {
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
                : injected > 0 ? $"Inputs: data of the selected instance ({injected} of {inputs} input(s))."
                : "The instance has no input data yet (solve the main file first, F5): inputs use their Default values.";
            _canvas.LoadGraph(graph);
            // with data from the instance, solve right away – unless the content would write to the model
            if (injected > 0 && !ComponentOps.WritesModel(graph)) _preview.IsChecked = true;
            Opened += (s, e) => { _canvas.ZoomToFit(); _canvas.Focus(); };
            Closed += (s, e) =>
            {
                // preview objects belong to nobody: delete them
                foreach (var n in _canvas.Graph.Nodes.ToList()) _canvas.Graph.Remove(n, true);
            };
        }

        /// <summary>Validates and stores the definition; closes with true.</summary>
        public async Task<bool> SaveAndClose()
        {
            var g = _canvas.Graph;
            if (ComponentOps.Contains(g, _def.Id)) { await Dialogs.Info(this, "Nodus", "A custom node cannot contain itself."); return false; }
            if (!g.Nodes.OfType<ComponentOutputNode>().Any() &&
                !await Dialogs.Ask(this, "Nodus", "The custom node has no “Component Output” and will not return anything. Save anyway?"))
                return false;
            _def.Graph = ComponentLibrary.StripOwnedObjects(GraphSerializer.Serialize(g));
            _def.Revision++;
            if (_save.IsChecked == true && !ComponentOps.TrySave(_def, _def.SourceFile ?? ComponentFolders.NewFileName(_def), out var err)) { await Dialogs.Info(this, "Nodus", err); return false; }
            ComponentLibrary.Register(_def);
            Close(true);
            return true;
        }
    }
}
