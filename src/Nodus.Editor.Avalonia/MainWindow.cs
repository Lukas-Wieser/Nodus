using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Nodus.Core.Data;
using Nodus.Core.Graph;
using Nodus.Core.Hosting;
using Nodus.Core.Nodes;
using Nodus.Core.Serialization;
using Nodus.Scripting;

namespace Nodus.Editor.Avalonia
{
    /// <summary>Main window of the cross-platform editor: menu, node canvas, inspector, status bar.</summary>
    public sealed class MainWindow : Window
    {
        private readonly GraphCanvas _canvas = new GraphCanvas();
        private readonly TextBlock _status = new TextBlock { Margin = new Thickness(8, 3), Foreground = EditorTheme.TextDim, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _host = new TextBlock { Margin = new Thickness(8, 3), VerticalAlignment = VerticalAlignment.Center };
        private readonly StackPanel _inspector = new StackPanel { Margin = new Thickness(8), Spacing = 4 };
        private MenuItem _autoSolveItem;
        private NodeRibbon _ribbon;
        public NodeRibbon Ribbon => _ribbon;
        private PreviewView _preview;
        private Grid _side, _body;
        private GridSplitter _vsplit;
        private GridLength _sideWidth = new GridLength(380);

        /// <summary>Shows or hides the 3D preview / inspector column (keeps its width).</summary>
        private void ToggleSide()
        {
            var col = _body.ColumnDefinitions[2];
            if (_side.IsVisible) { _sideWidth = col.Width; col.MinWidth = 0; col.Width = new GridLength(0); }
            else { col.Width = _sideWidth; col.MinWidth = 160; }
            _side.IsVisible = _vsplit.IsVisible = !_side.IsVisible;
        }
        private string _file, _suggestedName;

        public MainWindow()
        {
            Width = 1280; Height = 800;
            Icon = AvaloniaEditor.Icon();
            Background = EditorTheme.Panel;

            var dock = new DockPanel();
            var menu = BuildMenu();
            DockPanel.SetDock(menu, Dock.Top);
            dock.Children.Add(menu);
            _ribbon = new NodeRibbon(_canvas);
            DockPanel.SetDock(_ribbon, Dock.Top);
            dock.Children.Add(_ribbon);

            var statusBar = new DockPanel { Background = EditorTheme.WidgetBack };
            DockPanel.SetDock(_host, Dock.Right);
            statusBar.Children.Add(_host);
            statusBar.Children.Add(_status);
            DockPanel.SetDock(statusBar, Dock.Bottom);
            dock.Children.Add(statusBar);

            // right: 3D preview above the inspector, both resizable
            var side = new Grid { RowDefinitions = new RowDefinitions("3*,Auto,2*") };
            _preview = new PreviewView(_canvas);
            side.Children.Add(_preview);
            var split = new GridSplitter { Height = 5, Background = EditorTheme.WidgetBack, ResizeDirection = GridResizeDirection.Rows };
            Grid.SetRow(split, 1);
            side.Children.Add(split);
            var insp = new ScrollViewer { Content = _inspector, Background = EditorTheme.Panel };
            Grid.SetRow(insp, 2);
            side.Children.Add(insp);
            _side = side;
            // canvas | splitter | side panel: a GridSplitter only works inside a Grid
            var body = _body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,380") };
            body.ColumnDefinitions[0].MinWidth = 200;
            body.ColumnDefinitions[2].MinWidth = 160;
            var vsplit = _vsplit = new GridSplitter { Width = 5, Background = EditorTheme.WidgetBack, ResizeDirection = GridResizeDirection.Columns };
            Grid.SetColumn(vsplit, 1);
            Grid.SetColumn(side, 2);
            body.Children.Add(_canvas);
            body.Children.Add(vsplit);
            body.Children.Add(side);
            dock.Children.Add(body);
            Content = dock;
            KeyDown += (s, e) =>
            {
                if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control) { _ribbon.IsVisible = true; _ribbon.FocusSearch(); e.Handled = true; }
            };

            _canvas.SelectionChanged += (s, e) => UpdateInspector();
            _canvas.Solved += (s, e) => { _status.Text = _canvas.LastReport?.ToString() ?? "Solve failed"; UpdateInspector(); };
            _canvas.DirtyChanged += (s, e) => UpdateTitle();
            _canvas.AddNodeRequested += p => ShowAddNode(p);
            _canvas.EditTextRequested += (title, text, apply) => _ = EditText(title, text, apply);
            _canvas.StatusMessage += m => _status.Text = m;
            _canvas.ComponentEditRequested += cn => _ = ComponentEditing.Edit(this, _canvas, cn);
            try
            {
                var errors = ComponentFolders.Load();
                if (errors.Count > 0) _status.Text = "Custom node warnings: " + string.Join(" | ", errors);
            }
            catch (Exception ex) { _status.Text = "Custom nodes not loaded: " + ex.Message; }
            Closing += OnClosing;
            KeyDown += OnKey;

            UpdateTitle();
            UpdateInspector();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += (s, e) => UpdateHostStatus();
            timer.Start();
            Opened += (s, e) => { UpdateHostStatus(); _canvas.Focus(); };
        }

