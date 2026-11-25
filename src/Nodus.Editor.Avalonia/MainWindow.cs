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
        private string _file;

        public MainWindow()
        {
            Width = 1280; Height = 800;
            Icon = AvaloniaEditor.Icon();
            Background = EditorTheme.Panel;

            var dock = new DockPanel();
            var menu = BuildMenu();
            DockPanel.SetDock(menu, Dock.Top);
            dock.Children.Add(menu);

            var statusBar = new DockPanel { Background = EditorTheme.WidgetBack };
            DockPanel.SetDock(_host, Dock.Right);
            statusBar.Children.Add(_host);
            statusBar.Children.Add(_status);
            DockPanel.SetDock(statusBar, Dock.Bottom);
            dock.Children.Add(statusBar);

            var side = new ScrollViewer { Width = 300, Content = _inspector, Background = EditorTheme.Panel };
            DockPanel.SetDock(side, Dock.Right);
            dock.Children.Add(side);
            dock.Children.Add(_canvas);
            Content = dock;

            _canvas.SelectionChanged += (s, e) => UpdateInspector();
            _canvas.Solved += (s, e) => { _status.Text = _canvas.LastReport?.ToString() ?? "Solve failed"; UpdateInspector(); };
            _canvas.DirtyChanged += (s, e) => UpdateTitle();
            _canvas.AddNodeRequested += p => ShowAddNode(p);
            _canvas.EditTextRequested += (title, text, apply) => _ = EditText(title, text, apply);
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
            file.Items.Add(M("E_xit", Close));
            menu.Items.Add(file);

            var edit = M("_Edit");
            edit.Items.Add(M("_Add node…", () => ShowAddNode(_canvas.ScreenCenterWorld), "Ctrl+Space"));
            edit.Items.Add(M("_Copy", _canvas.Copy, "Ctrl+C"));
            edit.Items.Add(M("_Paste", _canvas.Paste, "Ctrl+V"));
            edit.Items.Add(M("D_uplicate", _canvas.Duplicate, "Ctrl+D"));
            edit.Items.Add(M("_Delete", _canvas.DeleteSelection, "Delete"));
            edit.Items.Add(M("Select _all", () => _canvas.SetSelection(_canvas.Graph.Nodes.ToArray()), "Ctrl+A"));
            edit.Items.Add(new Separator());
            edit.Items.Add(M("_Zoom to fit", _canvas.ZoomToFit, "F"));
            menu.Items.Add(edit);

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
            menu.Items.Add(solve);

            var help = M("_Help");
            help.Items.Add(M("_Shortcuts", () => _ = Info("Shortcuts",
                "Double click on canvas: add node (or Ctrl+Space)\n" +
                "Drag from port to port: connect (Shift = add, Ctrl = remove)\n" +
                "Right click on port: set value, disconnect, Collapse / Separate / Compact / Reverse\n" +
                "Right click on node: rename, enable, duplicate, delete, node commands\n" +
                "Middle/right drag: pan, wheel: zoom, F: zoom to fit\n" +
                "Double click on header: rename, on slider: exact values, on panel: edit text\n" +
                "F5: recompute, Ctrl+S: save")));
            menu.Items.Add(help);
            return menu;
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

        private void UpdateHostStatus()
        {
            if (Host.Current is NoHostAdapter) { _host.Text = "no host application"; _host.Foreground = EditorTheme.TextDim; return; }
            bool ok;
            string detail;
            try { ok = Host.Current.CheckConnection(out detail); }
            catch (Exception ex) { ok = false; detail = ex.Message; }
            _host.Text = $"{Host.Current.Name}: " + (ok ? detail : "not connected");
            _host.Foreground = ok ? EditorTheme.PortOut : EditorTheme.Warning;
            ToolTip.SetTip(_host, ok ? null : detail);
        }

        private void UpdateTitle() =>
            Title = $"{Host.Current.AppName} – {(_file == null ? "untitled" : Path.GetFileName(_file))}{(_canvas.IsDirty ? " *" : "")}";

        // ------------------------------------------------------------------ inspector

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
            if (n.Inputs.Count > 0) _inspector.Children.Add(Head("Inputs", 12));
            foreach (var ip in n.Inputs)
            {
                var val = ip.IsConnected ? "(wired)" : ip.PersistentData == null || ip.PersistentData.IsEmpty ? (ip.DefaultValue != null ? "default " + DisplayFormatter.Format(ip.DefaultValue) : "–") : Short(ip.PersistentData);
                _inspector.Children.Add(Row(ip.Name, val, ip.Description));
            }
            if (n.Outputs.Count > 0) _inspector.Children.Add(Head("Outputs", 12));
            foreach (var op in n.Outputs) _inspector.Children.Add(Row(op.Name, op.Data == null || op.Data.IsEmpty ? "–" : Short(op.Data), op.Description));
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

        // ------------------------------------------------------------------ add node search

        private void ShowAddNode(Point world)
        {
            var box = new TextBox { Watermark = "Search node…", Width = 380 };
            var list = new ListBox { Height = 360, Width = 380 };
            var win = new Window
            {
                Title = "Add node", SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new StackPanel { Margin = new Thickness(8), Spacing = 6, Children = { box, list } },
            };
            List<NodeInfo> items = new List<NodeInfo>();
            void Fill()
            {
                var q = box.Text ?? "";
                items = (q.Trim().Length == 0 ? NodeRegistry.All.Where(i => !i.Hidden).OrderBy(i => i.Category).ThenBy(i => i.Subcategory).ThenBy(i => i.Name)
                                              : NodeRegistry.Search(q)).Take(200).ToList();
                list.ItemsSource = items.Select(i => $"{i.Name}    ·  {i.Category} › {i.Subcategory}").ToList();
                if (items.Count > 0) list.SelectedIndex = 0;
            }
            void Accept()
            {
                var i = list.SelectedIndex;
                if (i < 0 || i >= items.Count) return;
                win.Close();
                var n = _canvas.AddNode(items[i], world);
                if (n == null) _status.Text = $"'{items[i].Name}' could not be created";
            }
            box.TextChanged += (s, e) => Fill();
            box.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { Accept(); e.Handled = true; }
                else if (e.Key == Key.Escape) win.Close();
                else if (e.Key == Key.Down && list.SelectedIndex < items.Count - 1) { list.SelectedIndex++; list.ScrollIntoView(list.SelectedIndex); e.Handled = true; }
                else if (e.Key == Key.Up && list.SelectedIndex > 0) { list.SelectedIndex--; list.ScrollIntoView(list.SelectedIndex); e.Handled = true; }
            };
            list.DoubleTapped += (s, e) => Accept();
            win.Opened += (s, e) => box.Focus();
            Fill();
            win.ShowDialog(this);
        }

        // ------------------------------------------------------------------ dialogs

        private async Task EditText(string title, string text, Action<string> apply)
        {
            var multi = title.Contains("per line") || title == "Text";
            var box = new TextBox { Text = text, Width = 420, AcceptsReturn = multi, Height = multi ? 200 : double.NaN, TextWrapping = multi ? TextWrapping.Wrap : TextWrapping.NoWrap };
            var res = await Dialog(title, box, "OK", "Cancel", () => box.Focus());
            if (res == 0) apply(box.Text ?? "");
        }

        private Task<int> Info(string title, string text) =>
            Dialog(title, new ScrollViewer { MaxHeight = 500, Width = 560, Content = new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap } }, "OK");

        private async Task<bool> Ask(string title, string text, string yes = "Yes", string no = "No") =>
            await Dialog(title, new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Width = 460 }, yes, no) == 0;

        /// <summary>Modal dialog; returns the index of the pressed button (-1 when closed).</summary>
        private async Task<int> Dialog(string title, Control content, params string[] buttons) => await Dialog(title, content, buttons, null);

        private async Task<int> Dialog(string title, Control content, string ok, string cancel, Action opened) => await Dialog(title, content, new[] { ok, cancel }, opened);

        private async Task<int> Dialog(string title, Control content, string[] buttons, Action opened)
        {
            int result = -1;
            var win = new Window { Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 6 };
            for (int i = 0; i < buttons.Length; i++)
            {
                var idx = i;
                var b = new Button { Content = buttons[i], MinWidth = 80, IsDefault = i == 0 && !(content is TextBox tb && tb.AcceptsReturn), IsCancel = i == buttons.Length - 1 && buttons.Length > 1 };
                b.Click += (s, e) => { result = idx; win.Close(); };
                bar.Children.Add(b);
            }
            win.Content = new StackPanel { Margin = new Thickness(12), Spacing = 10, Children = { content, bar } };
            if (opened != null) win.Opened += (s, e) => opened();
            await win.ShowDialog(this);
            return result;
        }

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
                var res = GraphSerializer.Load(path);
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
                _file = path;
                UpdateTitle();
                if (res.Warnings.Count > 0) await Info("Loaded with warnings", string.Join("\n", res.Warnings));
            }
            catch (Exception ex) { await Info("Open failed", ex.Message); }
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
                var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = "Save", DefaultExtension = "nodus", FileTypeChoices = new[] { NodusType }, SuggestedFileName = _file == null ? "graph.nodus" : Path.GetFileName(_file) });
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
