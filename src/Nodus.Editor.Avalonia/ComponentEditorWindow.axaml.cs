// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.


using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Nodus.Core.Nodes;
using Nodus.Core.Serialization;

namespace Nodus.Editor.Avalonia
{
    /// <summary>Edits the inner graph of a custom node. Saving updates every instance in the open file.</summary>
    public partial class ComponentEditorWindow : Window
    {
        private readonly ComponentDefinition _def;
        private readonly GraphCanvas _canvas = new GraphCanvas { SolveDisabled = true };
        private readonly SideDock _panes;
        private string _status;

        public GraphCanvas Canvas => _canvas;

        /// <summary>Designer preview with an empty sample custom node.</summary>
        public ComponentEditorWindow() : this(DesignData.Component()) { }

        /// <param name="instance">Instance the editor was opened from: its current input data feeds the live preview.</param>
        public ComponentEditorWindow(ComponentDefinition def, ComponentNode instance = null)
        {
            _def = def;
            DesignData.EnsureLibraries();
            InitializeComponent();

            // 3D preview and Info panel dock like in the main window (own layout)
            var preview3d = new PreviewView(_canvas);
            var info = new InspectorPanel();
            var panes = _panes = new SideDock(_canvas, AvaloniaEditor.ReadSetting("componentPanelLayout"), false, ("3D preview", preview3d), ("Info", info));
            panes.Closable = false;   // no View menu here to bring a closed pane back
            panes.LayoutChanged += () => AvaloniaEditor.WriteSetting("componentPanelLayout", panes.Serialize());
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
            _status = instance == null ? "Opened without an instance: inputs use their Default values."
                : injected > 0 ? $"Inputs: data of the selected instance ({injected} of {inputs} input(s))."
                : "The instance has no input data yet (solve the main file first, F5): inputs use their Default values.";
            Setup();
            _canvas.LoadGraph(graph);
            // with data from the instance, solve right away – unless the content would write to the model
            if (injected > 0 && !ComponentOps.WritesModel(graph)) PreviewBox.IsChecked = true;
            Opened += (s, e) => { _canvas.ZoomToFit(); _canvas.Focus(); };
            Closed += (s, e) =>
            {
                // preview objects belong to nobody: delete them
                foreach (var n in _canvas.Graph.Nodes.ToList()) _canvas.Graph.Remove(n, true);
            };
        }

        /// <summary>Fills the controls of ComponentEditorWindow.axaml (title, ribbon target, canvas with panes, status).</summary>
        private void Setup()
        {
            Title = $"Edit custom node – {_def.Name}";
            Icon = AvaloniaEditor.Icon();
            Ribbon.Canvas = _canvas;
            ToolTip.SetTip(SaveBox, _def.SourceFile ?? ComponentFolders.Personal);
            PreviewBox.IsChecked = !_canvas.SolveDisabled;
            if (_panes.Parent is ContentControl old) old.Content = null;
            MainArea.Content = _panes;
            StatusText.Text = _status;
        }

#if HOTAVALONIA_ENABLE
        /// <summary>Hot reload (Debug): the XAML was loaded again – look up the named controls and fill them again.</summary>
        [HotAvalonia.AvaloniaHotReload]
        private void OnHotReload() { InitializeComponent(false); Setup(); }
#endif

        private void OnPreviewChanged(object sender, RoutedEventArgs e)
        {
            if (_canvas.SolveDisabled == (PreviewBox.IsChecked != true)) return;
            _canvas.SolveDisabled = PreviewBox.IsChecked != true;
            _canvas.Recompute();
        }

        private void OnSave(object sender, RoutedEventArgs e) => _ = SaveAndClose();

        private async void OnProperties(object sender, RoutedEventArgs e)
        {
            var r = await ComponentPropertiesDialog.Show(this, _def, SaveBox.IsChecked == true, isNew: false);
            if (r != null) { SaveBox.IsChecked = r; Title = $"Edit custom node – {_def.Name}"; }
        }

        private void OnAddNode(object sender, RoutedEventArgs e) => Dialogs.AddNode(this, _canvas, _canvas.ScreenCenterWorld);

        private void OnCancel(object sender, RoutedEventArgs e) => Close(false);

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
            if (SaveBox.IsChecked == true && !ComponentOps.TrySave(_def, _def.SourceFile ?? ComponentFolders.NewFileName(_def), out var err)) { await Dialogs.Info(this, "Nodus", err); return false; }
            ComponentLibrary.Register(_def);
            Close(true);
            return true;
        }
    }
}