        // ------------------------------------------------------------------ menu

        private static MenuItem M(string header, Action a = null, string gesture = null)
        {
            var mi = new MenuItem { Header = header };
            if (a != null) mi.Click += (s, e) => a();
            if (gesture != null) mi.InputGesture = KeyGesture.Parse(gesture);
            return mi;
        }

        private Menu BuildMenu()
        {
            var menu = new Menu { Background = EditorTheme.WidgetBack };
            var file = M("_File");
            file.Items.Add(M("_New", () => _ = New(), "Ctrl+N"));
            file.Items.Add(M("_Open…", () => _ = Open(), "Ctrl+O"));
            file.Items.Add(M("_Save", () => _ = Save(false), "Ctrl+S"));
            file.Items.Add(M("Save _As…", () => _ = Save(true), "Ctrl+Shift+S"));
            file.Items.Add(new Separator());
            file.Items.Add(M("_Import .gh file…", () => _ = ImportGh(), "Ctrl+I"));
            file.Items.Add(new Separator());
            file.Items.Add(M("E_xit", Close));
            menu.Items.Add(file);

            var edit = M("_Edit");
            var undo = M("_Undo", _canvas.Undo, "Ctrl+Z");
            var redo = M("_Redo", _canvas.Redo, "Ctrl+Y");
            undo.IsEnabled = redo.IsEnabled = false;
            _canvas.UndoChanged += (s, e) => { undo.IsEnabled = _canvas.CanUndo; redo.IsEnabled = _canvas.CanRedo; };
            edit.Items.Add(undo);
            edit.Items.Add(redo);
            edit.Items.Add(new Separator());
            edit.Items.Add(M("_Add node…", () => ShowAddNode(_canvas.ScreenCenterWorld), "Ctrl+Space"));
            edit.Items.Add(M("_Copy", _canvas.Copy, "Ctrl+C"));
            edit.Items.Add(M("_Paste", _canvas.Paste, "Ctrl+V"));
            edit.Items.Add(M("D_uplicate", _canvas.Duplicate, "Ctrl+D"));
            edit.Items.Add(M("_Delete", _canvas.DeleteSelection, "Delete"));
            edit.Items.Add(M("Select _all", () => _canvas.SetSelection(_canvas.Graph.Nodes.ToArray()), "Ctrl+A"));
            edit.Items.Add(new Separator());
            edit.Items.Add(M("Enable / _disable selection", () => _canvas.SetEnabled(_canvas.Selection.ToList(), _canvas.Selection.Any(n => !n.Enabled)), "Ctrl+E"));
            edit.Items.Add(M("_Preview on / off for selection", () => _canvas.SetPreview(_canvas.Selection.ToList(), _canvas.Selection.Any(n => !n.Preview)), "Ctrl+H"));
            edit.Items.Add(M("_Group selection…", _canvas.GroupSelection, "Ctrl+G"));
            edit.Items.Add(M("Create _custom node from selection…", () => _ = ComponentEditing.CreateFromSelection(this, _canvas), "Ctrl+Shift+G"));
            edit.Items.Add(M("_Edit custom node…", () => { if (_canvas.Selection.FirstOrDefault() is ComponentNode cn) _ = ComponentEditing.Edit(this, _canvas, cn); }));
            edit.Items.Add(M("Unpack custom node", () => { if (_canvas.Selection.FirstOrDefault() is ComponentNode cn) _canvas.Unpack(cn); }));
            edit.Items.Add(M("Export custom node…", () => { if (_canvas.Selection.FirstOrDefault() is ComponentNode cn) _ = ComponentEditing.Export(this, cn.Definition); }));
            edit.Items.Add(M("Edit script…", () => { if (_canvas.Selection.FirstOrDefault() is ScriptNode sn) _canvas.EditScript(sn); }));
            menu.Items.Add(edit);

            var view = M("_View");
            view.Items.Add(M("_Zoom to fit", _canvas.ZoomToFit, "F"));
            var show3d = M("_3D preview and inspector", ToggleSide);
            show3d.ToggleType = MenuItemToggleType.CheckBox;
            show3d.IsChecked = true;
            show3d.Click += (s, e) => show3d.IsChecked = _side.IsVisible;
            view.Items.Add(show3d);
            var showRibbon = M("Node _ribbon", () => { _ribbon.IsVisible = !_ribbon.IsVisible; });
            showRibbon.ToggleType = MenuItemToggleType.CheckBox;
            showRibbon.IsChecked = true;
            showRibbon.Click += (s, e) => showRibbon.IsChecked = _ribbon.IsVisible;
            view.Items.Add(showRibbon);
            view.Items.Add(M("_Search nodes", () => { _ribbon.IsVisible = true; _ribbon.FocusSearch(); }, "Ctrl+F"));
            view.Items.Add(M("3D: _fit", () => _preview.Surface.Fit()));
            view.Items.Add(new Separator());
            var modes = M("_Colour mode");
            var modeItems = new List<(MenuItem, string)>();
            foreach (var (text, mode) in new[] { ("_Dark", "dark"), ("_Light", "light"), ("_Custom colours…", "user") })
            {
                var mi = M(text, () => _ = SetColorMode(mode));
                mi.ToggleType = MenuItemToggleType.Radio;
                mi.GroupName = "colormode";
                modes.Items.Add(mi);
                modeItems.Add((mi, mode));
            }
            void SyncModes() { foreach (var (mi, mode) in modeItems) mi.IsChecked = ColorSettings.Mode == mode; }
            SyncModes();
            ColorSettings.Changed += SyncModes;
            view.Items.Add(modes);
            view.Items.Add(M("_UI sizes (nodes, ribbon)…", () => _ = EditUiSizes()));
            menu.Items.Add(view);

            var hostName = Host.Current.Name;
            var solve = M("_Solution");
            _autoSolveItem = M("_Automatic solving", () => SetAutoSolve(!_canvas.AutoSolve));
            _autoSolveItem.ToggleType = MenuItemToggleType.CheckBox;
            _autoSolveItem.IsChecked = true;
            solve.Items.Add(_autoSolveItem);
            solve.Items.Add(M("_Recompute", () => _canvas.Recompute(), "F5"));
            if (!(Host.Current is NoHostAdapter))
            {
                solve.Items.Add(new Separator());
                solve.Items.Add(M($"{hostName}: Run _on for all nodes", () => SetRunAll(true)));
                solve.Items.Add(M($"{hostName}: Run o_ff for all nodes", () => SetRunAll(false)));
                solve.Items.Add(M($"_Check {hostName} connection", UpdateHostStatus));
                solve.Items.Add(M($"{hostName} _diagnostics…", () => { UpdateHostStatus(); _ = Info($"{hostName} diagnostics", _host.Text + "\n\n" + Host.Current.Diagnostics()); }));
                foreach (var hc in (Host.Current as HostAdapterBase)?.Commands ?? Enumerable.Empty<HostCommand>())
                {
                    var cmd = hc;
                    var mi = M(cmd.Name, () => { var msg = cmd.Execute(); UpdateHostStatus(); if (!string.IsNullOrEmpty(msg)) _ = Info(Host.Current.AppName, msg); });
                    if (cmd.Description != null) ToolTip.SetTip(mi, cmd.Description);
                    solve.Items.Add(mi);
                }
            }
            if (AvaloniaEditor.Hosts != null)
            {
                solve.Items.Add(new Separator());
                var hostMenu = M("_Host program");
                foreach (var h in AvaloniaEditor.Hosts)
                {
                    var opt = h;
                    var mi = M(h.Title + (h.Unavailable != null ? " (not available)" : ""), () => _ = SwitchHost(opt));
                    mi.ToggleType = MenuItemToggleType.Radio;
                    mi.IsChecked = AvaloniaEditor.ActiveHost == h;
                    mi.IsEnabled = h.Unavailable == null;
                    if (h.Unavailable != null) ToolTip.SetTip(mi, h.Unavailable);
                    hostMenu.Items.Add(mi);
                }
                solve.Items.Add(hostMenu);
            }
            menu.Items.Add(solve);

            var help = M("_Help");
            help.Items.Add(M("_Shortcuts", ShowShortcuts));
            menu.Items.Add(help);
            return menu;
        }

        private static readonly (string Key, string What)[] Shortcuts =
        {
            ("Double click (canvas)", "Add node"),
            ("Ctrl+Space", "Add node"),
            ("Ctrl+F", "Search nodes in the ribbon"),
            ("Drag port → port", "Connect (colour shows whether the types fit)"),
            ("Shift + drag", "Add a connection"),
            ("Ctrl + drag", "Remove a connection"),
            ("Right click (port)", "Set value, disconnect, Collapse / Separate / Compact / Reverse, wires"),
            ("Right click (node)", "Edit, rename, enable, preview, size, duplicate, delete, node commands"),
            ("Middle / right drag", "Pan"),
            ("Mouse wheel", "Zoom"),
            ("F", "Zoom to fit"),
            ("F2", "Rename node"),
            ("Double click (header)", "Rename node"),
            ("Double click (slider)", "Exact values"),
            ("Double click (panel)", "Edit text"),
            ("Double click (script / custom node)", "Open its editor"),
            ("Ctrl+E", "Enable / disable selected nodes"),
            ("Ctrl+H", "Preview on / off for selected nodes"),
            ("Ctrl+G", "Group selection"),
            ("Ctrl+Shift+G", "Custom node from selection"),
            ("Ctrl+D", "Duplicate"),
            ("Del", "Delete selection"),
            ("Ctrl+Z / Ctrl+Y", "Undo / redo"),
            ("F5", "Recompute"),
            ("Ctrl+N / Ctrl+O / Ctrl+S", "New / open / save"),
            ("Ctrl+I", "Import .gh file"),
            ("3D: left drag", "Rotate"),
            ("3D: right drag", "Pan"),
            ("3D: wheel", "Zoom"),
        };

        private void ShowShortcuts()
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            for (int i = 0; i < Shortcuts.Length; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var k = new TextBlock { Text = Shortcuts[i].Key, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 2, 16, 2), FontFamily = new FontFamily("monospace") };
                var w = new TextBlock { Text = Shortcuts[i].What, Margin = new Thickness(0, 2), TextWrapping = TextWrapping.Wrap };
                Grid.SetRow(k, i); Grid.SetRow(w, i); Grid.SetColumn(w, 1);
                grid.Children.Add(k); grid.Children.Add(w);
            }
            _ = Dialog("Shortcuts", new ScrollViewer { Content = grid, MaxHeight = 560, Width = 560 }, "OK");
        }

        private void OnKey(object sender, KeyEventArgs e)
        {
            bool ctrl = (e.KeyModifiers & KeyModifiers.Control) != 0, shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
            if (e.Source is TextBox) return;
            if (ctrl && e.Key == Key.S) { _ = Save(shift); e.Handled = true; }
            else if (ctrl && e.Key == Key.O) { _ = Open(); e.Handled = true; }
            else if (ctrl && e.Key == Key.N) { _ = New(); e.Handled = true; }
            else if (ctrl && e.Key == Key.Space) { ShowAddNode(_canvas.ScreenCenterWorld); e.Handled = true; }
            else if (e.Key == Key.F5) { _canvas.Recompute(); e.Handled = true; }
            else if (ctrl && e.Key == Key.G && (e.KeyModifiers & KeyModifiers.Shift) != 0) { _ = ComponentEditing.CreateFromSelection(this, _canvas); e.Handled = true; }
            else if (ctrl && e.Key == Key.G) { _canvas.GroupSelection(); e.Handled = true; }
            else if (ctrl && e.Key == Key.I) { _ = ImportGh(); e.Handled = true; }
        }

        private void SetAutoSolve(bool on)
        {
            _canvas.AutoSolve = on;
            _autoSolveItem.IsChecked = on;
            if (on) _canvas.RequestSolve();
        }

        private void SetRunAll(bool on)
        {
            int changed = 0, wired = 0;
            _canvas.Snapshot();
            foreach (var n in _canvas.Graph.Nodes.Where(Host.Current.IncludeInRunAll))
            {
                var ip = n.Inputs.FirstOrDefault(i => i.Name == "Run");
                if (ip == null) continue;
                if (ip.Sources.Count > 0) { wired++; continue; }
                ip.PersistentData = DataTree.FromItem(on);
                n.Expire();
                changed++;
            }
            if (changed > 0) { _canvas.IsDirty = true; _canvas.RequestSolve(); }
            _status.Text = $"Run {(on ? "on" : "off")} for {changed} {Host.Current.Name} node(s)" + (wired > 0 ? $", {wired} with a wired Run input unchanged" : "");
        }

        private bool _checking;

        /// <summary>Connection check off the UI thread (a refused or timing-out connect must not freeze the editor).</summary>
        private void UpdateHostStatus()
        {
            if (Host.Current is NoHostAdapter) { _host.Text = "no host application"; _host.Foreground = EditorTheme.TextDim; return; }
            if (_checking) return;
            _checking = true;
            var host = Host.Current;
            System.Threading.Tasks.Task.Run(() =>
            {
                bool ok;
                string detail;
                try { ok = host.CheckConnection(out detail); }
                catch (Exception ex) { ok = false; detail = ex.Message; }
                Dispatcher.UIThread.Post(() =>
                {
                    _checking = false;
                    _host.Text = $"{host.Name}: " + (ok ? detail : "not connected");
                    _host.Foreground = ok ? EditorTheme.PortOut : EditorTheme.Warning;
                    ToolTip.SetTip(_host, ok ? null : detail);
                });
            });
        }

        private void UpdateTitle() =>
            Title = $"{Host.Current.AppName} – {(_file == null ? "untitled" : Path.GetFileName(_file))}{(_canvas.IsDirty ? " *" : "")}";

        // ------------------------------------------------------------------ inspector

        /// <summary>Restarts Nodus with another host program (node libraries are loaded per host).</summary>
        private async System.Threading.Tasks.Task SwitchHost(HostOption opt)
        {
            if (opt == AvaloniaEditor.ActiveHost) return;
            if (_canvas.IsDirty && !await Dialogs.Ask(this, "Nodus", $"Switch to {opt.Title}? Nodus restarts; unsaved changes are lost.", "Switch", "Cancel")) return;
            AvaloniaEditor.Restart(opt.Id, _canvas.IsDirty ? null : _file);
            _canvas.IsDirty = false;
            Close();
        }

        private void UpdateInspector()
        {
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
            foreach (var m in n.Messages)
                _inspector.Children.Add(new TextBlock { Text = m.Text, TextWrapping = TextWrapping.Wrap, FontSize = 11,
                    Foreground = m.Level == MessageLevel.Error ? EditorTheme.Error : m.Level == MessageLevel.Warning ? EditorTheme.Warning : EditorTheme.TextDim });
            if (n.Inputs.Count > 0)
                _inspector.Children.Add(Section($"Inputs ({n.Inputs.Count})", _inputsOpen, v => _inputsOpen = v, n.Inputs.Select(ip =>
                {
                    var val = ip.IsConnected ? "(wired)" : ip.PersistentData == null || ip.PersistentData.IsEmpty ? (ip.DefaultValue != null ? "default " + DisplayFormatter.Format(ip.DefaultValue) : "–") : Short(ip.PersistentData);
                    return Row(ip.Name, val, ip.Description);
                })));
            if (n.Outputs.Count > 0)
                _inspector.Children.Add(Section($"Outputs ({n.Outputs.Count})", _outputsOpen, v => _outputsOpen = v,
                    n.Outputs.Select(op => Row(op.Name, op.Data == null || op.Data.IsEmpty ? "–" : Short(op.Data), op.Description))));
        }

        private static bool _inputsOpen = true, _outputsOpen = true;

        /// <summary>Collapsible inspector section (state kept while the program runs).</summary>
        private static Control Section(string title, bool open, Action<bool> remember, IEnumerable<Control> rows)
        {
            var body = new StackPanel { Spacing = 2, IsVisible = open, Margin = new Thickness(10, 0, 0, 0) };
            foreach (var r in rows) body.Children.Add(r);
            var arrow = new TextBlock { Text = open ? "▾" : "▸", Width = 12, Foreground = EditorTheme.TextDim, FontSize = 12 };
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand) };
            head.Children.Add(arrow);
            head.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, FontSize = 12, Foreground = EditorTheme.Text });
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

        // ------------------------------------------------------------------ dialogs

        private void ShowAddNode(Point world) => Dialogs.AddNode(this, _canvas, world, s => _status.Text = s);
        private Task EditText(string title, string text, Action<string> apply) => Dialogs.EditText(this, title, text, apply);
        private Task<int> Info(string title, string text) => Dialogs.Info(this, title, text);
        private Task<bool> Ask(string title, string text, string yes = "Yes", string no = "No") => Dialogs.Ask(this, title, text, yes, no);
        private Task<int> Dialog(string title, Control content, params string[] buttons) => Dialogs.Dialog(this, title, content, buttons);
        // ------------------------------------------------------------------ files

        private static readonly FilePickerFileType NodusType = new FilePickerFileType("Nodus graph") { Patterns = new[] { "*.nodus" } };

        private async Task New()
        {
            if (!await ConfirmDiscard()) return;
            _canvas.NewGraph();
            _file = null;
            UpdateTitle();
        }

        private async Task Open()
        {
            if (!await ConfirmDiscard()) return;
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Open", FileTypeFilter = new[] { NodusType, FilePickerFileTypes.All } });
            var path = files.FirstOrDefault()?.TryGetLocalPath();
            if (path != null) await OpenFile(path);
        }

        public async Task OpenFile(string path, bool askModelWriters = true)
        {
            try
            {
                if (await ShowGraph(GraphSerializer.Load(path), askModelWriters)) { _file = path; _suggestedName = null; UpdateTitle(); }
            }
            catch (Exception ex) { await Info("Open failed", ex.Message); }
        }

        /// <summary>Dark, light or own canvas / node colours (dialog); stored in user-settings.json.</summary>
        private async Task SetColorMode(string mode)
        {
            if (mode != "user") { ColorSettings.Set(mode); RefreshColors(); return; }
            var canvas = new TextBox { Text = ColorSettings.UserCanvas, Width = 120 };
            var node = new TextBox { Text = ColorSettings.UserNode, Width = 120 };
            var ribbon = new TextBox { Text = ColorSettings.UserRibbon, Width = 120, Watermark = "= canvas" };
            Border Swatch(TextBox box)
            {
                var sw = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(3), BorderBrush = EditorTheme.NodeBorder, BorderThickness = new Thickness(1) };
                void Upd() => sw.Background = EditorTheme.TryColor(box.Text, out var c) ? new SolidColorBrush(c) : null;
                box.TextChanged += (s, e) => Upd();
                Upd();
                return sw;
            }
            var presets = new WrapPanel { Width = 340 };
            foreach (var (c, n) in new[] { ("#2A3B4C", "#34495E"), ("#1E2A1E", "#2E3B2E"), ("#3B2A2A", "#4A3535"), ("#F2EFE6", "#FFFFFF"), ("#DCE6F0", "#F5F8FB"), ("#303030", "#E0E0E0") })
            {
                var b = new Button { Width = 50, Height = 26, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(0),
                    Content = new Border { Background = EditorTheme.B(c), Child = new Border { Background = EditorTheme.B(n), Width = 20, Height = 12, CornerRadius = new CornerRadius(2) } } };
                b.Click += (s, e) => { canvas.Text = c; node.Text = n; };
                presets.Children.Add(b);
            }
            StackPanel Row(string label, TextBox box) => new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new TextBlock { Text = label, Width = 110, VerticalAlignment = VerticalAlignment.Center }, box, Swatch(box) } };
            var content = new StackPanel { Spacing = 8, Children = {
                new TextBlock { Text = "Colours as #RRGGBB. The menus switch to light when the canvas colour is light." },
                Row("Canvas", canvas), Row("Node body", node), Row("Ribbon", ribbon),
                new TextBlock { Text = "Ribbon empty = same as the canvas.", FontSize = 11, Foreground = EditorTheme.TextDim }, new TextBlock { Text = "Presets", Margin = new Thickness(0, 6, 0, 0) }, presets } };
            if (await Dialogs.Dialog(this, "Nodus – custom colours", content, new[] { "OK", "Cancel" }) != 0) return;
            var rib = (ribbon.Text ?? "").Trim();
            if (!EditorTheme.TryColor(canvas.Text, out _) || !EditorTheme.TryColor(node.Text, out _) || (rib.Length > 0 && !EditorTheme.TryColor(rib, out _))) { await Info("Nodus", "Colours not understood – use #RRGGBB."); return; }
            ColorSettings.Set("user", canvas.Text.Trim(), node.Text.Trim(), rib);
            RefreshColors();
        }

        /// <summary>Node size (%), ribbon text size and ribbon icon size; stored in user-settings.json.</summary>
        private async Task EditUiSizes()
        {
            NumericUpDown Num(double v, double min, double max, double step, string fmt) =>
                new NumericUpDown { Value = (decimal)v, Minimum = (decimal)min, Maximum = (decimal)max, Increment = (decimal)step, FormatString = fmt, Width = 140 };
            var nodes = Num(UiSettings.NodeScale * 100, 60, 250, 5, "0");
            var font = Num(UiSettings.RibbonFontSize, 8, 24, 0.5, "0.#");
            var icon = Num(UiSettings.RibbonIconSize, 10, 48, 1, "0");
            StackPanel Row(string label, Control c, string unit) => new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = {
                new TextBlock { Text = label, Width = 130, VerticalAlignment = VerticalAlignment.Center }, c, new TextBlock { Text = unit, VerticalAlignment = VerticalAlignment.Center, Foreground = EditorTheme.TextDim } } };
            var reset = new Button { Content = "Defaults" };
            reset.Click += (s, e) => { nodes.Value = (decimal)(UiSettings.DefaultNodeScale * 100); font.Value = (decimal)UiSettings.DefaultRibbonFont; icon.Value = (decimal)UiSettings.DefaultRibbonIcon; };
            var content = new StackPanel { Spacing = 8, Children = {
                Row("Node size", nodes, "%  (text, ports, widgets; positions stay)"), Row("Ribbon text", font, "pt"), Row("Ribbon icons", icon, "px"), reset } };
            if (await Dialog("Nodus – UI sizes", content, "OK", "Cancel") != 0) return;
            UiSettings.Set((double)(nodes.Value ?? 115) / 100.0, (double)(font.Value ?? 12.5m), (double)(icon.Value ?? 18));
            _canvas.InvalidateVisual();
        }

        private void RefreshColors()
        {
            _canvas.InvalidateVisual();
            _preview.InvalidateVisual();
            _preview.Surface.InvalidateVisual();
        }

        private static readonly FilePickerFileType GhType = new FilePickerFileType(".gh definition") { Patterns = new[] { "*.gh" } };

        /// <summary>Converts a .gh definition (see tools/ghimport) and opens the result as a new, unsaved graph.</summary>
        private async Task ImportGh()
        {
            if (!await ConfirmDiscard()) return;
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Import .gh file", FileTypeFilter = new[] { GhType, FilePickerFileTypes.All } });
            var path = files.FirstOrDefault()?.TryGetLocalPath();
            if (path != null) await ImportGhFile(path);
        }

        /// <summary>Converts <paramref name="path"/> (.gh) and shows it as a new graph; <paramref name="ask"/> = false: no questions (tests).</summary>
        public async Task ImportGhFile(string path, bool ask = true)
        {
            Nodus.GhImport.ConvertResult r;
            try { r = await Task.Run(() => Nodus.GhImport.Converter.ConvertFile(path)); }
            catch (Exception ex) { await Info("Import failed", ex.Message); return; }
            try
            {
                if (!await ShowGraph(GraphSerializer.Deserialize(r.Json), askModelWriters: ask, showWarnings: ask)) return;
                _file = null;
                _suggestedName = Path.GetFileNameWithoutExtension(path) + ".nodus";
                _canvas.IsDirty = true;
                UpdateTitle();
                var report = Path.ChangeExtension(path, null) + ".import-report.md";
                if (ask && await Ask("Nodus – import",
                        $"Imported {Path.GetFileName(path)}\n\nObjects read: {r.Objects}\nTop-level nodes: {r.Nodes}, wires: {r.Wires}, groups: {r.Groups}\n" +
                        $"Custom nodes: {r.ClusterDefinitions} definitions, {r.ClusterInstances} instances\nPlaceholders: {r.Placeholders}, problems: {r.Problems}\n\n" +
                        $"Save the import report next to the .gh file?\n({Path.GetFileName(report)})"))
                    File.WriteAllText(report, r.Report, new System.Text.UTF8Encoding(false));
                _status.Text = $"Imported {Path.GetFileName(path)} – save it as .nodus (Ctrl+S).";
            }
            catch (Exception ex) { await Info("Import failed", ex.Message); }
        }

        /// <summary>Shows a loaded graph (script and model-writer questions, warnings). False when nothing was loaded.</summary>
        private async Task<bool> ShowGraph(LoadResult res, bool askModelWriters, bool showWarnings = true)
        {
            {
                var scripts = FindScripts(res.Graph);
                if (scripts.Count > 0 && askModelWriters &&
                    !await Ask("Nodus – scripts in file", $"This file contains {scripts.Count} C# script node(s).\n\nScripts run with full rights on this computer and can change files and the {Host.Current.Name} model. " +
                                                         "Only run them if you trust the source of the file.\n\nRun the scripts?"))
                    foreach (var sn in scripts) sn.Blocked = true;
                int writers = CountModelWriters(res.Graph);
                if (writers > 0 && askModelWriters)
                {
                    var run = await Ask($"Nodus – {Host.Current.Name} objects",
                        $"This file creates or changes objects in {Host.Current.Name} ({writers} node(s) with Run on).\n\nSolve it now?\n\n" +
                        "No = open with automatic solving switched off; press F5 or switch it on (Solution menu) to create the objects.");
                    SetAutoSolve(run);
                    if (!run) _status.Text = $"Automatic solving is off – nothing was created in {Host.Current.Name}. F5 = solve now.";
                }
                _canvas.LoadGraph(res.Graph);
                if (!showWarnings) foreach (var w in res.Warnings.Distinct()) Console.Error.WriteLine("warning: " + w);
                else if (res.Warnings.Count > 0) await Info("Loaded with warnings", string.Join("\n", res.Warnings.Distinct().Take(40)) + (res.Warnings.Distinct().Count() > 40 ? "\n…" : ""));
                return true;
            }
        }

        private static List<ScriptNode> FindScripts(NodeGraph g)
        {
            var list = g.Nodes.OfType<ScriptNode>().ToList();
            foreach (var c in g.Nodes.OfType<ComponentNode>()) if (c.InnerGraph != null) list.AddRange(FindScripts(c.InnerGraph));
            return list;
        }

        private static int CountModelWriters(NodeGraph g, int depth = 0)
        {
            int count = 0;
            foreach (var n in g.Nodes)
            {
                if (n is ComponentNode cn && cn.InnerGraph != null && depth < 20) { count += CountModelWriters(cn.InnerGraph, depth + 1); continue; }
                if (!n.Enabled || !Host.Current.IsModelWriter(n)) continue;
                var run = n.Inputs.FirstOrDefault(i => i.Name == "Run");
                if (run == null) continue;
                if (run.Sources.Count > 0 || (run.PersistentData != null && run.PersistentData.AllData().Any(v => v is bool b && b))) count++;
            }
            return count;
        }

        private async Task<bool> Save(bool saveAs)
        {
            var path = _file;
            if (path == null || saveAs)
            {
                var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = "Save", DefaultExtension = "nodus", FileTypeChoices = new[] { NodusType }, SuggestedFileName = _file == null ? (_suggestedName ?? "graph.nodus") : Path.GetFileName(_file) });
                path = f?.TryGetLocalPath();
                if (path == null) return false;
            }
            try
            {
                GraphSerializer.Save(_canvas.Graph, path);
                _file = path;
                _canvas.IsDirty = false;
                UpdateTitle();
                _status.Text = "Saved " + path;
                return true;
            }
            catch (Exception ex) { await Info("Save failed", ex.Message); return false; }
        }

        private async Task<bool> ConfirmDiscard()
        {
            if (!_canvas.IsDirty) return true;
            var r = await Dialog("Unsaved changes", new TextBlock { Text = "Save the changes to the current graph?" }, "Save", "Discard", "Cancel");
            if (r == 0) return await Save(false);
            return r == 1;
        }

        private bool _closeConfirmed;

        private async void OnClosing(object sender, WindowClosingEventArgs e)
        {
            if (_closeConfirmed || !_canvas.IsDirty || AvaloniaEditor.ScreenshotFile != null) return;
            e.Cancel = true;
            if (await ConfirmDiscard()) { _closeConfirmed = true; Close(); }
        }

        /// <summary>Renders the window into a PNG (used with --screenshot for checks without a display server UI).</summary>
        public void SaveScreenshot(string file)
        {
            var size = new PixelSize((int)Bounds.Width, (int)Bounds.Height);
            using (var bmp = new RenderTargetBitmap(size, new Vector(96, 96)))
            {
                bmp.Render(this);
                bmp.Save(file);
            }
        }
    }
}
